"""Inventory shared Live2D artwork. Matching files alone never authorize a merge."""
import argparse
import hashlib
import json
from collections import defaultdict
from pathlib import Path
from zipfile import ZipFile


def identity(z, model):
    refs = json.loads(z.read(model["file"]))["FileReferences"]
    folder = Path(model["file"]).parent
    return tuple(hashlib.sha256(z.read((folder / name).as_posix())).hexdigest()
                 for name in [refs["Moc"], *refs["Textures"]])


def audit(folder):
    artwork = defaultdict(list)
    for path in sorted(folder.glob("*.zip")):
        with ZipFile(path) as z:
            for group in json.loads(z.read("pack.json"))["groups"]:
                ext = group.get("extensions", {})
                model = ext.get("opensekai.companionModel")
                if not model:
                    continue
                script = ext["opensekai.companionScript"]
                artwork[identity(z, model)].append({
                    "pack": path.name, "role": script["characterId"], "outfit": script["costumeId"],
                    "stages": 1 + len(model.get("idleStages", [])), "speech": model.get("speech", []),
                    "actions": sorted(model["motions"]), "scenes": len(model.get("sceneMotions", []))})
    return list(artwork.values())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("report", type=Path)
    args = parser.parse_args()
    rows = audit(args.folder)
    args.report.write_text(json.dumps(rows, indent=2), encoding="utf8")
    print(sum(map(len, rows)), "outfits,", sum(len(row) > 1 for row in rows), "shared model sets")
