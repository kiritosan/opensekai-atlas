import json
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from build_crew_v8 import MODEL, build


class CrewTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.source = Path(folder.name)
        self.target = self.source / "compiled"
        names = ["idle.motion3.json", "special.motion3.json", "loop.motion3.json"]
        model = {"files": names, "file": "demo.model3.json", "resultsOnly": True,
                 "motions": {"idle": {"loop": names[0]}, "fullCombo": {"entry": names[1]}},
                 "idleStages": [{"loop": names[2]}],
                 "sceneMotions": [{"idle": {"loop": names[0]}}]}
        data = {"groups": [{"id": "demo", "extensions": {MODEL: model}}]}
        with ZipFile(self.source / "demo.zip", "w") as archive:
            archive.writestr("pack.json", json.dumps(data))
            for name in names:
                archive.writestr(name, json.dumps({"Meta": {"Duration": 4}}))
        self.trigger = {"when": "idleLoops", "stage": 1, "value": 2, "play": "special"}
        self.step = {"motion": "fullCombo.entry", "loops": 2, "offset": 1}
        self.routes = {"demo": {"performances": {"special": [self.step]}, "triggers": [self.trigger]}}

    def test_preview_build_and_reauthor(self):
        build(self.source, self.target, self.routes, preview=True)
        self.assertFalse((self.target / "demo.zip").exists())
        row = json.loads((self.target / "audit.json").read_text())["demo"]
        self.assertEqual(row["unreachable"], [])
        self.assertEqual(row["timeline"][0]["startAfterExit"], 8)
        self.assertEqual(row["timeline"][0]["duration"], 6)
        build(self.source, self.target, self.routes)
        definitions = json.loads((self.target / "definitions.json").read_text())
        definitions["demo"]["triggers"][0]["value"] = 3
        output = self.target / "updated"
        build(self.target, output, {}, definitions)
        with ZipFile(output / "demo.zip") as archive:
            model = json.loads(archive.read("pack.json"))["groups"][0]["extensions"][MODEL]
            self.assertNotIn("motions", model)
            self.assertEqual(model["crew"]["triggers"][0]["value"], 3)

    def test_orphan_and_unused_sequence_are_rejected(self):
        with self.assertRaises(ValueError):
            build(self.source, self.target, {})
        self.routes["demo"]["triggers"].clear()
        with self.assertRaises(ValueError):
            build(self.source, self.target, self.routes)

    def test_reject_invalid_timings_stages_and_unavailable_cues(self):
        for field, value in [("offset", 4), ("loops", 0), ("voiceDelay", 3), ("voice", "crew.combo")]:
            with self.subTest(field=field), self.assertRaises(ValueError):
                build(self.source, self.target, self.routes,
                      {"demo": self.definition_with_step(field, value)})
        for field, value in [("stage", 2), ("when", "unknown"), ("priority", 101), ("value", -1)]:
            original = self.trigger.copy()
            self.trigger[field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                build(self.source, self.target, self.routes)
            self.trigger.clear()
            self.trigger.update(original)

    def definition_with_step(self, field, value):
        build(self.source, self.target, self.routes, preview=True)
        crew = json.loads((self.target / "definitions.json").read_text())["demo"]
        crew["performances"]["special"][0][field] = value
        return crew
