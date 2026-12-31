#!/usr/bin/env python3
"""Build and validate the Hearth Codex marketplace archive atomically."""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
import tempfile
from pathlib import Path

from package import (APP_FILES, FORBIDDEN, add_metadata_options, build_kind, check_app, git, install, metadata, provenance,
                     require, source_commit, value, write_zip)

ROOT = Path(__file__).resolve().parent
LABEL_RE = re.compile(r"^check\.[0-9]+$")
VERSION_RE = re.compile(r"^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$")


def source_bytes(path: Path, label: str) -> bytes:
    require(path.is_file(), f"Missing plugin source: {label}")
    require(not path.is_symlink(), f"Refusing symlink in plugin source: {label}")
    require(path.suffix.lower() not in FORBIDDEN, f"Forbidden plugin source: {label}")
    return path.read_bytes()


def collect_sources() -> dict[str, bytes]:
    files: dict[str, bytes] = {}

    def add(source: Path, archive_name: str, label: str) -> None:
        require(archive_name not in files, f"Duplicate plugin member: {archive_name}")
        require(Path(archive_name).suffix.lower() not in FORBIDDEN, f"Forbidden plugin member: {archive_name}")
        require("__pycache__" not in Path(archive_name).parts, f"Cache path in plugin: {archive_name}")
        require(Path(archive_name).name != "picker.py", f"picker.py in plugin: {archive_name}")
        files[archive_name] = source_bytes(source, label)

    add(ROOT / "plugin" / "marketplace.json", ".agents/plugins/marketplace.json", "plugin/marketplace.json")
    add(ROOT / "plugin" / "plugin.json", "plugins/hearth/.codex-plugin/plugin.json", "plugin/plugin.json")
    add(ROOT / "LICENSE", "plugins/hearth/LICENSE", "LICENSE")
    notice = source_bytes(ROOT / "NOTICE.md", "NOTICE.md").decode("utf-8")
    notice = notice.replace("](themes/", "](skills/themes/")
    files["plugins/hearth/NOTICE.md"] = notice.encode("utf-8")
    for relative in (
        "SKILL.md",
        "agents/openai.yaml",
        "scripts/themes.py",
        "scripts/vendor/LICENSE-tomlkit.txt",
        "assets/catalog.json",
        "assets/SOURCE.md",
    ):
        add(ROOT / "themes" / relative, "plugins/hearth/skills/themes/" + relative, "themes/" + relative)
    for path in sorted((ROOT / "themes" / "scripts" / "vendor" / "tomlkit").glob("*.py")):
        relative = path.relative_to(ROOT / "themes").as_posix()
        add(path, "plugins/hearth/skills/themes/" + relative, "themes/" + relative)
    for path in sorted((ROOT / "themes" / "assets" / "licenses").rglob("*.txt")):
        relative = path.relative_to(ROOT / "themes").as_posix()
        add(path, "plugins/hearth/skills/themes/" + relative, "themes/" + relative)
    for name in APP_FILES:
        add(ROOT / "release" / name, "plugins/hearth/release/" + name, "release/" + name)
    return files


def build(label: str | None = None, tag: str | None = None, meta: dict[str, str] | None = None) -> dict[str, Path]:
    if label is not None and tag is not None:
        raise ValueError("Use either --label or --tag, not both")
    ref_type = os.environ.get("GITHUB_REF_TYPE", "")
    if tag is None and ref_type == "tag":
        tag = os.environ.get("GITHUB_REF_NAME") or os.environ.get("HEARTH_BUILD_TAG")
        require(bool(tag), "Tag build is missing its tag name")
    if tag is None and label is None and ref_type and ref_type != "tag":
        raise ValueError("Non-tag CI builds require --label check.N")
    plugin_json = json.loads((ROOT / "plugin" / "plugin.json").read_text(encoding="utf-8"))
    version = plugin_json["version"]
    require(isinstance(version, str) and VERSION_RE.fullmatch(version) is not None, f"Invalid plugin version: {version!r}")
    if tag is not None:
        require(tag == "v" + version, f"Plugin and tag versions differ: plugin {version}, tag {tag}")
    if label is not None:
        require(LABEL_RE.fullmatch(label) is not None, f"Invalid build label: {label}")
        version += "-" + label
    stem = f"hearth-marketplace-{version}"
    out = ROOT / "dist"
    folder = out / stem
    archive = out / (stem + ".zip")
    checksum = out / (stem + ".zip.sha256")
    provenance_path = out / (stem + ".zip.provenance.json")
    commit = source_commit(value(None, "GITHUB_SHA") or None)
    ref = f"refs/tags/{tag}" if tag else value(None, "GITHUB_REF") or git("rev-parse", "--symbolic-full-name", "HEAD")
    meta = meta or metadata()
    build_kind(version, ref, commit)
    check_app(ROOT / "release", version, commit)

    files = collect_sources()
    if label is not None:
        # The Codex app shows this version, so it must not look like a release either.
        files["plugins/hearth/.codex-plugin/plugin.json"] = (json.dumps(plugin_json | {"version": version}, indent=2, ensure_ascii=False) + "\n").encode("utf-8")

    # Validate the existing directory before creating any temporary output.
    if folder.exists():
        require(folder.is_dir(), f"Marketplace output is not a directory: {folder}")
        existing = {p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file()}
        extra = existing - set(files)
        require(not extra, f"Unexpected files in marketplace output: {', '.join(sorted(extra))}. Use a fresh version.")

    out.mkdir(parents=True, exist_ok=True)
    names = sorted(files)
    with tempfile.TemporaryDirectory(prefix=".hearth-plugin-", dir=out) as temporary:
        temporary_root = Path(temporary)
        stage = temporary_root / "stage"
        for name in names:
            target = stage / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(files[name])
        staged = sorted(p.relative_to(stage).as_posix() for p in stage.rglob("*") if p.is_file())
        require(staged == names, "Plugin staging verification failed")

        made = temporary_root / "made"
        made.mkdir()
        digest = write_zip(made / archive.name, files)
        (made / checksum.name).write_bytes(f"{digest}  {archive.name}\n".encode("ascii"))
        record = provenance(archive.name, digest, version, commit, ref, files, meta)
        (made / provenance_path.name).write_bytes((json.dumps(record, indent=2) + "\n").encode("utf-8"))
        stage.rename(made / folder.name)
        # Everything is written and checked. Only now replace earlier output.
        install(made, (folder, archive, checksum, provenance_path))
    return {"folder": folder, "archive": archive, "checksum": checksum, "provenance": provenance_path}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--label", help="Non-release label such as check.5")
    parser.add_argument("--tag", help="Release tag; must match plugin.json and be on this commit")
    add_metadata_options(parser)
    args = parser.parse_args(argv)
    try:
        outputs = build(args.label, args.tag, metadata(args))
    except (OSError, ValueError, KeyError) as error:
        print(f"Plugin packaging error: {error}", file=sys.stderr)
        return 1
    for output in outputs.values():
        print(output)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
