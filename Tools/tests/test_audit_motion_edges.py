import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from audit_motion_edges import compare, endpoints, transitions
from companion_report import report
from build_character_packs import performance, route
from voice_index import classify, translations, CAPTIONS, LIVE


class MotionAuditTests(unittest.TestCase):
    def test_stage_routes_are_explicit(self):
        banks = ["vo035_konoha_before", "vo035_konoha_after"]
        self.assertEqual(route("konoha", "konoha-kiskil", 1, banks), banks)
        self.assertEqual(route("konoha", "konoha-kiskil-b", 0, banks), banks[1:])
        self.assertEqual(route("kanade", "normal", 0, ["a", "b"]), [])
        with self.assertRaises(ValueError):
            route("other", "normal", 0, ["a", "b"])
        with self.assertRaises(ValueError):
            route("konoha", "konoha-kiskil", 1, banks[:1])

    def test_export_pairs_stage_entries_with_the_next_loop(self):
        model = {"motions": {"fullCombo": {"entry": "09"}},
                 "idleStages": [{"entry": "11"}, {"entry": "13"}, {}]}
        performance(model, "rasis-hexathlon-game")
        self.assertEqual([s["entry"] for s in model["idleStages"]], ["09", "11", "13"])
        solo = {"motions": {"hello": {"entry": "in"}, "fullCombo": {"entry": "out"}}}
        performance(solo, "usagi-saihate-game")
        self.assertEqual(solo["motions"]["idle"], {"entry": "in", "exit": "out"})

    def test_report_only_emits_structured_events(self):
        prefix = "Unity [CompanionReport] ms=12000 stage=2 cue=crew.combo status="
        result = report(["private", prefix + "started clip=abcdef mode=Fixed private",
                         prefix + "cooldown clip=- mode=Fixed"])
        self.assertIn("已启动 1 次，冷却中 1 次", result)
        self.assertIn("12.000 | 2", result)
        self.assertNotIn("private", result)
        with self.assertRaises(ValueError):
            report(["unrelated"])

    def test_localized_captions(self):
        for label in set(CAPTIONS) | set(LIVE):
            pair = dict(translations({"label": label, "caption_en": "Custom"}))
            self.assertEqual("+Custom", pair["en"])
            self.assertTrue(pair["ja"].startswith("+"))
        with self.assertRaises(ValueError):
            dict(translations({"label": "comp01", "caption_ja": "<bad>"}))

    def test_curve_types_and_absent_parameters(self):
        def motion(segments):
            return endpoints({"Meta": {"Duration": 1}, "Curves": [
                {"Target": "Parameter", "Id": "Eye", "Segments": segments}]})
        curve = motion([0, 0, 1, .2, .1, .3, .1, .4, 0, 2, .5, .1, 3, .8, .2, 0, 1, 1])
        self.assertEqual((1, 1, "Eye 1.00"), compare(curve, curve))
        self.assertEqual((0, 0, ""), compare(curve, {}))
        with self.assertRaises(ValueError):
            motion([0, 0, 1, .2, .1])

    def test_edges_include_exit_and_entry(self):
        pairs = list(transitions([{"loop": "a", "exit": "out"}, {"entry": "in", "loop": "b"}]))
        self.assertEqual([(e[2], e[3]) for e in pairs],
                         [("a", "a"), ("a", "out"), ("b", "b"), ("in", "b"), ("out", "in")])

    def test_classification_requires_transcript_and_slot(self):
        def tag(label, text, uncertain="False"):
            return classify(dict(label=label, japanese=text, uncertain=uncertain,
                                 silent="False", asr_ok="True", duration_seconds="4"))
        self.assertTrue(tag("result18", "その調子").startswith("+@combo|"))
        self.assertFalse(tag("result18", "クリア、その調子").startswith("+@"))
        self.assertFalse(tag("result18", "その調子", "True").startswith("+"))
        self.assertFalse(tag("result22", "気を落とすな、練習").startswith("+@"))
        self.assertTrue(tag("arena03", "順調です。").startswith("+@combo|"))
        self.assertFalse(tag("arena03", "いい感じ！このまま一位").startswith("+"))
        self.assertFalse(tag("comp03", "PUC").startswith("+"))
        self.assertFalse(tag("comp05", "UC").startswith("+"))
        self.assertTrue(tag("comp03", "U.C.").startswith("+"))
