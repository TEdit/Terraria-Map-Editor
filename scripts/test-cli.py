"""Run the published CLI against the same world fixtures used in desktop CI."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
import zipfile


FIXTURES = Path(__file__).resolve().parents[1] / "src/TEdit.Tests/WorldFiles"
CLI = Path(sys.argv.pop(1)).resolve() / ("TEdit.Cli.exe" if os.name == "nt" else "TEdit.Cli")


class CliTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory(prefix="tedit cli ")
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)

    def world(self, modded=False):
        if modded:
            archive = FIXTURES / "CalamitySmall.wld.zip"
        else:
            archive = max(FIXTURES.glob("v*.wld.zip"),
                          key=lambda p: tuple(map(int, p.name[1:-8].split("."))))
        world = self.root / "input.wld"
        with zipfile.ZipFile(archive) as files:
            name = next(n for n in files.namelist() if n.endswith(".wld"))
            world.write_bytes(files.read(name))
        if modded:
            shutil.copyfile(FIXTURES / "CalamitySmall.twld", world.with_suffix(".twld"))
        return world

    def cli(self, *args, success=True):
        result = subprocess.run([CLI, *args, "--json"], cwd=self.root, capture_output=True,
                                encoding="utf-8", timeout=90)
        self.assertEqual(result.returncode == 0, success, (result.stdout, result.stderr))
        data = json.loads(result.stdout)
        self.assertEqual(data["success"], success)
        if not success:
            self.assertTrue(data["error"])
        return data

    def test_script_round_trip(self):
        original = self.world()
        before = original.read_bytes()
        info = self.cli("info", original)
        self.assertGreater(info["width"], 0)
        self.assertGreater(info["height"], 0)
        self.assertGreater(info["version"], 0)
        self.assertIn("seed", info)
        self.assertFalse(info["modded"])
        self.assertTrue(self.cli("validate", original)["valid"])
        js = self.root / "paint.js"
        js.write_text("print('painting'); tools.setTilePickerTile(2); "
                      "tile.setType(1,1,tools.getTilePickerTile()); world.title='Edited'; "
                      "if (tools.save() || tools.saveAs('other') || tools.load('other')) throw Error('file access');")
        output = self.root / "new world.wld"
        self.cli("run", js, original, "--out", output)
        self.assertEqual(original.read_bytes(), before)
        self.assertFalse((self.root / "other.wld").exists())
        self.assertEqual(self.cli("info", output)["title"], "Edited")
        painted = output.read_bytes()
        lua = self.root / "verify.lua"
        lua.write_text("assert(tile.getTileType(1,1)==2); tile.setType(1,1,3)")
        self.cli("run", lua, output, "--in-place")
        self.assertEqual(Path(str(output) + ".TEdit").read_bytes(), painted)
        self.assertTrue(self.cli("validate", output)["valid"])

    def test_failures_preserve_files(self):
        world = self.world()
        before = world.read_bytes()
        broken = self.root / "broken.wld"
        broken.write_bytes(b"invalid")
        self.assertFalse(self.cli("validate", broken, success=False)["valid"])
        js = self.root / "fail.js"
        js.write_text("world.title='Partial'; throw Error('stop')")
        output = self.root / "result.wld"
        self.cli("run", js, world, "--in-place", success=False)
        self.cli("run", js, world, "--out", output, success=False)
        self.assertFalse(output.exists())
        self.assertFalse(Path(str(world) + ".TEdit").exists())
        js.write_text("world.title='Replaced'")
        self.cli("run", js, world, success=False)
        self.cli("run", js, world, "--out", world, success=False)
        self.cli("run", js, world, "--out", broken, success=False)
        self.assertEqual(broken.read_bytes(), b"invalid")
        sidecar = output.with_suffix(".twld")
        sidecar.write_bytes(b"existing")
        self.cli("run", js, world, "--out", output, success=False)
        self.assertEqual(sidecar.read_bytes(), b"existing")
        self.assertFalse(output.exists())
        self.assertEqual(world.read_bytes(), before)

    def test_modded_export_preserves_pair(self):
        world = self.world(modded=True)
        sidecar = world.with_suffix(".twld")
        before = world.read_bytes(), sidecar.read_bytes()
        js = self.root / "edit.js"
        js.write_text("world.title='Modded copy'")
        self.cli("run", js, world, "--in-place", success=False)
        output = self.root / "copy.wld"
        self.cli("run", js, world, "--out", output)
        self.assertTrue(output.with_suffix(".twld").is_file())
        info = self.cli("info", output)
        self.assertTrue(info["modded"])
        self.assertEqual(info["title"], "Modded copy")
        self.assertEqual((world.read_bytes(), sidecar.read_bytes()), before)


if __name__ == "__main__":
    unittest.main()
