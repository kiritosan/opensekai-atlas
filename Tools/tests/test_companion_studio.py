import base64
import json
from pathlib import Path
import sys
import tempfile
import unittest
import wave
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from companion_models import BUDGET, inspect_model, png_size, scan
from companion_studio import model_projects, model_browser, build, check_script, interactions, import_pack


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

    def test_wardrobe_shares_media_and_overrides_events(self):
        base = dict(self.project, script={"events": {"1": [{"line": "base", "pose": 0, "voice": 0}]}})
        alt = {"script": {"events": {"1": [{"line": "alt", "pose": 1, "voice": 0}]}}}
        catalog = dict(packId="demo", version="1", shared={"a": base}, costumes=[
            dict(characterId="a", costumeId="day", project={}),
            dict(characterId="a", costumeId="night", project=alt)])
        groups = build(catalog, self.out)["groups"]
        scripts = [g["extensions"]["opensekai.companionScript"] for g in groups[::2]]
        self.assertEqual([s["events"]["1"][0]["line"] for s in scripts], ["base", "alt"])
        with ZipFile(self.out) as archive:
            self.assertEqual(len(archive.namelist()), 3)
        catalog["costumes"].append(catalog["costumes"][0])
        with self.assertRaises(ValueError):
            build(catalog, self.out)

    def model_fixture(self):
        model = self.root / "actor.model3.json"
        (self.root / "actor.moc3").write_bytes(b"MOC3" + bytes([5]))
        (self.root / "idle.motion3.json").write_text("{}")
        (self.root / "hello.exp3.json").write_text('{"Parameters":[]}')
        refs = dict(Moc="actor.moc3", Textures=["idle.png"])
        model.write_text(json.dumps(dict(Version=3, FileReferences=refs)))
        self.project["model"] = str(model)
        return model, refs

    def test_merge_checks_motion_references_and_preserves_bytes(self):
        from merge_companions import merge
        from companion_assets import share_model
        self.model_fixture()
        motion = str(self.root / "idle.motion3.json")
        parts = []
        for suit in ("day", "night"):
            row = dict(characterId="one", costumeId=suit, project=dict(self.project, **{"idle.loop": motion}))
            parts.append(self.root / (suit + ".zip"))
            build(dict(packId=suit, version="1", costumes=[row]), parts[-1])
        report = merge(parts, self.out, "2")
        self.assertEqual(report["outfits"], 2)
        self.assertLess(report["after"], report["before"])
        with ZipFile(self.out) as z:
            data = {k: z.read(k) for k in z.namelist()}
        spec = json.loads(data["pack.json"])["groups"][0]["extensions"]["opensekai.companionModel"]
        self.assertEqual(data[spec["motions"]["idle"]["loop"]], Path(motion).read_bytes())
        spec["motions"]["idle"]["loop"] = "missing.motion3.json"
        with self.assertRaises(ValueError):
            share_model(spec, data, {})

    def test_different_models_share_dependencies_by_content(self):
        model, refs = self.model_fixture()
        rows = []
        for role in ("one", "two"):
            base = self.root / role
            base.mkdir()
            for key, raw in {"Moc": b"MOC3x", "Physics": b"{}"}.items():
                name = role + (".moc3" if key == "Moc" else ".physics3.json")
                (base / name).write_bytes(raw)
                refs[key] = name
            refs["Textures"] = [role + ".png"]
            (base / refs["Textures"][0]).write_bytes((self.root / "idle.png").read_bytes())
            main = base / model.name
            main.write_text(json.dumps(dict(FileReferences=refs, Name=role)))
            rows.append(dict(characterId=role, costumeId="day", project=dict(self.project, model=str(main))))
        build(dict(packId="duo", version="1", costumes=rows), self.out)
        with ZipFile(self.out) as z:
            models = [n for n in z.namelist() if n.endswith(".model3.json")]
            self.assertEqual(len(models), 2)
            a, b = [json.loads(z.read(n))["FileReferences"] for n in models]
            self.assertEqual(a, b)
            for name in [a["Moc"], a["Physics"], *a["Textures"]]:
                self.assertIn("models/" + name, z.namelist())
            self.assertEqual(sum(n.startswith("models/") for n in z.namelist()), 5)

    def test_style_round_trip(self):
        project = dict(self.project, backdrop="#11aa44", ornament=self.project["idle.png"])
        build(project, self.out)
        restored = json.loads(import_pack(self.out, self.root).read_text(encoding="utf-8"))
        self.assertEqual(restored["backdrop"], project["backdrop"])
        self.assertEqual(Path(restored["ornament"]).read_bytes(), Path(project["ornament"]).read_bytes())
        project["backdrop"] = "invalid"
        with self.assertRaises(ValueError):
            build(project, self.out)

    def test_motion_sets_share_model_and_media(self):
        self.model_fixture()
        motion = str(self.root / "idle.motion3.json")
        row = dict(characterId="one", costumeId="day", project=dict(self.project, **{"idle.loop": motion}),
                   motionSets={"alternate": {"hello.entry": motion}})
        data = dict(packId="album", version="1", costumes=[row])
        groups = build(data, self.out)["groups"]
        hud = [g["extensions"] for g in groups if g["category"] == "hud"]
        a, b = [x["opensekai.companionModel"] for x in hud]
        self.assertEqual(a["file"], b["file"])
        self.assertNotIn("hello", a["motions"])
        self.assertEqual(a["motions"]["idle"]["loop"], b["motions"]["hello"]["entry"])
        with ZipFile(self.out) as z:
            self.assertEqual(sum(f.endswith(".moc3") for f in z.namelist()), 1)
        row["motionSets"]["unsafe"] = {"model": "other.model3.json"}
        with self.assertRaises(ValueError):
            build(data, self.out)

    def test_standalone_voice_library(self):
        item = dict(file=self.project["Coach.wav"], events=[1, 7], caption="测试")
        data = dict(packId="test.voices", version="1", seriesId="author.singer", voiceLibrary=[item, item])
        group = build(data, self.out)["groups"][0]
        self.assertEqual(group["extensions"]["opensekai.companionSeries"], "author.singer")
        self.assertEqual(group["extensions"]["opensekai.voiceLibrary"][0]["events"], [1, 7])
        with ZipFile(self.out) as z:
            self.assertEqual(len(z.namelist()), 2)
        item["events"] = [31]
        with self.assertRaises(ValueError):
            build(data, self.out)

    def test_idle_sequence_roundtrip(self):
        model, refs = self.model_fixture()
        for name in ("next", "shift"):
            (self.root / (name + ".motion3.json")).write_text("{}")
        refs["Motions"] = {"Idle2": [{"File": "next.motion3.json"}], "Change2": [{"File": "shift.motion3.json"}]}
        model.write_text(json.dumps(dict(FileReferences=refs)))
        _, project = next(model_projects(self.root, self.project))
        self.assertEqual(set(project["idleStages"][0]), {"loop", "entry"})
        project["idleStages"][0]["exit"] = str(self.root / "shift.motion3.json")
        project["idle.loop"] = str(self.root / "next.motion3.json")
        project["idle.exit"] = str(self.root / "shift.motion3.json")
        build(project, self.out)
        restored = json.loads(import_pack(self.out, self.root).read_text(encoding="utf-8"))
        self.assertTrue(Path(restored["idleStages"][0]["entry"]).exists())
        self.assertTrue(Path(restored["idleStages"][0]["exit"]).exists())
        self.assertTrue(Path(restored["idle.exit"]).exists())
        project["idleStages"] *= 9
        with self.assertRaises(ValueError):
            build(project, self.out)

    def test_batch_template(self):
        self.model_fixture()
        report, project = next(model_projects(self.root, self.project, {"clear.entry": "idle.motion3.json"}))
        self.assertEqual(project["clear.entry"], project["idle.loop"])
        self.assertIn("hello.expression", project)
        self.assertEqual(report["issues"], [])

    def test_scan_isolates_bad_models_and_finds_animations(self):
        model, refs = self.model_fixture()
        bad = self.root / "broken"
        bad.mkdir()
        (bad / "other.model3.json").write_text("{}")
        report, invalid = list(scan(self.root))
        self.assertIn("error", invalid)
        self.assertEqual(report["moc_version"], 5)
        self.assertEqual(set(report["mapping"]), {"idle.loop", "hello.expression"})
        refs["Physics"] = "../outside.physics3.json"
        model.write_text(json.dumps(dict(FileReferences=refs)))
        with self.assertRaises(ValueError):
            inspect_model(model)

    def test_scan_resolves_explicit_groups_and_missing_motion(self):
        model, refs = self.model_fixture()
        (self.root / "another.model3.json").write_text("{}")
        (self.root / "01.motion3.json").write_text("{}")
        refs["Motions"] = {"Idle": [{"File": "01.motion3.json"}, {"File": "missing.motion3.json"}]}
        model.write_text(json.dumps(dict(FileReferences=refs)))
        report = inspect_model(model)
        self.assertEqual(set(report["mapping"]), {"idle.loop"})
        self.assertIn("missing.motion3.json", report["issues"][0])

    def test_texture_plan_and_non_destructive_export(self):
        from PIL import Image
        model, refs = self.model_fixture()
        refs["Textures"] = ["a.png", "b.png", "c.png"]
        for file in refs["Textures"]:
            Image.new("RGBA", (2304, 2304), (10, 20, 30, 128)).save(self.root / file)
        model.write_text(json.dumps(dict(FileReferences=refs)))
        report = inspect_model(model)
        self.assertGreater(report["before"], BUDGET)
        self.assertLessEqual(report["after"], BUDGET)
        before = (self.root / "a.png").read_bytes()
        build(self.project, self.out)
        self.assertEqual((self.root / "a.png").read_bytes(), before)
        with ZipFile(self.out) as z:
            self.assertEqual(png_size(z.read("model/a.png")), report["planned"]["a.png"])
            self.assertLess(report["planned"]["a.png"][0], 2048)

    @unittest.skipUnless(sys.platform == "win32", "Windows desktop editor")
    def test_model_browser_applies_missing_mappings(self):
        import tkinter as tk
        from tkinter import ttk
        import time
        model, _ = self.model_fixture()
        root = tk.Tk()
        root.attributes("-alpha", 0)
        root.update()
        self.addCleanup(root.destroy)
        project = {"hello.expression": "manual"}
        window = model_browser(root, project, str(self.root), lambda: None)
        window.attributes("-alpha", 0)
        button = next(b for b in window.winfo_children()[0].winfo_children() if isinstance(b, ttk.Button))
        deadline = time.monotonic() + 5
        while button.instate(["disabled"]) and time.monotonic() < deadline:
            root.update()
            time.sleep(.02)
        button.invoke()
        self.assertEqual(Path(project["model"]), model)
        self.assertEqual(project["hello.expression"], "manual")
        self.assertIn("idle.loop", project)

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

    def test_import_and_rebuild_companion(self):
        option = dict(pose=8, voice=4, line="早安", clip=self.project["Coach.wav"])
        self.project["script"] = dict(names=["击掌"], events={"18": [option], "23": [option]},
                                      regions=[dict(event=23, points=[[0, 0], [1, 0], [0, 1]])])
        original = build(self.project, self.out)
        with ZipFile(self.out) as archive:
            self.assertEqual(sum(name.startswith("voices/custom/") for name in archive.namelist()), 1)
            self.assertNotIn(str(self.root), archive.read("pack.json").decode())
        path = import_pack(self.out, self.root)
        restored = json.loads(path.read_text(encoding="utf-8"))
        self.assertEqual(build(restored, self.root / "rebuilt.zip"), original)
        self.assertNotEqual(import_pack(self.out, self.root), path)

    def test_import_rejects_traversal_and_bad_voice(self):
        self.project["script"] = dict(events={"17": [dict(pose=1, voice=0, line="", clip=self.project["Coach.wav"])]})
        build(self.project, self.out)
        with ZipFile(self.out) as source, ZipFile(self.root / "broken.zip", "w") as damaged:
            for name in source.namelist():
                damaged.writestr(name, b"bad" if name.startswith("voices/custom/") else source.read(name))
        with self.assertRaises(ValueError):
            import_pack(self.root / "broken.zip", self.root)
        with ZipFile(self.out, "a") as archive:
            archive.writestr("../escaped.png", b"bad")
        with self.assertRaises(ValueError):
            import_pack(self.out, self.root)
        self.assertFalse(list(self.root.glob("AtlasBuddy-*")))

    def test_invalid_script(self):
        option = dict(pose=8, voice=1, line="hello")
        for invalid in ({"events": {"23": [option]}}, {"events": {"1": [option] * 9}},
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
        with patch("tkinter.simpledialog.askstring", return_value="击掌"):
            buttons["新增事件"].invoke()
        combo[4].current(0)
        canvas.event_generate("<Button-1>", x=32, y=55)
        canvas.event_generate("<ButtonRelease-1>", x=100, y=98)
        tabs.select(0)
        root.update()
        with patch("tkinter.filedialog.askopenfilename", return_value=self.project["Coach.wav"]):
            buttons["绑定独立 WAV"].invoke()
        with patch("tkinter.messagebox.showerror") as show_error:
            buttons["应用到工程"].invoke()
            show_error.assert_not_called()
        self.assertEqual(errors, [])
        script = self.project["script"]
        self.assertEqual([o["line"] for o in script["events"]["0"]], ["第一句", "第二句"])
        self.assertEqual([(r["event"], len(r["points"])) for r in script["regions"]], [(4, 4), (6, 3), (23, 4)])
        self.assertEqual(script["events"]["23"][0]["clip"], self.project["Coach.wav"])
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
        imported = import_pack(self.out, self.root)
        restored = build(json.loads(imported.read_text(encoding="utf-8")), self.root / "rebuilt.zip")
        self.assertEqual(restored["groups"][0]["extensions"]["opensekai.companionModel"], spec)
        refs["Moc"] = "../other.moc3"
        model.write_text(json.dumps(dict(FileReferences=refs)))
        with self.assertRaises(ValueError):
            build(self.project, self.out)


if __name__ == "__main__":
    unittest.main()
