#!/usr/bin/env python3
"""Stage, validate and atomically write the standalone Hearth archive."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parent
APP_FILES = (
    "Hearth.exe",
    "Hearth.dll",
    "HearthSurface.dll",
    "Hearth.deps.json",
    "Hearth.runtimeconfig.json",
)
DOC_FILES = ("README.md", "RENDERING.md", "LICENSE", "NOTICE.md")
FORBIDDEN = {".pdb", ".pyc", ".jpg", ".png", ".gif", ".toml"}
VERSION_RE = re.compile(r"^v?\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$")


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def git(*args: str) -> str:
    try:
        run = subprocess.run(["git", "-C", str(ROOT), *args], text=True, encoding="utf-8", errors="replace", capture_output=True)
    except FileNotFoundError:
        raise ValueError("git is needed to say which commit a package comes from") from None
    require(run.returncode == 0, f"git {args[0]} failed: {run.stderr.strip()}")
    return run.stdout.rstrip()


def source_commit(given: str | None = None) -> str:
    """The commit of this checkout. Refuses files that it does not describe."""
    require(git("rev-parse", "--show-prefix") == "", "The git checkout must start at the folder of this script")
    head = git("rev-parse", "HEAD")
    require(given is None or given == head, f"{given} is not the commit of this checkout, which is {head}")
    changed = git("status", "--porcelain", "--untracked-files=all").splitlines()
    require(not changed, f"The checkout differs from its commit: {', '.join(line[3:] for line in changed)}")
    return head


def build_kind(version: str, ref: str, commit: str) -> str:
    """Only a tag on the commit makes a release."""
    if ref.startswith("refs/tags/"):
        tag = ref.removeprefix("refs/tags/")
        require(tag == "v" + version, f"Version and tag differ: version {version}, tag {tag}")
        require(tag in git("tag", "--points-at", commit).splitlines(), f"Tag {tag} is not on commit {commit}")
        return "release"
    return "check" if "-" in version else "candidate"


def stamped_version(path: Path) -> str:
    """The version that Windows shows for a program. The .NET SDK adds the commit to it, as in 1.2.3+<commit>."""
    key = "ProductVersion\0".encode("utf-16-le")
    data = path.read_bytes()
    at = data.rfind(key)
    require(at >= 0, f"{path.name} has no version")
    return data[at + len(key):at + len(key) + 512].decode("utf-16-le", "replace").lstrip("\0").split("\0")[0]


def check_app(release: Path, version: str, commit: str) -> None:
    for name in APP_FILES:
        require((release / name).is_file(), f"Missing release file: {name}")
    for name in ("Hearth.exe", "Hearth.dll"):
        built, _, source = stamped_version(release / name).partition("+")
        require(built == version, f"{name} has version {built}, not {version}. Publish it again.")
        require(source == commit, f"{name} was not built from commit {commit}, but from {source or 'an unknown one'}. Publish it again.")


def recorded_utc() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


def value(cli: str | None, env: str, default: str = "") -> str:
    if cli is not None:
        return cli
    return os.environ.get(env, default)


def metadata(args: argparse.Namespace | None = None) -> dict[str, str]:
    def get(name: str, env: str, default: str = "") -> str:
        return value(getattr(args, name) if args is not None else None, env, default)

    return {
        "repository": get("repository", "GITHUB_REPOSITORY"),
        "runner_image": get("runner_image", "ImageOS"),
        "runner_image_version": get("runner_image_version", "ImageVersion"),
        "dotnet_sdk": get("dotnet_sdk", "HEARTH_DOTNET_SDK"),
        "python": get("python_version", "HEARTH_PYTHON_VERSION"),
        "msvc_tools": get("msvc_tools", "HEARTH_MSVC_TOOLS"),
        "executable_signature": get("executable_signature", "HEARTH_EXECUTABLE_SIGNATURE", "unknown"),
        "native_origin": get("native_origin", "HEARTH_NATIVE_ORIGIN", "unknown"),
        "manifest_signature": get("manifest_signature", "HEARTH_MANIFEST_SIGNATURE", "unsigned"),
    }


def provenance(artifact: str, digest: str, version: str, commit: str, ref: str, files: dict[str, bytes], meta: dict[str, str]) -> dict:
    hashes = {name: hashlib.sha256(files[name]).hexdigest() for name in sorted(files)}
    sources = (line.split(None, 3) for line in git("ls-tree", commit, "--", ".").splitlines())
    return {
        "schemaVersion": "1.1",
        "artifact": artifact,
        "sha256": digest,
        "version": version,
        "kind": build_kind(version, ref, commit),
        "source": {
            "repository": meta["repository"],
            "ref": ref,
            "commit": commit,
        },
        "build": {
            "recordedUtc": recorded_utc(),
            "runnerImage": meta["runner_image"],
            "runnerImageVersion": meta["runner_image_version"],
            "target": "win-x64",
            "selfContained": False,
            "dotnetSdk": meta["dotnet_sdk"],
            "python": meta["python"],
            "msvcTools": meta["msvc_tools"],
        },
        # The library has no version and no commit in it, and each build of it has another hash. So its origin is only what the builder says.
        # The sources are those of this commit, as git blobs.
        "nativeLibrary": {
            "sha256": next(value for name, value in hashes.items() if name.endswith("release/HearthSurface.dll")),
            "origin": meta["native_origin"],
            "sources": {name: blob for _, _, blob, name in sources if name.endswith(".hlsl") or name in ("Surface.cpp", "build-native.cmd")},
        },
        "files": hashes,
        "executableSignature": meta["executable_signature"],
        "manifestSignature": meta["manifest_signature"],
    }


def write_zip(path: Path, files: dict[str, bytes]) -> str:
    """Write sorted members with fixed dates, read them back, and return the SHA-256."""
    names = sorted(files)
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as archive:
        for name in names:
            info = zipfile.ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            archive.writestr(info, files[name])
    with zipfile.ZipFile(path) as archive:
        require(archive.namelist() == names, "Archive member verification failed")
        require(archive.testzip() is None, "Archive CRC verification failed")
    return sha256_file(path)


def install(made: Path, outputs: tuple[Path, ...]) -> None:
    """Move finished files from made to their place. If one move fails, bring back the state from before."""
    for path in outputs:
        if path.exists() and path.is_dir() != (made / path.name).is_dir():
            kind = "directory" if path.is_dir() else "file"
            raise ValueError(f"Unexpected {kind} at output path: {path}. Move it away and retry.")
    # Not inside the temporary folder of the caller: a backup that cannot be put back must survive.
    backup = Path(tempfile.mkdtemp(prefix=".hearth-backup-", dir=outputs[0].parent))
    placed = []
    try:
        for path in outputs:
            if path.exists():
                os.replace(path, backup / path.name)
            os.replace(made / path.name, path)
            placed.append(path)
    except BaseException as error:
        stuck = []
        for path in outputs:
            try:
                if path in placed and path.is_dir():
                    shutil.rmtree(path)
                elif path in placed:
                    path.unlink()
                if (backup / path.name).exists():
                    os.replace(backup / path.name, path)
            except OSError:
                stuck.append(path.name)
        kept = any(backup.iterdir())
        if not kept:
            backup.rmdir()
        if stuck:
            where = f" Earlier files are kept in {backup}" if kept else ""
            raise OSError(f"{error}. Could not restore: {', '.join(stuck)}.{where}") from error
        raise
    shutil.rmtree(backup, ignore_errors=True)
    if backup.exists():
        print(f"Packages are complete. Delete the earlier files yourself: {backup}", file=sys.stderr)


def add_metadata_options(parser: argparse.ArgumentParser) -> None:
    for option in ("--repository", "--runner-image", "--runner-image-version", "--dotnet-sdk", "--python-version",
                   "--msvc-tools", "--native-origin", "--executable-signature", "--manifest-signature"):
        parser.add_argument(option)


def check_source_file(path: Path, label: str) -> None:
    require(not path.is_symlink(), f"Refusing symlink in package input: {label}")
    require(path.suffix.lower() not in FORBIDDEN, f"Forbidden package input: {label}")


def stage_tree(source: Path, destination: Path, label: str, skip_theme_junk: bool = False) -> None:
    for path in sorted(source.rglob("*")):
        if not path.is_file():
            continue
        relative = path.relative_to(source)
        parts = relative.parts
        if skip_theme_junk and ("__pycache__" in parts or path.name == "picker.py"):
            continue
        name = f"{label}/{relative.as_posix()}"
        check_source_file(path, name)
        target = destination / label / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(path, target)


def validate_staged(stage: Path) -> list[str]:
    names: list[str] = []
    for path in sorted(stage.rglob("*")):
        if not path.is_file():
            continue
        relative = path.relative_to(stage).as_posix()
        require(path.suffix.lower() not in FORBIDDEN, f"Forbidden staged file: {relative}")
        require("__pycache__" not in Path(relative).parts, f"Cache file in package: {relative}")
        if relative.startswith("themes/"):
            require(Path(relative).name != "picker.py", f"picker.py in package: {relative}")
        names.append(relative)
    names.sort()
    require(len(names) == len(set(names)), "Duplicate staged package paths")
    return names


def build_archive(release: Path, out: Path, version: str, commit: str, ref: str, meta: dict) -> dict[str, Path]:
    require(release.is_dir(), f"Release directory not found: {release}")
    require(bool(ref), "Ref is required")
    tag = version if version.startswith("v") else "v" + version
    require(VERSION_RE.fullmatch(tag) is not None, f"Invalid version: {version}")
    version = tag.removeprefix("v")
    commit = source_commit(commit)
    build_kind(version, ref, commit)
    check_app(release, version, commit)
    for name in DOC_FILES:
        require((ROOT / name).is_file(), f"Missing source file: {name}")
    require((ROOT / "themes").is_dir(), "Missing themes directory")

    out.mkdir(parents=True, exist_ok=True)
    zip_name = f"Hearth-{tag}-win-x64.zip"
    archive = out / zip_name
    checksum = out / (zip_name + ".sha256")
    provenance_path = out / (zip_name + ".provenance.json")

    with tempfile.TemporaryDirectory(prefix=".hearth-package-", dir=out) as temporary:
        temporary_root = Path(temporary)
        stage = temporary_root / "stage"
        stage.mkdir()
        stage_tree(release, stage, "release")
        stage_tree(ROOT / "themes", stage, "themes", skip_theme_junk=True)
        for name in DOC_FILES:
            shutil.copyfile(ROOT / name, stage / name)
        readme = stage / "README.md"
        text = readme.read_text(encoding="utf-8")
        raw_url = f"https://raw.githubusercontent.com/ppolkadot/Hearth/{commit}/Yukimi-Live.gif"
        text = text.replace("](Yukimi-Live.gif)", f"]({raw_url})")
        require("](Yukimi-Live.gif)" not in text, "README still links the GIF relatively")
        readme.write_text(text, encoding="utf-8")
        names = validate_staged(stage)
        require(all(not name.lower().endswith(".gif") for name in names), "GIF in package")

        made = temporary_root / "made"
        made.mkdir()
        files = {name: (stage / name).read_bytes() for name in names}
        digest = write_zip(made / archive.name, files)
        (made / checksum.name).write_bytes(f"{digest}  {archive.name}\n".encode("ascii"))
        record = provenance(archive.name, digest, version, commit, ref, files, meta)
        (made / provenance_path.name).write_bytes((json.dumps(record, indent=2) + "\n").encode("utf-8"))
        # Everything is written and checked. Only now replace earlier output.
        install(made, (archive, checksum, provenance_path))
    return {"archive": archive, "checksum": checksum, "provenance": provenance_path}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--ref", required=True)
    add_metadata_options(parser)
    args = parser.parse_args(argv)
    try:
        outputs = build_archive(args.release, args.out, args.version, args.commit, args.ref, metadata(args))
    except (OSError, ValueError) as error:
        print(f"Packaging error: {error}", file=sys.stderr)
        return 1
    for output in outputs.values():
        print(output)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
