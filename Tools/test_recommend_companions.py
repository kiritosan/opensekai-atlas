import json
import tempfile
import unittest
import zipfile
from pathlib import Path

from companion_collections import export
from recommend_companions import build


class CollectionTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "catalog.csv").write_text(
            "安装包,角色,服装,语音库\na.zip,a,red,hello\na-part2.zip,a,blue,hello\n", encoding="utf8")
        for path in ("Packs/a.zip", "Packs/a-part2.zip", "VoicePacks/hello.zip"):
            self.pack(path, ["one"])

    def pack(self, path, groups):
        dest = self.root / path
        dest.parent.mkdir(exist_ok=True)
        with zipfile.ZipFile(dest, "w") as z:
            z.writestr("pack.json", json.dumps(dict(packId=dest.stem, version="1",
                      groups=[dict(category="hud", id=g) for g in groups])))

    def test_upgrade_and_supplement(self):
        self.pack("MotionPacks/a.zip", ["one", "two"])
        build(self.root, [])
        folder = self.root / "RecommendedPacks/A"
        self.assertEqual((folder / "Characters/a.zip").read_bytes(), (self.root / "MotionPacks/a.zip").read_bytes())
        self.assertTrue((folder / "Characters/a-part2.zip").exists())
        self.assertTrue((folder / "Voices/hello.zip").exists())
        (folder / "Characters/a.zip").write_bytes(b"local")
        with self.assertRaises(ValueError):
            build(self.root, [])

    def test_collection_roundtrip(self):
        build(self.root, [])
        folder = self.root / "RecommendedPacks"
        export(folder)
        with zipfile.ZipFile(folder / "Collections/A.zip") as z:
            self.assertEqual(len(z.namelist()), 3)
            self.assertTrue(z.namelist()[0].startswith("atlas-v1/00-"))
            self.assertEqual(z.read(z.namelist()[0]), (self.root / "Packs/a.zip").read_bytes())

    def test_missing_group(self):
        self.pack("MotionPacks/a.zip", ["two"])
        with self.assertRaises(ValueError):
            build(self.root, [])
