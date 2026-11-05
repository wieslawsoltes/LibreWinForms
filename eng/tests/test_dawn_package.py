#!/usr/bin/env python3
"""Exercise the post-pack boundary; fixture bytes are never native runtimes."""

import importlib.util
from pathlib import Path
import tempfile
import unittest
import warnings
import zipfile


ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("dawn_package", ROOT / "eng/librewinforms-verify-dawn-package.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class DawnPackageTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.staged = self.root / "staged"
        self.package = self.root / "fixture.nupkg"
        self.entries = []
        for name in module.PAYLOADS:
            source = self.staged / name
            source.parent.mkdir(parents=True, exist_ok=True)
            data = ("inert fixture: " + name).encode()
            source.write_bytes(data)
            self.entries.append((module.PREFIX + name, data))

    def write_package(self, entries):
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            with zipfile.ZipFile(self.package, "w") as archive:
                for name, data in entries:
                    archive.writestr(name, data)

    def test_exact_inventory_and_bytes(self):
        self.write_package(self.entries)
        module.verify(self.package, self.staged)

    def test_missing_all_or_one_runtime_rejected(self):
        for entries in ([], self.entries[:-1]):
            with self.subTest(count=len(entries)):
                self.write_package(entries)
                with self.assertRaisesRegex(ValueError, "runtime inventory differs"):
                    module.verify(self.package, self.staged)

    def test_extra_or_nested_notice_rejected(self):
        for name in (module.PREFIX + "extra.dll", self.entries[-1][0] + "/Dawn-LICENSE.txt"):
            self.write_package(self.entries + [(name, b"unwanted")])
            with self.assertRaisesRegex(ValueError, "runtime inventory differs"):
                module.verify(self.package, self.staged)

    def test_modified_bytes_rejected(self):
        self.write_package([(self.entries[0][0], b"changed")] + self.entries[1:])
        with self.assertRaisesRegex(ValueError, "differs from staged original"):
            module.verify(self.package, self.staged)

    def test_duplicate_member_rejected(self):
        self.write_package(self.entries + self.entries[:1])
        with self.assertRaisesRegex(ValueError, "Duplicate package member"):
            module.verify(self.package, self.staged)

    def test_missing_or_symlinked_source_rejected(self):
        self.write_package(self.entries)
        source = self.staged / module.PAYLOADS[0]
        source.unlink()
        with self.assertRaisesRegex(ValueError, "Missing original staged payload"):
            module.verify(self.package, self.staged)
        source.symlink_to(self.staged / module.PAYLOADS[1])
        with self.assertRaisesRegex(ValueError, "Missing original staged payload"):
            module.verify(self.package, self.staged)

    def test_empty_source_and_package_rejected(self):
        (self.staged / module.PAYLOADS[0]).write_bytes(b"")
        self.write_package([(self.entries[0][0], b"")] + self.entries[1:])
        with self.assertRaisesRegex(ValueError, "differs from staged original"):
            module.verify(self.package, self.staged)

    def test_post_pack_verification_precedes_consumer_copy(self):
        source = (ROOT / "eng/librewinforms-pack-source-first.sh").read_text()
        verify = source.index('python3 "${repo_root}/eng/librewinforms-verify-dawn-package.py"')
        self.assertLess(source.index('"${repo_root}/external/ProGPU/eng/progpu-pack.sh"'), verify)
        self.assertLess(verify, source.index('cp "${progpu_package_output}"/*.nupkg'))

    def test_dxc_package_uses_own_producer_verifier_before_consumer_copy(self):
        source = (ROOT / "eng/librewinforms-pack-source-first.sh").read_text()
        verify = source.index('"${repo_root}/external/ProGPU/eng/progpu-verify-dx12-package.sh"')
        self.assertLess(source.index('"${dotnet}" pack "${repo_root}/external/ProGPU/src/ProGPU.Backend.Dx12/'), verify)
        self.assertLess(verify, source.index('cp "${progpu_package_output}"/*.nupkg'))
        self.assertIn('"${progpu_package_output}/ProGPU.Backend.Dx12.${progpu_package_version}.nupkg"', source[verify:])


if __name__ == "__main__":
    unittest.main()
