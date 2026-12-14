"""Verify that repacking changed paths and grouping, not media or event bindings."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import zipfile

from companion_assets import check
from companion_models import OPTIONAL
from recommend_companions import digest


def snapshot(paths, series=None):
    groups, media, models, costumes = {}, set(), set(), set()
    motions = set()
    for path in paths:
        with zipfile.ZipFile(path) as z:
            check(len(z.namelist()) == len(set(z.namelist())) <= 256, path)
            check(sum(i.file_size for i in z.infolist()) <= 64 * 1024**2, path)
            payload = {k: z.read(k) for k in z.namelist()}
        pack = json.loads(payload.pop("pack.json"))
        hashes = {k: hashlib.sha256(raw).hexdigest() for k, raw in payload.items()}
        media.update(h for k, h in hashes.items() if not k.endswith(".model3.json"))
        motions.update(h for k, h in hashes.items() if k.endswith(".motion3.json"))
        for group in pack["groups"]:
            ext = group.get("extensions", {})
            if series and ("opensekai.companion" in ext or "opensekai.voiceLibrary" in ext):
                check(ext.pop("opensekai.companionSeries", None) == series, path)
            key = group["id"]
            check(key not in groups, key)
            groups[key] = group
            script = ext.get("opensekai.companionScript", {})
            if script.get("costumeId"):
                costumes.add((script["characterId"], script["costumeId"]))
            for slot in [*ext.get("opensekai.companion", {}).values(), *group.get("slots", {}).values()]:
                check(slot["file"] in hashes, key)
            for options in script.get("events", {}).values():
                for option in options:
                    if option.get("clip"):
                        check(hashes["voices/custom/" + option["clip"] + ".wav"] == option["clip"], key)
            for voice in ext.get("opensekai.voiceLibrary", []):
                check(hashes["voices/custom/" + voice["clip"] + ".wav"] == voice["clip"], key)
            spec = ext.get("opensekai.companionModel", {})
            if "file" not in spec:
                continue
            main = spec["file"]
            models.add(hashes[main])
            check(main in spec["files"], main)
            deps = {k: hashes[k] for k in spec["files"] if k != main}
            doc = json.loads(payload[main])
            refs = doc["FileReferences"]
            base = PurePosixPath(main).parent
            for name in ("Moc", *OPTIONAL):
                if refs.get(name):
                    refs[name] = deps[str(base / refs[name])]
            refs["Textures"] = [deps[str(base / name)] for name in refs["Textures"]]
            for field in ("Motions", "Expressions"):
                clips = refs.get(field, {})
                for items in (clips.values() if isinstance(clips, dict) else [clips]):
                    for item in items:
                        item["File"] = deps[str(base / item["File"])]
            spec["file"] = doc
            spec["files"] = sorted(set(deps.values()))
            for stages in [*spec["motions"].values(), *spec.get("idleStages", [])]:
                for phase, name in stages.items():
                    stages[phase] = deps[name]
    counts = dict(models=len(models), costumes=len(costumes), motionFiles=len(motions),
                  outfits=sum(g["category"] == "hud" for g in groups.values()),
                  idleVariants=sum(bool(g.get("extensions", {}).get("opensekai.companionModel", {})
                                        .get("idleStages")) for g in groups.values()))
    return groups, media, counts


def audit(source, target, tagged=()):
    summary = {}
    for root in (source, target):
        catalog = json.loads((root / "sha256.json").read_text(encoding="utf8"))
        actual = {p.relative_to(root).as_posix() for kind in ("Characters", "Voices")
                  for p in root.glob("*/" + kind + "/*.zip")}
        check(set(catalog) == actual, root)
        for key, sha in catalog.items():
            check(digest(root / key) == sha, key)
    roles = {p.parent.parent.name for p in source.glob("*/Characters/*.zip")}
    check(roles == {p.parent.parent.name for p in target.glob("*/Characters/*.zip")}, "角色列表发生变化")
    check({p.relative_to(source) for p in source.glob("*/Voices/*.zip")} ==
          {p.relative_to(target) for p in target.glob("*/Voices/*.zip")}, "语音库列表发生变化")
    for path in source.glob("*/Voices/*.zip"):
        if path.parent.parent.name not in roles:
            check(digest(path) == digest(target / path.relative_to(source)), path)
    for role in sorted(roles):
        old = sorted((source / role / "Characters").glob("*.zip"), key=lambda p: "-part" in p.stem)
        new = list((target / role / "Characters").glob("*.zip"))
        check(len(new) == 1 and new[0].name == old[0].name, role)
        with zipfile.ZipFile(old[0]) as z:
            primary = json.loads(z.read("pack.json"))["packId"]
        with zipfile.ZipFile(new[0]) as z:
            check(json.loads(z.read("pack.json"))["packId"] == primary, role)
        series = primary if role in tagged else None
        before = snapshot(old)
        after = snapshot(new, series)
        check(before[:2] == after[:2], "角色资源或绑定不一致 " + role)
        voices = sorted((target / role / "Voices").glob("*.zip"))
        for voice in voices:
            original = source / voice.relative_to(target)
            if not series:
                check(digest(original) == digest(voice), voice)
            else:
                check(snapshot([original]) == snapshot([voice], series), voice)
        with zipfile.ZipFile(target / "Collections" / (role + ".zip")) as z:
            for i, (entry, path) in enumerate(zip(z.infolist(), new + voices, strict=True)):
                check(entry.file_size == path.stat().st_size, role)
                with z.open(entry) as stream:
                    sha = hashlib.file_digest(stream, "sha256").hexdigest()
                check(entry.filename == f"atlas-v1/{i:02}-{sha}.zip" and sha == catalog[path.relative_to(target).as_posix()], role)
        summary[role] = dict(**after[2], voices=len(voices))
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("target", type=Path)
    parser.add_argument("--tag-series", action="append", default=[])
    args = parser.parse_args()
    print(json.dumps(audit(args.source, args.target, args.tag_series), indent=2))
