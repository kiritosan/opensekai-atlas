import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from build_character_packs import CATALOG, performance, route
from compose_outfits import combine, MODEL, SCRIPT


class CharacterCatalogTests(unittest.TestCase):
    def test_repairs_read_original_entries_before_replacing_them(self):
        for suit in ("rasis-hexathlon-game", "rasis-hexathlon-bpl"):
            model = {"motions": {"fullCombo": {"entry": "intro"}},
                     "idleStages": [{"entry": "first"}, {"entry": "second"}, {}]}
            performance(model, suit)
            performance(model, suit)
            self.assertEqual([item["entry"] for item in model["idleStages"]], ["intro", "first", "second"])

    def test_compose_only_reviewed_outfits_and_reject_wrong_stage_bank(self):
        def group(suit, banks):
            return {"extensions": {
                SCRIPT: {"characterId": "role", "costumeId": suit},
                MODEL: {"files": ["model.moc3", suit], "motions": {"idle": {"loop": suit}},
                        "speech": banks, "idleStages": [{}] if suit == "game" else []},
                "opensekai.companion": {"hud.companion.idle": {"file": "thumb"}}}}
        base = group("game", ["a", "b"])
        before, after = group("first", ["a"]), group("last", ["b"])
        manifest = {"groups": [base, before, after, group("other", [])]}
        files = dict.fromkeys(["model.moc3", "game", "first", "last", "thumb", "other", "unused"])
        rules = {"suit": {"game": "game", "name": "Suit", "scenes": ["first", "last"]}}
        before["extensions"][MODEL]["speech"] = ["b"]
        with self.assertRaises(ValueError):
            combine(manifest, files, rules)
        before["extensions"][MODEL]["speech"] = ["a"]
        combine(manifest, files, rules)
        self.assertEqual(len(manifest["groups"]), 2)
        self.assertNotIn("unused", files)
        self.assertEqual(base["extensions"][SCRIPT]["costumeId"], "suit")
        self.assertEqual([s["idle"]["loop"] for s in base["extensions"][MODEL]["sceneMotions"]],
                         ["first", "last"])

    def test_labels_are_distinct_and_routes_are_explicit(self):
        for row in CATALOG["characters"].values():
            self.assertTrue(row["name"].strip())
            labels = list(row["outfits"].values())
            self.assertEqual(len(labels), len(set(labels)), row)
        banks = ["vo035_konoha_before", "vo035_konoha_after"]
        self.assertEqual(route("konoha", "konoha-kiskil", 1, banks), banks)
        with self.assertRaises(ValueError):
            route("konoha", "konoha-kiskil", 1, banks[:1])
