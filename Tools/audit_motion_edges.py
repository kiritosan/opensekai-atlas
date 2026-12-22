"""Read-only audit of local Atlas companion ZIPs. Scores are review hints, not repairs."""
import argparse
import csv
import hashlib
import json
import math
from collections import Counter
from pathlib import Path, PurePosixPath
from zipfile import ZipFile, BadZipFile


def endpoints(motion):
    duration = motion["Meta"]["Duration"]
    if not math.isfinite(duration) or duration <= 0:
        raise ValueError("invalid duration")
    curves = {}
    for curve in motion["Curves"]:
        key = (curve["Target"], curve["Id"])
        if key[0] not in ("Parameter", "PartOpacity"):
            continue
        points = curve["Segments"]
        if len(points) < 2 or not all(map(math.isfinite, points)):
            raise ValueError("invalid curve")
        values = [points[1]]
        pos = 2
        while pos < len(points):
            size = {0: 3, 1: 7, 2: 3, 3: 3}[points[pos]]
            if pos + size > len(points):
                raise ValueError("truncated segment")
            values.extend(points[pos + 2:pos + size:2])
            pos += size
        curves[key] = values[0], values[-1], min(values), max(values)
    return curves


def compare(a, b):
    # A motion may omit curves inherited from the preceding pose. Do not assume zero.
    common = a.keys() & b.keys()
    gaps = []
    for key in common:
        left, right = a[key], b[key]
        gap = abs(left[1] - right[0])
        span = max(1, max(left[3], right[3]) - min(left[2], right[2]))
        gaps.append((gap / span, key[1]))
    gaps.sort(reverse=True)
    return len(common), sum(x >= .4 for x, _ in gaps), ", ".join(
        f"{name} {score:.2f}" for score, name in gaps[:4] if score >= .1)


def transitions(stages):
    for i, stage in enumerate(stages):
        loop = stage["loop"]
        yield i, "循环首尾", loop, loop
        if stage.get("entry"):
            yield i, "入场→循环", stage["entry"], loop
        if stage.get("exit"):
            yield i, "循环→退场", loop, stage["exit"]
        if i:
            prev = stages[i - 1]
            yield i, "跨阶段", prev.get("exit") or prev["loop"], stage.get("entry") or loop


def file_hash(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def audit(root, output):
    rows, edges, errors, voices = [], [], [], []
    counts = Counter()
    standalone, nested = set(), set()
    for path in sorted(root.rglob("*.zip")):
        pack = path.relative_to(root).as_posix()
        group_id = ""
        try:
            with ZipFile(path) as z:
                names = set(z.namelist())
                if len(names) != len(z.infolist()) or sum(x.file_size for x in z.infolist()) > (512 if path.parent.name == "Collections" else 128) * 1024**2:
                    raise ValueError("duplicate paths or oversized pack")
                if "pack.json" not in names:
                    if path.parent.name == "Collections":
                        counts["合集"] += 1
                        for name in names:
                            digest = hashlib.sha256(z.read(name)).hexdigest()
                            nested.add(digest)
                            if not name.endswith("-" + digest + ".zip"):
                                errors.append([pack, "", "合集路径与哈希不符", name])
                    continue
                standalone.add(file_hash(path))
                manifest = json.loads(z.read("pack.json"))
                groups = manifest["groups"]
                banks = manifest.get("extensions", {}).get("opensekai.speech", {})
                for bank_id, speech in banks.items():
                    voices.append([pack, bank_id, len(speech["clips"])])
                    for clip in speech["clips"]:
                        if f'voices/custom/{clip["clip"]}.wav' not in names:
                            errors.append([pack, bank_id, "缺少录音", clip["clip"]])
                counts["包"] += 1
                for name in sorted(names):
                    digest = PurePosixPath(name).name.split(".")[0]
                    if len(digest) == 64 and hashlib.sha256(z.read(name)).hexdigest() != digest:
                        errors.append([pack, "", "哈希不符", name])
                cache = {}
                for group in groups:
                    group_id = group["id"]
                    ext = group.get("extensions", {})
                    script = ext.get("opensekai.companionScript", {})
                    bank = ext.get("opensekai.voiceLibrary", [])
                    if bank:
                        voices.append([pack, group_id, len(bank)])
                    for item in bank + [x for items in script.get("events", {}).values() for x in items]:
                        if item.get("clip") and "voices/custom/" + item["clip"] + ".wav" not in names:
                            errors.append([pack, group_id, "缺少录音", item["clip"]])
                    art = ext.get("opensekai.companion", {})
                    for slot in art.values():
                        if slot.get("file") not in names:
                            errors.append([pack, group_id, "缺少立绘", slot.get("file")])
                    model = ext.get("opensekai.companionModel")
                    if not model and not art:
                        continue
                    if not model:
                        rows.append([pack, group_id, "无外置模型", 0, "", ""])
                        continue
                    crew = model.get("crew")
                    if crew:
                        for phase in crew["stages"]:
                            if "voiceBank" in phase and phase["voiceBank"] not in banks:
                                errors.append([pack, group_id, "缺少语音库", phase["voiceBank"]])
                        stages = [{field: crew["assets"][key] for field, key in stage["idle"].items()}
                                  for stage in crew["stages"]]
                    else:
                        stages = [model["motions"].get("idle", {}), *model.get("idleStages", [])]
                    files = set(model["files"])
                    refs = json.loads(z.read(model["file"]))["FileReferences"]
                    moc = str(PurePosixPath(model["file"]).parent / refs["Moc"])
                    required = {model["file"], moc}
                    for texture in refs["Textures"]:
                        required.add(str(PurePosixPath(model["file"]).parent / texture))
                    if crew:
                        required.update(crew["assets"].values())
                    for action in [*model.get("motions", {}).values(), *stages]:
                        required.update(action[k] for k in ("entry", "loop", "exit") if action.get(k))
                    for name in sorted((files - names) | (required - files)):
                        errors.append([pack, group_id, "缺失或未声明", name])
                    loops = [s.get("loop") for s in stages]
                    rows.append([pack, group_id, "外置模型", sum(bool(loop) for loop in loops), moc, loops[0]])
                    if len(set(loops)) < len(loops):
                        errors.append([pack, group_id, "重复循环待复核", ""])
                    if not all(loops):
                        errors.append([pack, group_id, "缺少循环", ""])
                        continue
                    for i, kind, left, right in transitions(stages):
                        try:
                            for key in (left, right):
                                if key not in cache:
                                    cache[key] = endpoints(json.loads(z.read(key)))
                            n, jumps, detail = compare(cache[left], cache[right])
                            edges.append([pack, group_id, i + 1, kind, n, jumps, detail, left, right])
                        except (KeyError, ValueError, TypeError) as exc:
                            errors.append([pack, group_id, "动作读取失败", str(exc)])
        except (OSError, BadZipFile, KeyError, TypeError, ValueError) as exc:
            errors.append([pack, group_id, "包读取中止", str(exc)])
    for digest in sorted(nested - standalone):
        errors.append(["Collections", "", "未找到对应独立包", digest])
    if not rows:
        raise ValueError("no companion groups found")
    output.mkdir(parents=True, exist_ok=True)
    edges.sort(key=lambda e: -e[5])
    for file, header, data in [
            ("outfits", "资源包 资源组 模型 阶段数 模型文件 基础循环", rows),
            ("edges", "资源包 资源组 阶段 衔接 共同参数 大幅变化数 主要参数与归一化差值 前动作 后动作", edges),
            ("issues", "资源包 资源组 检查项 详情", errors),
            ("voices", "资源包 资源组 录音数", voices)]:
        with (output / (file + ".csv")).open("w", encoding="utf-8-sig", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(header.split())
            for row in data:
                writer.writerow(["'" + v if isinstance(v, str) and v.startswith(("=", "+", "-", "@")) else v for v in row])
    counts.update({"形象": len(rows), "语音库": len(voices), "衔接": len(edges), "检查项": len(errors)})
    print(dict(counts))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    audit(args.root, args.output)
