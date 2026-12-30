#!/usr/bin/env python3
"""Packaging tests using temporary fake release files; no network."""
from __future__ import annotations

import hashlib
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest import mock

ROOT = Path(__file__).resolve().parent
APP_FILES = (
    "Hearth.exe",
    "Hearth.dll",
    "HearthSurface.dll",
    "Hearth.deps.json",
    "Hearth.runtimeconfig.json",
)
DOCS = ("README.md", "RENDERING.md", "LICENSE", "NOTICE.md")
COMMIT = "0123456789abcdef0123456789abcdef01234567"
META_ENV = {
    "GITHUB_REPOSITORY": "ppolkadot/Hearth",
    "GITHUB_SHA": COMMIT,
    "GITHUB_REF": "refs/heads/main",
    "ImageOS": "win24",
    "ImageVersion": "20261201.1",
    "HEARTH_DOTNET_SDK": "10.0.301",
    "HEARTH_PYTHON_VERSION": "Python 3.11.9",
    "HEARTH_MSVC_TOOLS": "14.44.35207",
    "HEARTH_EXECUTABLE_SIGNATURE": "NotSigned",
}


def tree_files(path: Path) -> list[str]:
    return sorted(p.relative_to(path).as_posix() for p in path.rglob("*") if p.is_file())


def make_workspace(tmp: Path, plugin_version: str = "0.2.0") -> Path:
    root = tmp / "repo"
    root.mkdir()
    for name in ("build_plugin.py", "package.py"):
        shutil.copyfile(ROOT / name, root / name)
    ignore = shutil.ignore_patterns("__pycache__", "*.pyc", "picker.py")
    shutil.copytree(ROOT / "themes", root / "themes", ignore=ignore)
    shutil.copytree(ROOT / "plugin", root / "plugin")
    for name in DOCS:
        shutil.copyfile(ROOT / name, root / name)
    plugin_json = root / "plugin" / "plugin.json"
    data = json.loads(plugin_json.read_text(encoding="utf-8"))
    data["version"] = plugin_version
    plugin_json.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    # Fixtures that must never appear in a package.
    (root / "themes" / "scripts" / "picker.py").write_text("# stale picker\n", encoding="utf-8")
    cache = root / "themes" / "__pycache__"
    cache.mkdir(exist_ok=True)
    (cache / "junk.txt").write_text("must not be packaged\n", encoding="utf-8")
    release = root / "release"
    release.mkdir()
    for name in APP_FILES:
        (release / name).write_bytes(f"fake release {name}\n".encode())
    return root


def env_with_meta(extra: dict[str, str] | None = None) -> dict[str, str]:
    env = os.environ.copy()
    env.update(META_ENV)
    if extra:
        env.update(extra)
    return env


def run_package(
    root: Path,
    version: str = "v1.2.3",
    commit: str = COMMIT,
    ref: str = "refs/heads/main",
    env: dict[str, str] | None = None,
    extra: list[str] | None = None,
) -> subprocess.CompletedProcess[str]:
    args = [
        sys.executable,
        "-B",
        str(root / "package.py"),
        "--release",
        str(root / "release"),
        "--out",
        str(root / "out"),
        "--version",
        version,
        "--commit",
        commit,
        "--ref",
        ref,
    ] + (extra or [])
    return subprocess.run(args, cwd=root, env=env_with_meta(env), text=True, capture_output=True)


def run_plugin(root: Path, extra: list[str] | None = None, env: dict[str, str] | None = None) -> subprocess.CompletedProcess[str]:
    args = [sys.executable, "-B", str(root / "build_plugin.py")] + (extra or [])
    return subprocess.run(args, cwd=root, env=env_with_meta(env), text=True, capture_output=True)


def standalone_expected_members(root: Path) -> list[str]:
    names = [f"release/{name}" for name in APP_FILES]
    names += [f"themes/{name}" for name in tree_files(root / "themes") if "__pycache__" not in Path(name).parts and Path(name).name != "picker.py"]
    names += list(DOCS)
    return sorted(names)


def plugin_expected_members(root: Path) -> list[str]:
    names = [
        ".agents/plugins/marketplace.json",
        "plugins/hearth/.codex-plugin/plugin.json",
        "plugins/hearth/LICENSE",
        "plugins/hearth/NOTICE.md",
    ]
    names += [f"plugins/hearth/release/{name}" for name in APP_FILES]
    names += [
        "plugins/hearth/skills/themes/SKILL.md",
        "plugins/hearth/skills/themes/agents/openai.yaml",
        "plugins/hearth/skills/themes/scripts/themes.py",
        "plugins/hearth/skills/themes/scripts/vendor/LICENSE-tomlkit.txt",
        "plugins/hearth/skills/themes/assets/catalog.json",
        "plugins/hearth/skills/themes/assets/SOURCE.md",
    ]
    names += [
        "plugins/hearth/skills/themes/" + p.relative_to(root / "themes").as_posix()
        for p in sorted((root / "themes" / "scripts" / "vendor" / "tomlkit").glob("*.py"))
    ]
    names += [
        "plugins/hearth/skills/themes/" + p.relative_to(root / "themes").as_posix()
        for p in sorted((root / "themes" / "assets" / "licenses").rglob("*.txt"))
    ]
    return sorted(names)


class PackagingTests(unittest.TestCase):
    def setUp(self) -> None:
        # The CI runner describes its own build in these variables.
        for name in ("GITHUB_REF_TYPE", "GITHUB_REF_NAME", "HEARTH_BUILD_TAG"):
            os.environ.pop(name, None)
        self.temp = tempfile.TemporaryDirectory()
        self.root = make_workspace(Path(self.temp.name))

    def tearDown(self) -> None:
        self.temp.cleanup()

    def test_package_exact_members_links_gif_and_licenses(self) -> None:
        result = run_package(self.root)
        self.assertEqual(result.returncode, 0, result.stderr)
        archive_path = self.root / "out" / "Hearth-v1.2.3-win-x64.zip"
        self.assertTrue(archive_path.is_file())
        with zipfile.ZipFile(archive_path) as archive:
            names = archive.namelist()
            self.assertEqual(names, standalone_expected_members(self.root))
            self.assertEqual(names, sorted(names))
            self.assertFalse(any(name.lower().endswith(".gif") for name in names))
            self.assertFalse(any("picker.py" in name or "__pycache__" in name for name in names))
            readme = archive.read("README.md").decode("utf-8")
            self.assertIn(
                f"https://raw.githubusercontent.com/ppolkadot/Hearth/{COMMIT}/Yukimi-Live.gif",
                readme,
            )
            self.assertNotIn("](Yukimi-Live.gif)", readme)
            source_licenses = [p.relative_to(self.root).as_posix() for p in (self.root / "themes" / "assets" / "licenses").rglob("*.txt")]
            packaged_licenses = [name for name in names if name.startswith("themes/assets/licenses/")]
            self.assertGreater(len(source_licenses), 0)
            self.assertEqual(sorted(packaged_licenses), sorted(source_licenses))
            self.assertEqual(len(packaged_licenses), len(source_licenses))

    def test_package_refuses_forbidden_extensions(self) -> None:
        zip_path = self.root / "out" / "Hearth-v1.2.3-win-x64.zip"
        zip_path.parent.mkdir(parents=True, exist_ok=True)
        zip_path.write_bytes(b"OLD-OUTPUT")
        for suffix in (".pdb", ".pyc", ".jpg", ".png", ".gif", ".toml"):
            with self.subTest(suffix=suffix):
                forbidden = self.root / "release" / f"forbidden{suffix}"
                forbidden.write_bytes(b"bad")
                try:
                    result = run_package(self.root)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn("Forbidden", result.stderr)
                    self.assertEqual(zip_path.read_bytes(), b"OLD-OUTPUT")
                finally:
                    forbidden.unlink()

    def test_build_plugin_exact_members_and_outputs(self) -> None:
        result = run_plugin(self.root)
        self.assertEqual(result.returncode, 0, result.stderr)
        dist = self.root / "dist"
        archive_path = dist / "hearth-marketplace-0.2.0.zip"
        folder = dist / "hearth-marketplace-0.2.0"
        self.assertTrue(archive_path.is_file())
        self.assertTrue(folder.is_dir())
        with zipfile.ZipFile(archive_path) as archive:
            names = archive.namelist()
            self.assertEqual(names, plugin_expected_members(self.root))
            self.assertEqual(names, sorted(names))
            self.assertFalse(any("picker.py" in name or "__pycache__" in name or name.lower().endswith(".gif") for name in names))
            source_licenses = [p.relative_to(self.root / "themes").as_posix() for p in (self.root / "themes" / "assets" / "licenses").rglob("*.txt")]
            packaged = [name.removeprefix("plugins/hearth/skills/themes/") for name in names if name.startswith("plugins/hearth/skills/themes/assets/licenses/")]
            self.assertEqual(sorted(packaged), sorted(source_licenses))
        self.assertEqual(
            sorted(p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file()),
            plugin_expected_members(self.root),
        )

    def test_hashes_and_provenance_match(self) -> None:
        self.assertEqual(run_package(self.root).returncode, 0)
        self.assertEqual(run_plugin(self.root).returncode, 0)
        for zip_path, kind in (
            (self.root / "out" / "Hearth-v1.2.3-win-x64.zip", "standalone"),
            (self.root / "dist" / "hearth-marketplace-0.2.0.zip", "plugin"),
        ):
            with self.subTest(kind=kind):
                digest = hashlib.sha256(zip_path.read_bytes()).hexdigest()
                checksum_path = zip_path.with_name(zip_path.name + ".sha256")
                provenance_path = zip_path.with_name(zip_path.name + ".provenance.json")
                self.assertTrue(checksum_path.is_file())
                self.assertTrue(provenance_path.is_file())
                checksum_bytes = checksum_path.read_bytes()
                self.assertEqual(checksum_bytes, f"{digest}  {zip_path.name}\n".encode("ascii"))
                record = json.loads(provenance_path.read_text(encoding="utf-8"))
                self.assertEqual(record["schemaVersion"], "1.0")
                self.assertEqual(record["artifact"], zip_path.name)
                self.assertEqual(record["sha256"], digest)
                self.assertEqual(record["source"], {"repository": "ppolkadot/Hearth", "ref": "refs/heads/main", "commit": COMMIT})
                self.assertEqual(record["build"]["target"], "win-x64")
                self.assertIs(record["build"]["selfContained"], False)
                self.assertEqual(record["build"]["dotnetSdk"], "10.0.301")
                self.assertEqual(record["build"]["python"], "Python 3.11.9")
                self.assertEqual(record["build"]["msvcTools"], "14.44.35207")
                self.assertEqual(record["build"]["runnerImage"], "win24")
                self.assertEqual(record["build"]["runnerImageVersion"], "20261201.1")
                self.assertEqual(record["executableSignature"], "NotSigned")
                self.assertEqual(record["manifestSignature"], "unsigned")
                self.assertTrue(record["build"]["recordedUtc"].endswith("Z"))

    def test_stale_plugin_folder_keeps_old_zip_byte_identical(self) -> None:
        self.assertEqual(run_plugin(self.root).returncode, 0)
        dist = self.root / "dist"
        archive_path = dist / "hearth-marketplace-0.2.0.zip"
        folder = dist / "hearth-marketplace-0.2.0"
        stale = folder / "stale.txt"
        stale.write_text("stale\n", encoding="utf-8")
        sentinel = b"OLD-ZIP-MUST-SURVIVE"
        archive_path.write_bytes(sentinel)
        result = run_plugin(self.root)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(archive_path.read_bytes(), sentinel)
        self.assertTrue(stale.is_file())

    def test_plugin_injected_zip_write_failure_keeps_old_zip(self) -> None:
        self.assertEqual(run_plugin(self.root).returncode, 0)
        archive_path = self.root / "dist" / "hearth-marketplace-0.2.0.zip"
        sentinel = b"OLD-ZIP-SURVIVES-INJECTED-FAILURE"
        archive_path.write_bytes(sentinel)
        spec = importlib.util.spec_from_file_location("hearth_build_plugin_test", self.root / "build_plugin.py")
        assert spec and spec.loader
        module = importlib.util.module_from_spec(spec)
        sys.path.insert(0, str(self.root))
        self.addCleanup(sys.path.remove, str(self.root))
        spec.loader.exec_module(module)
        original = zipfile.ZipFile

        class FailingZip:
            def __init__(self, *args, **kwargs):
                self._inner = original(*args, **kwargs)

            def __enter__(self):
                return self

            def __exit__(self, *exc):
                self._inner.close()
                return False

            def write(self, *args, **kwargs):
                raise OSError("injected ZIP write failure")

            def writestr(self, *args, **kwargs):
                raise OSError("injected ZIP write failure")

            def __getattr__(self, name):
                return getattr(self._inner, name)

        zipfile.ZipFile = FailingZip
        try:
            with self.assertRaisesRegex(OSError, "injected"):
                module.build()
        finally:
            zipfile.ZipFile = original
        self.assertEqual(archive_path.read_bytes(), sentinel)

    def test_failed_swap_restores_every_earlier_output(self) -> None:
        sys.path.insert(0, str(self.root))
        self.addCleanup(sys.path.remove, str(self.root))
        modules = {}
        for name in ("package", "build_plugin"):
            spec = importlib.util.spec_from_file_location(name, self.root / f"{name}.py")
            assert spec and spec.loader
            modules[name] = importlib.util.module_from_spec(spec)
            with mock.patch.dict(sys.modules, modules):
                spec.loader.exec_module(modules[name])
        real_replace = os.replace

        def failing_replace(source, target):
            # Everything but the last new file can be moved into place.
            if Path(source).parent.name == "made" and Path(target).name.endswith(".provenance.json"):
                raise PermissionError("injected swap failure")
            real_replace(source, target)

        def snapshot(folder: Path) -> dict[str, bytes]:
            return {name: (folder / name).read_bytes() for name in tree_files(folder)} if folder.exists() else {}

        builds = {
            "out": lambda: modules["package"].build_archive(self.root / "release", self.root / "out", "v1.2.3", COMMIT, "main", modules["package"].metadata()),
            "dist": lambda: modules["build_plugin"].build(),
        }
        for folder, build in builds.items():
            for earlier in (False, True):
                with self.subTest(folder=folder, earlier=earlier):
                    if earlier:
                        build()
                    before = snapshot(self.root / folder)
                    (self.root / "release" / "Hearth.dll").write_bytes(f"changed {folder} {earlier}".encode())
                    with mock.patch("os.replace", failing_replace), self.assertRaisesRegex(PermissionError, "injected"):
                        build()
                    self.assertEqual(snapshot(self.root / folder), before)

    def test_plugin_label_and_tag_validation(self) -> None:
        old_zip = self.root / "dist" / "hearth-marketplace-0.2.0.zip"
        old_folder = self.root / "dist" / "hearth-marketplace-0.2.0"
        old_zip.parent.mkdir(parents=True, exist_ok=True)
        old_zip.write_bytes(b"OLD-RELEASE")
        old_folder.mkdir()
        result = run_plugin(self.root, ["--tag", "v9.9.9"])
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(old_zip.read_bytes(), b"OLD-RELEASE")
        self.assertEqual(run_plugin(self.root, ["--label", "check.7"]).returncode, 0)
        labeled = self.root / "dist" / "hearth-marketplace-0.2.0-check.7.zip"
        self.assertTrue(labeled.is_file())
        self.assertEqual(old_zip.read_bytes(), b"OLD-RELEASE")
        self.assertEqual(run_plugin(self.root, ["--tag", "v0.2.0"]).returncode, 0)


if __name__ == "__main__":
    unittest.main(verbosity=2)
