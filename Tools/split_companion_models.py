"""Split an existing local external-model pack into an Atlas collection without extracting paths."""
import argparse
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


def put(z, name, data, compressed=True):
    entry = ZipInfo(name)
    if compressed:
        entry.compress_type = ZIP_DEFLATED
    z.writestr(entry, data)


def split(source, output):
    with ZipFile(source) as src:
        if sum(i.file_size for i in src.infolist()) > 256 * 1024**2:
            raise ValueError("Oversized source")
        manifest = json.loads(src.read("pack.json"))
        lookup = {g["id"]: g for g in manifest["groups"]}
        if len(lookup) != len(manifest["groups"]) or len(src.namelist()) != len(set(src.namelist())):
            raise ValueError("Duplicate group or file")
        batches, groups, files, used = [], [], set(), set()
        for group in lookup.values():
            ext = group.get("extensions", {})
            model = ext.get("opensekai.companionModel")
            if not model:
                continue
            voice = lookup[model["voiceGroup"]]
            art = ext["opensekai.companion"]
            names = set(model["files"]) | {s["file"] for s in (*art.values(), *voice["slots"].values())}
            if model["file"] not in names or not model["motions"]["idle"].get("loop"):
                raise ValueError(group["id"])
            if groups and (sum(src.getinfo(n).file_size for n in names | files) > 60 * 1024**2
                           or len(names | files) > 250):
                batches.append((groups, files))
                groups, files = [], set()
            groups.append(group)
            if voice not in groups:
                groups.append(voice)
            used.update((group["id"], voice["id"]))
            files.update(names)
        batches.append((groups, files))
        if not used or used != set(lookup) or len(batches) > 8:
            raise ValueError("Unpaired groups or too many parts")
        archive = BytesIO()
        with ZipFile(archive, "w") as collection:
            for i, (groups, files) in enumerate(batches):
                part = dict(manifest, groups=groups, packId=manifest["packId"] + ".part" + str(i + 1))
                meta = manifest.get("extensions", {}).get("opensekai.metadata")
                if meta:
                    meta = dict(meta, displayName=meta["displayName"] + f" {i + 1}/{len(batches)}")
                    if meta.get("icon") not in files:
                        meta.pop("icon", None)
                    part["extensions"] = {**manifest["extensions"], "opensekai.metadata": meta}
                metadata = json.dumps(part, ensure_ascii=False).encode()
                if len(files) >= 256 or len(metadata) + sum(src.getinfo(n).file_size for n in files) > 64 * 1024**2:
                    raise ValueError("Single model too large")
                buf = BytesIO()
                with ZipFile(buf, "w") as z:
                    put(z, "pack.json", metadata)
                    for name in sorted(files):
                        put(z, name, src.read(name))
                data = buf.getvalue()
                put(collection, f"atlas-v1/{i:02}-{sha256(data).hexdigest()}.zip", data, False)
    data = archive.getvalue()
    if len(data) > 256 * 1024**2:
        raise ValueError("Oversized output")
    with output.open("xb") as target:
        target.write(data)
    print(len(batches), "parts", len(data), "bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    split(**vars(parser.parse_args()))
