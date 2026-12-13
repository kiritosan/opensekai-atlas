import base64
import json
from pathlib import Path
import sys
import tempfile
import unittest
import wave
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from companion_studio import build


def fixture(root):
    image = root / "idle.png"
    image.write_bytes(base64.b64decode(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="))
    voice = root / "coach.wav"
    with wave.open(str(voice), "wb") as sound:
        sound.setparams((1, 2, 44100, 0, "NONE", ""))
        sound.writeframes(bytes(4410))
    return {"packId": "test.companion", "version": "1", "idle.png": str(image),
            "coach.png": str(image), "Coach.wav": str(voice)}


class StudioTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.out = self.root / "buddy.zip"
        self.project = fixture(self.root)

    def test_poses_and_voice(self):
        build(self.project, self.out)
        with ZipFile(self.out) as archive:
            self.assertEqual(set(archive.namelist()), {"pack.json", "poses/idle.png", "poses/coach.png", "voices/Coach.wav"})
            hud, audio = json.loads(archive.read("pack.json"))["groups"]
            self.assertEqual(hud["extensions"]["opensekai.companionModel"]["voiceGroup"], audio["id"])
            self.assertIn("audio.companionCoach", audio["slots"])

    def test_reject_bad_pack_without_replacing_previous(self):
        self.out.write_bytes(b"previous")
        for change in ({"idle.png": ""}, {"packId": "Bad!"}, {"hello.loop": "missing"}, {"Coach.wav": self.project["idle.png"]}):
            with self.assertRaises(ValueError):
                build({**self.project, **change}, self.out)
        self.assertEqual(self.out.read_bytes(), b"previous")

    def test_motion_and_model_directory_boundaries(self):
        model = self.root / "role.model3.json"
        refs = dict(Moc="role.moc3", Textures=["idle.png"])
        model.write_text(json.dumps(dict(FileReferences=refs)))
        (self.root / "role.moc3").write_bytes(b"MOC3")
        motion = self.root / "hello.motion3.json"
        motion.write_text("{}")
        face = self.root / "face.exp3.json"
        face.write_text(json.dumps({"Parameters": [{"Id": "Smile", "Value": 1, "Blend": "Add"}]}))
        self.project.update({"model": str(model), "hello.entry": str(motion), "hello.expression": str(face)})
        spec = build(self.project, self.out)["groups"][0]["extensions"]["opensekai.companionModel"]
        self.assertIn(spec["motions"]["hello"]["entry"], spec["files"])
        self.assertIn(spec["motions"]["hello"]["expression"], spec["files"])
        refs["Moc"] = "../other.moc3"
        model.write_text(json.dumps(dict(FileReferences=refs)))
        with self.assertRaises(ValueError):
            build(self.project, self.out)


if __name__ == "__main__":
    unittest.main()
