import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import stage_praystation_mac as mac


class StageTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.base = Path(temp.name).resolve()
        self.dest = self.base / "Joint Practice"
        self.build = self.base / "game"
        self.build.mkdir()

    def test_existing_destination_is_untouched(self):
        self.dest.mkdir()
        with self.assertRaises(FileExistsError):
            mac.stage(self.dest)
        self.assertTrue(self.dest.is_dir())

    def test_linked_input_aborts_and_discards_partial_copy(self):
        (self.build / "first").write_text("first")
        (self.build / "second").symlink_to(self.build / "first")
        with patch.object(mac, "ROOT", self.build), patch.object(mac, "inputs", return_value=["first", "second"]):
            with self.assertRaises(ValueError):
                mac.stage(self.dest)
        self.assertFalse(self.dest.exists())

    def test_only_declared_game_dependencies(self):
        native = "runtimes/osx-arm64/native/libgame.dylib"
        library = {"runtime": {"lib/Game.dll": {}},
                   "runtimeTargets": {native: {}, "runtimes/osx-x64/native/other.dylib": {}}}
        deps = {"targets": {".NETCoreApp,Version=v10.0": {"game": library}}}
        (self.build / "Game.deps.json").write_text(json.dumps(deps))
        for extra in ("user_data/test.key", "logs/private.log", "server_config.toml",
                      "replays/test.zip", "other.dll", "runtimes/osx-arm64/native/unlisted.dylib"):
            path = self.build / extra
            path.parent.mkdir(parents=True, exist_ok=True)
            path.touch()
        self.assertEqual(set(mac.binaries(self.build, "Game")), {
            self.build / file for file in ("Game.deps.json", "Game.runtimeconfig.json", "Game.dll", native)
        })
