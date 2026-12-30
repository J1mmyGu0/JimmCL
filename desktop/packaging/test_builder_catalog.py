"""Offline packaging checks. No real profile, network, SDK or launcher required."""
import hashlib
import io
from pathlib import Path
import struct
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch
import zlib

if __package__:
    from . import package
else:
    import package


def synthetic(provider):
    return hashlib.sha256(("packaging test " + provider).encode()).hexdigest().encode("ascii")


def assembly(catalog):
    result = b""
    for name, payload in (("CurseForge", catalog.curseforge), ("Builder", catalog.builder)):
        if payload is not None:
            result += f"JimmCL.{name}.zlib".encode("ascii") + struct.pack("<I", len(payload)) + payload
    return result


class BuilderCatalogTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.profile = self.root / "JimmCL.Build"
        self.target = self.root / "publish"
        self.target.mkdir()
        self.dll = self.target / "JimmCL.dll"
        # Do not let a test look up any real distribution or runtime setting.
        fake_os = SimpleNamespace(name="nt", environ={"LOCALAPPDATA": str(self.root)})
        env = patch.object(package, "os", fake_os)
        env.start()
        self.addCleanup(env.stop)
        reader = patch.object(package, "profile_key", side_effect=lambda path, name: synthetic(name))
        self.read_key = reader.start()
        self.addCleanup(reader.stop)

    def provision(self):
        self.profile.mkdir()
        for name in ("curseforge.dpapi", "builder.dpapi"):
            (self.profile / name).touch()
        return package.catalog_resource(False)

    def test_public_build_does_not_load_credentials(self):
        self.assertIsNone(package.catalog_resource(False))
        self.assertEqual(package.catalog_flags(self.root, None), [])
        self.read_key.assert_not_called()
        self.dll.write_bytes(b"public build")
        package.verify_catalog(self.target, None)
        for name in ("Builder", "CurseForge"):
            self.dll.write_bytes(f"JimmCL.{name}.zlib".encode("ascii"))
            with self.assertRaisesRegex(ValueError, name):
                package.verify_catalog(self.target, None)

    def test_missing_builder_stops_normal_and_stdin_modes(self):
        self.profile.mkdir()
        (self.profile / "curseforge.dpapi").touch()
        for pipe in (False, True):
            with self.assertRaisesRegex(ValueError, "builder.dpapi"):
                package.catalog_resource(pipe)
        self.read_key.assert_not_called()

    def test_cli_reuses_one_profile_for_all_targets_and_allows_public_builds(self):
        args = ["package.py", "--rid", "all", "--output", str(self.target)]
        for configured in (False, True):
            if configured:
                self.provision()
                self.read_key.reset_mock()
            with patch.object(sys, "argv", args), patch.object(package, "package") as publish:
                package.main()
            self.assertEqual(self.read_key.call_count, 2 if configured else 0)
            self.assertEqual([call.args[0] for call in publish.call_args_list], package.RIDS)
            shared = publish.call_args_list[0].args[-1]
            self.assertEqual(shared is not None, configured)
            self.assertTrue(all(call.args[-1] is shared for call in publish.call_args_list))

    def test_bad_profile_fails_without_echoing_input(self):
        self.provision()
        self.read_key.side_effect = lambda _, p: synthetic(p) + (b"\n" if p == "Builder" else b"")
        with self.assertRaisesRegex(ValueError, "^Invalid Builder distribution key input$"):
            package.catalog_resource(False)

    def test_curseforge_pipe_does_not_replace_builder(self):
        for configured in (False, True):
            if configured:
                self.provision()
            stream = SimpleNamespace(isatty=lambda: False, buffer=io.BytesIO(synthetic("piped") + b"\r\n"))
            with patch.object(sys, "stdin", stream):
                resources = package.catalog_resource(True)
            self.assertTrue(zlib.decompress(resources.curseforge) == synthetic("piped"))
            self.assertEqual(resources.builder is not None, configured)
            if configured:
                self.assertTrue(zlib.decompress(resources.builder) == synthetic("Builder"))
            self.dll.write_bytes(assembly(resources))
            package.verify_catalog(self.target, resources if configured else resources.curseforge)

    def test_flags_and_linux_staging_verifier_require_both_resources(self):
        resources = self.provision()
        self.assertEqual([args.args[1] for args in self.read_key.call_args_list], ["CurseForge", "Builder"])
        flags = package.catalog_flags(self.root, resources)
        self.assertEqual(flags, [f"-p:JimmCLCatalogResource={self.root / 'catalog.zlib'}",
                                 f"-p:JimmCLBuilderResource={self.root / 'builder.zlib'}"])
        for file, provider in (("catalog.zlib", "CurseForge"), ("builder.zlib", "Builder")):
            self.assertTrue(zlib.decompress((self.root / file).read_bytes()) == synthetic(provider))
        valid = assembly(resources)
        self.dll.write_bytes(valid)
        package.verify_catalog(self.target, resources)
        for bad in (valid.replace(b"JimmCL.Builder.zlib", b""),
                    valid.replace(resources.builder, b""),
                    valid.replace(resources.curseforge, b"")):
            self.dll.write_bytes(bad)
            with self.assertRaisesRegex(ValueError, "resource"):
                package.verify_catalog(self.target, resources)

    def test_short_mock_values_do_not_match_unrelated_files(self):
        resources = package.CatalogResources(zlib.compress(b"a"), zlib.compress(b"b"))
        self.dll.write_bytes(assembly(resources))
        package.verify_catalog(self.target, resources)

    def test_publish_tree_rejects_sidecars_and_uncompressed_data(self):
        resources = self.provision()
        self.dll.write_bytes(assembly(resources))
        subdir = self.target / "content"
        subdir.mkdir()
        for name in ("builder.zlib", "catalog.zlib", "Builder.dpapi", "JimmCL.Builder.zlib"):
            path = subdir / name
            path.touch()
            with self.assertRaisesRegex(ValueError, "distribution file"):
                package.verify_catalog(self.target, resources)
            path.unlink()
        # An in-memory fake file exercises both encodings and a read boundary.
        fake = subdir / "extra.dat"
        fake.touch()
        original = Path.open
        for provider in ("CurseForge", "Builder"):
            for encoding in ("ascii", "utf-16le"):
                data = b"." * (1024 * 1024 - 7) + synthetic(provider).decode("ascii").encode(encoding)
                def read(path, *args, **kwargs):
                    return io.BytesIO(data) if path == fake else original(path, *args, **kwargs)
                with patch.object(Path, "open", read), self.assertRaisesRegex(ValueError, "Uncompressed"):
                    package.verify_catalog(self.target, resources)

    def test_all_packagers_stop_when_publish_drops_builder(self):
        resources = self.provision()
        def publish(command, **kwargs):
            props = [arg.split("=", 1)[0] for arg in command if arg.startswith("-p:")]
            self.assertIn("-p:JimmCLCatalogResource", props)
            self.assertIn("-p:JimmCLBuilderResource", props)
            target = Path(command[command.index("--output") + 1])
            target.mkdir(parents=True)
            missing = package.CatalogResources(resources.curseforge, None)
            (target / "JimmCL.dll").write_bytes(assembly(missing))

        with patch.object(package.subprocess, "run", side_effect=publish), \
                patch.object(package, "include_pcl_help", side_effect=AssertionError("verification skipped")):
            for rid in package.RIDS:
                with self.subTest(rid=rid), self.assertRaisesRegex(ValueError, "Builder"):
                    package.package(rid, self.root, "1.0.0", "1.0.0", catalog=resources)
                if rid.startswith("win-"):
                    for online in (True, False):
                        with self.subTest(rid=rid, online=online), self.assertRaisesRegex(ValueError, "Builder"):
                            package.windows_single(rid, self.root, "1.0.0", "1.0.0",
                                                   catalog=resources, online_only=online)


if __name__ == "__main__":
    unittest.main()
