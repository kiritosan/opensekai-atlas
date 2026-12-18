"""Publish self-contained external Live2D packs from private authoring sources."""
import argparse
import hashlib
import io
import json
import math
import zipfile
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
from voice_index import build
from compose_outfits import combine
from companion_models import BUDGET, png_size, texture_copy

CATALOG = json.loads(Path(__file__).with_name("companion_catalog.json").read_text(encoding="utf8"))
ROUTES = CATALOG["routes"]
VERSION = "7.0.0"
EVENTS = {"entry01": [0], "entry02": [0], "cus03": [1], "cus05": [1],
          "comp01": [12, 13, 14], "comp02": [11], "comp03": [11],
          "comp04": [10], "comp05": [10], "comp07": [15, 16],
          "result17": [12], "result18": [13, 14], "result19": [15], "result20": [16]}


def route(role, suit, stages, banks):
    if role in ROUTES:
        default, overrides = ROUTES[role]["default"], ROUTES[role]["outfits"]
        keys = overrides.get(suit, [default] if default else [])
    elif len(banks) <= 1:
        keys = list(banks)
    else:
        raise ValueError(f"Define explicit routes for {role}")
    if len(keys) not in (0, 1, stages + 1) or not set(keys).issubset(banks):
        raise ValueError(f"Missing stage or bank for {role}/{suit}: {keys}")
    return keys


def speech(path, index, files):
    clips = []
    with ZipFile(path) as z:
        voices = json.loads(z.read("pack.json"))["groups"][0]["extensions"]["opensekai.voiceLibrary"]
        for voice in voices:
            digest, name = voice["clip"], voice["name"]
            tag = index[digest + "/" + name]
            if not tag.startswith("+"):
                continue
            scene, _, caption = tag[1:].partition("|")
            item = {"clip": digest, "name": name, "caption": caption if scene.startswith("@") else tag[1:],
                    "en": index[digest + "/@en/" + name][1:], "ja": index[digest + "/@ja/" + name][1:]}
            if scene.startswith("@"):
                item["cue"] = "crew." + scene[1:]
            else:
                item["events"] = EVENTS[name.split(" / ")[-1]]
            file = f"voices/custom/{digest}.wav"
            files[file] = z.read(file)
            if hashlib.sha256(files[file]).hexdigest() != digest:
                raise ValueError(file)
            clips.append(item)
    if not clips:
        raise ValueError(path)
    return clips


def write_pack(manifest, files):
    files["pack.json"] = json.dumps(manifest, ensure_ascii=False, separators=(",", ":")).encode()
    if len(files) > 256 or sum(map(len, files.values())) > 64 * 1024**2:
        raise ValueError((manifest["packId"], len(files), sum(map(len, files.values()))))
    data = io.BytesIO()
    with ZipFile(data, "w", ZIP_DEFLATED, compresslevel=2) as z:
        for key, value in sorted(files.items()):
            z.writestr(key, value)
    return data.getvalue()


def performance(model, suit):
    model["resultsOnly"] = True
    motions = model.get("motions", {})
    seq = model.get("idleStages", [])
    rule = CATALOG["repairs"].get(suit, {})
    if "entries" in rule:
        sources = rule["entries"]
        if len(sources) != len(seq):
            raise ValueError(f"Stage count changed for {suit}")
        if "entry" not in seq[rule["missingEntry"]]:
            entries = [None if k is None else (seq[k] if isinstance(k, int) else motions[k])["entry"] for k in sources]
            for stage, entry in zip(seq, entries):
                stage.pop("entry", None)
                if entry:
                    stage["entry"] = entry


def thumbnail(idle, archive):
    from PIL import Image
    # Material pack rectangles use PNG coordinates, with the origin at the top left.
    with Image.open(io.BytesIO(archive.read(idle["file"]))) as image:
        left, top, width, height = idle.pop("rect", (0, 0, *image.size))
        if not (0 <= left < left + width <= image.width and 0 <= top < top + height <= image.height):
            raise ValueError(idle["file"])
        data = io.BytesIO()
        image.crop((left, top, left + width, top + height)).save(data, format="PNG")
        idle["file"] = "thumbnail.png"
        return data.getvalue()


def fit_textures(z, model, files):
    textures = {name: png_size(files[name]) for name in model["files"] if name.endswith(".png")}
    decoded = sum(w * h * 4 for w, h in textures.values())
    if decoded <= BUDGET:
        return
    scale = math.sqrt(BUDGET / decoded)
    for name, (width, height) in textures.items():
        size = max(1, int(width * scale)), max(1, int(height * scale))
        files[name] = texture_copy(zipfile.Path(z, name), size)
    if sum(math.prod(png_size(files[name])) * 4 for name in textures) > BUDGET:
        raise ValueError("Model exceeds texture budget")


def convert(z, banks, index, audit, catalog_id, external=False):
    labels = CATALOG["characters"][catalog_id]
    m = json.loads(z.read("pack.json"))
    m["version"] = VERSION
    files = {n: z.read(n) for n in z.namelist() if n != "pack.json" and
             (external or not n.endswith(".wav")) and not n.endswith("/")}
    groups, sets = [], {}
    for g in m["groups"]:
        if g["category"] != "hud":
            if external:
                groups.append(g)
            continue
        ext = g["extensions"]
        ext.pop("opensekai.companionSeries", None)
        idle = ext["opensekai.companion"]["hud.companion.idle"]
        ext["opensekai.companion"] = {"hud.companion.idle": idle}
        model = ext["opensekai.companionModel"]
        if not model.get("file"):
            raise ValueError(g["id"])
        if g["id"].endswith(".fixed"):
            continue
        fit_textures(z, model, files)
        script = ext.setdefault("opensekai.companionScript", {})
        if external:
            script.update(characterId=g["id"].removeprefix("companion-"), costumeId="default")
        else:
            model.pop("voiceGroup", None)
            script.pop("events", None)
            performance(model, script["costumeId"])
        role, suit = script["characterId"], script["costumeId"]
        stages = len(model.get("idleStages", []))
        keys = route(role, suit, stages, banks) if not external else []
        if keys:
            model["speech"] = keys
            for bank in keys:
                if bank not in sets:
                    sets[bank] = {"characterId": role, "clips": speech(banks[bank], index, files)}
        script["characterName"] = labels["name"]
        g["displayName"] = labels["outfits"][suit] if labels["outfits"] else labels["name"]

        groups.append(g)
    m["groups"] = groups
    if sets:
        m.setdefault("extensions", {})["opensekai.speech"] = sets
    finalize(m, files, catalog_id, audit)
    return write_pack(m, files)


def finalize(m, files, catalog_id, audit):
    m["version"] = VERSION
    combine(m, files, CATALOG["compose"].get(catalog_id, {}))
    for group in m["groups"]:
        ext = group.get("extensions", {})
        if "opensekai.companionModel" not in ext:
            continue
        script = ext["opensekai.companionScript"]
        key = "/".join((m["packId"], script["characterId"], script["costumeId"]))
        if key in audit:
            raise ValueError(key)
        audit[key] = ext["opensekai.companionModel"].get("speech", [])


def lab_packs(src, audit):
    cues = {"audio.companionCombo": "crew.combo", "audio.companionComboAlt": "crew.combo",
            "audio.companionBreak": "crew.break"}
    for name in sorted(src.namelist()):
        with ZipFile(io.BytesIO(src.read(name))) as z:
            original = json.loads(z.read("pack.json"))
            for group in original["groups"]:
                if group["category"] != "hud":
                    continue
                ext = group["extensions"]
                role = group["id"].removeprefix("companion-")
                model = ext["opensekai.companionModel"]
                bank = model.pop("voiceGroup")
                slots = next(v["slots"] for v in original["groups"] if v["id"] == bank)
                idle = ext["opensekai.companion"]["hud.companion.idle"]
                ext["opensekai.companion"] = {"hud.companion.idle": idle}
                ext["opensekai.companionScript"] = {"characterId": role, "costumeId": "default"}
                paths = set(model["files"])
                files = {path: z.read(path) for path in paths}
                files["thumbnail.png"] = thumbnail(idle, z)
                fit_textures(z, model, files)
                label = CATALOG["characters"]["lab-" + role]["name"]
                group["displayName"] = ext["opensekai.companionScript"]["characterName"] = label
                clips = []
                for slot, entry in slots.items():
                    data = z.read(entry["file"])
                    digest = hashlib.sha256(data).hexdigest()
                    files[f"voices/custom/{digest}.wav"] = data
                    clips.append({"clip": digest, "name": Path(entry["file"]).stem, "cue": cues[slot]})
                model["speech"] = [role]
                manifest = dict(original, packId="local.atlas.lab." + role, version=VERSION, groups=[group])
                manifest["extensions"] = dict(original.get("extensions", {}))
                manifest["extensions"]["opensekai.metadata"] = {"displayName": "PLATiNA LAB · " + group["displayName"],
                                                               "icon": idle["file"]}
                manifest["extensions"]["opensekai.speech"] = {role: {"characterId": role, "clips": clips}}
                key = manifest["packId"] + "/" + role + "/default"
                if key in audit:
                    raise ValueError(key)
                audit[key] = [role]
                yield f"lab-{role}.zip", write_pack(manifest, files)


def publish(source, lab, guest, output):
    output.mkdir(exist_ok=True, parents=True)
    overlay = io.BytesIO()
    build(source.parent / "voice-transcripts.csv", source, overlay, multilingual=True)
    with ZipFile(overlay) as archive:
        index = json.loads(archive.read("voice-index.json"))
    audit = {}
    for path in sorted(source.glob("*/Characters/*.zip")):
        reason = CATALOG["characters"].get(path.stem, {}).get("exclude")
        if reason:
            if (output / path.name).exists():
                raise ValueError(f"Stale excluded character {path.name}. Use a fresh output directory.")
            print(f"Skipping {path.name}: {reason}")
            continue
        banks = {p.stem: p for p in (path.parent.parent / "Voices").glob("*.zip")}
        with ZipFile(path) as z:
            data = convert(z, banks, index, audit, path.stem)
        (output / path.name).write_bytes(data)
    with ZipFile(guest) as z:
        (output / "deepseek.zip").write_bytes(convert(z, {}, {}, audit, "deepseek", True))
    with ZipFile(lab) as src:
        for name, data in lab_packs(src, audit):
            (output / name).write_bytes(data)
    (output / "routes.json").write_text(json.dumps(audit, indent=2), encoding="utf8")
    print(len(audit), "outfits", sum(bool(v) for v in audit.values()), "voiced")


def compose_directory(source, output):
    """Rebuild a fresh directory from reviewed, self-contained authoring packs."""
    output.mkdir(parents=True, exist_ok=False)
    audit, hashes = {}, []
    for path in sorted(source.glob("*.zip")):
        with ZipFile(path) as z:
            manifest = json.loads(z.read("pack.json"))
            files = {n: z.read(n) for n in z.namelist() if n != "pack.json" and not n.endswith("/")}
        finalize(manifest, files, path.stem, audit)
        data = write_pack(manifest, files)
        (output / path.name).write_bytes(data)
        hashes.append(f"{hashlib.sha256(data).hexdigest()}  {path.name}")
    (output / "routes.json").write_text(json.dumps(audit, indent=2), encoding="utf8")
    (output / "SHA256SUMS.txt").write_text("\n".join(hashes) + "\n", encoding="utf8")
    print(len(hashes), "packs", len(audit), "outfits", sum(bool(v) for v in audit.values()), "voiced")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("source", "lab", "guest", "output"):
        parser.add_argument(name, type=Path)
    publish(**vars(parser.parse_args()))
