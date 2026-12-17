"""Merge exported companion packs, keeping the first ID and all distinct outfit groups."""
import argparse
import json
import zipfile
from pathlib import Path

from companion_assets import check, share_model
from companion_models import valid_path
from companion_studio import MB, write_pack


def merge(inputs, out, version):
    check(inputs and not out.exists(), "请提供输入包和未占用的输出路径")
    check(isinstance(version, str) and version.strip() and len(version) <= 128, "版本号无效")
    groups, files, seen, banks = [], {}, set(), {}
    before = count = 0
    for index, path in enumerate(inputs):
        with zipfile.ZipFile(path) as z:
            names = z.namelist()
            check(len(names) <= 256 and len(names) == len(set(names)) and all(map(valid_path, names)), path)
            size = sum(i.file_size for i in z.infolist())
            check(size <= 64 * MB, path)
            before += size
            count += len(names)
            data = {name: z.read(name) for name in names}
        m = json.loads(data.pop("pack.json"))
        check(m["schemaVersion"] == 1 and set(m.get("extensions", {})) <= {"opensekai.speech"}, "仅支持工坊导出的角色包")
        if index == 0:
            pack_id = m["packId"]
        source = m.get("extensions", {}).get("opensekai.speech", {})
        used = set()
        for group in m["groups"]:
            check(group["id"] not in seen and group["category"] == "hud", group["id"])
            seen.add(group["id"])
            ext = group.get("extensions", {})
            spec = ext.get("opensekai.companionModel", {})
            check("voiceGroup" not in spec and "file" in spec, group["id"])
            for key in spec.get("speech", []):
                check(key in source and banks.setdefault(key, source[key]) == source[key], key)
            if "file" in spec:
                used.update(share_model(spec, data, files))
            for slot in [*ext.get("opensekai.companion", {}).values(), *group.get("slots", {}).values()]:
                check(slot["file"] in data, "缺少资源 " + slot["file"])
            groups.append(group)
        for name in sorted(data.keys() - used):
            check(files.setdefault(name, data[name]) == data[name], "非模型资源路径冲突 " + name)
    write_pack(pack_id, version, groups, files, sum(map(len, files.values())), out, banks)
    return dict(packId=pack_id, before=before, after=sum(map(len, files.values())),
                filesBefore=count, filesAfter=len(files), outfits=sum(g["category"] == "hud" for g in groups))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inputs", type=Path, nargs="+")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--version", required=True)
    args = parser.parse_args()
    print(json.dumps(merge(args.inputs, args.out, args.version)))
