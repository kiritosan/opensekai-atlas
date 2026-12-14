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


def classify(row):
    label = row["label"]
    jp = row["japanese"].strip()
    if row["silent"] != "False" or not jp:
        return "-静音"
    if row["uncertain"] != "False" or row["asr_ok"] != "True":
        return "-待复核"
    if label not in CAPTIONS or any(word in jp for word in ("クレジット", "アリーナ", "コナミ", "ボルテックス")):
        return "-仅试听"
    if label in ("comp03", "comp05") and "UC" not in jp.upper().replace(".", ""):
        return "-待复核"
    return "+" + (row.get("chinese") or CAPTIONS[label]).strip()[:60]


def build(source, root, output):
    with source.open(encoding="utf-8-sig", newline="") as stream:
        rows = {(r["pack"], r["category"] + " / " + r["label"]): r for r in csv.DictReader(stream)}
    index = {}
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
    if rows or not index:
        raise ValueError(f"Unmatched transcript rows: {len(rows)}")
    with ZipFile(output, "w", ZIP_DEFLATED) as archive:
        archive.writestr("voice-index.json", json.dumps(index, ensure_ascii=False))
    print(len(index), "unique entries,", sum(c.startswith("+") for c in index.values()), "automatic captions")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("source", "root", "output"):
        parser.add_argument(name, type=Path)
    build(**vars(parser.parse_args()))
