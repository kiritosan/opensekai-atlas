"""Build a private, metadata-only subtitle overlay from local ASR and installed bank ZIPs."""
import argparse
import csv
import json
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

# Short localized event captions, not verbatim translations.
CAPTIONS = {
    "entry01": "欢迎回来！", "entry02": "准备出发吧！",
    "cus03": "谢谢你选择我。", "cus05": "就这么决定了！",
    "comp01": "曲目通关！", "comp02": "全连！", "comp03": "全连，干得漂亮！",
    "comp04": "全完美！", "comp05": "全完美，太厉害了！", "comp07": "挑战失败了。",
    "result17": "你做到了！", "result18": "保持这个节奏！",
    "result19": "别灰心，还有机会。", "result20": "练习一下再来挑战吧。"
}


# Only opt in when BOTH the source slot and the transcript support the scene.
# The same slot can be a taunt, a grade report or a prompt in another bank.
LIVE = {
    "mode05": ("start", ("ゲームスタート", "始める", "行きましょう", "参りましょう"), "开始吧！"),
    "tt04": ("break", ("落ち着",), "别急，稳住！"),
    "arena06": ("low", ("最後まで諦めない", "最後まであきらめない", "諦めない。最後まで"), "坚持到最后！"),
    "mm02": ("start", ("この曲で", "この楽曲で"), "就选这首！"),
    "result18": ("combo", ("いい感じ", "その調子", "この調子", "順調", "やるじゃ", "ナイスプレイ", "やるわね", "素敵です"), "状态不错！"),
    "result22": ("break", ("切り替え", "気を落と", "元気出", "落ち込ま"), "别灰心，调整一下！"),
    "arena03": ("combo", ("順調", "いい調子", "いい感じ", "乗ってる", "最高じゃん"), "保持节奏！"),
    "arena04": ("low", ("最後まで", "油断", "慎重", "集中して", "気合い"), "稳住，坚持到底！"),
}


def classify(row):
    label = row["label"]
    jp = row["japanese"].strip()
    if row["silent"] != "False" or not jp:
        return "-silent"
    if row["uncertain"] != "False" or row["asr_ok"] != "True":
        return "-needs_review"
    if any(word in jp for word in ("クレジット", "アリーナ", "コナミ", "ボルテックス")):
        return "-preview_only"
    if label in LIVE:
        event, phrases, caption = LIVE[label]
        if (0 < float(row.get("duration_seconds") or 0) <= 6 and any(w in jp for w in phrases)
                and not any(w in jp for w in ("次", "また", "練習", "リベンジ", "勝負", "クリア", "失敗", "合格", "再挑戦", "負け", "勝", "一位", "終了", "UC", "チェーン"))):
            return f"+@{event}|" + (row.get("chinese") or caption).strip()[:60]
    if label not in CAPTIONS:
        return "-preview_only"
    token = jp.upper().replace(".", "").replace(" ", "")
    if (label == "comp03" and ("UC" not in token or "PUC" in token)) or (label == "comp05" and "PUC" not in token):
        return "-needs_review"
    return "+" + (row.get("chinese") or CAPTIONS[label]).strip()[:60]


SUMMARIES = {
    "entry01": ("Welcome back!", "おかえり！"), "entry02": ("Ready to go?", "準備はいい？"),
    "cus03": ("Thanks for choosing me.", "選んでくれてありがとう。"), "cus05": ("It's settled!", "決まりだね！"),
    "comp01": ("Track clear!", "クリア！"), "comp02": ("Full Combo!", "フルコンボ！"),
    "comp03": ("Great Full Combo!", "フルコンボ、お見事！"), "comp04": ("All Perfect!", "オールパーフェクト！"),
    "comp05": ("Amazing All Perfect!", "オールパーフェクト、すごい！"), "comp07": ("Track failed.", "クリア失敗。"),
    "result17": ("You did it!", "やったね！"), "result18": ("Keep it up!", "その調子！"),
    "result19": ("You can try again.", "また挑戦しよう。"), "result20": ("Practice and try again!", "練習して再挑戦しよう！"),
    "mode05": ("Let's start!", "始めよう！"), "tt04": ("Stay calm!", "落ち着いて！"),
    "arena06": ("Don't give up!", "最後まで諦めないで！"), "mm02": ("Let's play this one!", "この曲でいこう！"),
    "result22": ("Shake it off!", "気持ちを切り替えて！"), "arena03": ("Nice rhythm!", "いいリズム！"),
    "arena04": ("Stay focused!", "最後まで集中！"),
}


def translations(row):
    for lang, summary in zip(("en", "ja"), SUMMARIES[row["label"]]):
        text = (row.get("caption_" + lang) or "").strip() or summary
        if len(text.encode("utf-16-le")) > 160 or any(c in "<>" or not c.isprintable() for c in text):
            raise ValueError(f"Invalid caption for {row['label']} ({lang})")
        yield lang, "+" + text


def build(source, root, output, multilingual=False):
    with source.open(encoding="utf-8-sig", newline="") as stream:
        rows = {(r["pack"], r["category"] + " / " + r["label"]): r for r in csv.DictReader(stream)}
    index = {}
    selected = {}
    for path in sorted(root.glob("*/Voices/*.zip")):
        with ZipFile(path) as archive:
            pack = json.loads(archive.read("pack.json"))
        for group in pack["groups"]:
            for clip in group.get("extensions", {}).get("opensekai.voiceLibrary", []):
                row = rows.pop((path.stem, clip["name"]))
                key = clip["clip"] + "/" + clip["name"]
                caption = classify(row)
                if key not in index or caption.startswith("-"):
                    index[key] = caption
                    selected[key] = row
    if rows or not index:
        raise ValueError(f"Unmatched transcript rows: {len(rows)}")
    if multilingual:
        for key, row in selected.items():
            if index[key].startswith("+"):
                digest, name = key.split("/", 1)
                for lang, text in translations(row):
                    index[f"{digest}/@{lang}/{name}"] = text
    if len(index) > 12000 or any(len(key) > 129 for key in index):
        raise ValueError("Voice index exceeds import limits")
    with ZipFile(output, "w", ZIP_DEFLATED) as archive:
        archive.writestr("voice-index.json", json.dumps(index, ensure_ascii=False))
    print(len(index), "unique entries,", sum(index[key].startswith("+") for key in selected), "automatic captions")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("source", "root", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--multilingual", action="store_true")
    build(**vars(parser.parse_args()))
