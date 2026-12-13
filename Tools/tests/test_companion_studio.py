import base64
import json
from pathlib import Path
import sys
import tempfile
import unittest
import wave
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from companion_studio import build, check_script, interactions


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

    def test_all_events_and_overlapping_regions(self):
        script = {"events": {str(i): [dict(pose=8, voice=5, line="你好"), dict(pose=1, voice=0, line="")]
                             for i in range(17)},
                  "regions": [dict(event=4, points=[[0, 0], [1, 0], [1, 1], [0, 1]]),
                              dict(event=6, points=[[0, 0], [0.5, 0], [0, 1]])]}
        self.project["script"] = script
        build(json.loads(json.dumps(self.project)), self.out)
        with ZipFile(self.out) as archive:
            hud = json.loads(archive.read("pack.json"))["groups"][0]
            self.assertEqual(hud["extensions"]["opensekai.companionScript"], script)

    def test_invalid_script(self):
        option = dict(pose=8, voice=1, line="hello")
        for invalid in ({"events": {"17": [option]}}, {"events": {"1": [option] * 9}},
                        {"events": {"1": [{**option, "line": "🎵" * 16}]}},
                        {"events": {"1": [{**option, "voice": -1}]}},
                        {"regions": [dict(event=6, points=[[0, 0], [1, 1], [0.5, 0.5]])]},
                        {"regions": [dict(event=4, points=[[0, 0], [1, -1], [1, 1]])]}):
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                check_script(invalid)

    @unittest.skipUnless(sys.platform == "win32", "Windows desktop editor")
    def test_editor_draw_and_apply(self):
        import tkinter as tk
        from tkinter import ttk
        root = tk.Tk()
        root.attributes("-alpha", 0)
        root.geometry("1x1+0+0")
        root.update()
        self.addCleanup(root.destroy)
        errors = []
        root.report_callback_exception = lambda _, error, trace: errors.append(error)
        window = interactions(root, self.project)
        window.attributes("-alpha", 0)
        root.update()

        def controls(parent):
            for child in parent.winfo_children():
                yield child
                yield from controls(child)

        widgets = list(controls(window))
        buttons = {b.cget("text"): b for b in widgets if isinstance(b, ttk.Button)}
        combo = [c for c in widgets if isinstance(c, ttk.Combobox)]
        entry = next(c for c in widgets if type(c) is ttk.Entry)
        tabs = next(c for c in widgets if isinstance(c, ttk.Notebook))
        canvas = next(c for c in widgets if isinstance(c, tk.Canvas))
        entry.insert(0, "第一句")
        buttons["新增组合"].invoke()
        entry.delete(0, "end")
        entry.insert(0, "第二句")
        tabs.select(1)
        root.update()
        self.assertTrue(canvas.winfo_ismapped())
        self.assertTrue(canvas.find_all())
        canvas.event_generate("<Button-1>", x=10, y=10)
        canvas.event_generate("<ButtonRelease-1>", x=90, y=100)
        combo[4].current(1)
        combo[5].current(2)
        for x, y in [(130, 110), (200, 250), (300, 200)]:
            canvas.event_generate("<Button-1>", x=x, y=y)
        buttons["完成多边形"].invoke()
        from unittest.mock import patch
        with patch("tkinter.messagebox.showerror") as show_error:
            buttons["应用到工程"].invoke()
            show_error.assert_not_called()
        self.assertEqual(errors, [])
        script = self.project["script"]
        self.assertEqual([o["line"] for o in script["events"]["0"]], ["第一句", "第二句"])
        self.assertEqual([(r["event"], len(r["points"])) for r in script["regions"]], [(4, 4), (6, 3)])
        build(self.project, self.out)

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
