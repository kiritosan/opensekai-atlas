"""Standard Cubism model inspection and export planning for Companion Studio."""
import io
import json
import math
from pathlib import Path
import re
import struct

MB = 1024 * 1024
BUDGET = 32 * MB
SIDES = (1024, 1536, 2048)
OPTIONAL = {"Physics": ".physics3.json", "Pose": ".pose3.json",
            "DisplayInfo": ".cdi3.json", "UserData": ".userdata3.json"}


def valid_path(name):
    return (isinstance(name, str) and 0 < len(name) <= 512 and not re.search(r'[\x00-\x1f\\:"*?<>|]', name)
            and all(p and not p.endswith((".", " ")) and not re.match(
                r"(?i)^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)", p) for p in name.split("/")))


def dependency(root, name, suffix):
    if not valid_path(name) or not name.lower().endswith(suffix):
        raise ValueError(f"无效的模型引用 {name}")
    file = (root / name).resolve()
    if root not in file.parents or not file.is_file():
        raise ValueError(f"依赖缺失或越界 {name}")
    limit = 24 if suffix == ".moc3" else 64 if suffix == ".png" else 8
    if not 0 < file.stat().st_size <= limit * MB:
        raise ValueError(f"{name} 为空或超过 {limit} MiB")
    return file


def read_json(path):
    if path.stat().st_size > 8 * MB:
        raise ValueError(f"{path.name} 超过 8 MiB")
    obj = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(obj, dict):
        raise ValueError(f"{path.name} 需要 JSON 对象")
    return obj


def png_size(data):
    if len(data) < 24 or data[:8] != b"\x89PNG\r\n\x1a\n" or data[12:16] != b"IHDR":
        raise ValueError("无法读取 PNG 尺寸")
    w, h = struct.unpack(">II", data[16:24])
    if not w or not h or w * h > 64 * 1024 * 1024 or max(w, h) > 16384:
        raise ValueError(f"PNG 尺寸无效或过大 {w} × {h}")
    return w, h


def classify(name):
    words = set(re.split("[^a-z0-9]+", name.casefold().split(".")[0]))
    for keys, pose in [("allperfect ap perfect", "allPerfect"), ("fullcombo fc", "fullCombo"),
                       ("failure fail lose", "failure"), ("break miss", "break"),
                       ("lowlife worry", "lowLife"), ("clear win", "clear"),
                       ("celebrate happy joy", "celebrate"), ("hello welcome greet", "hello"),
                       ("coach teach", "coach"), ("memory", "memory"), ("idle wait", "idle")]:
        if words.intersection(keys.split()):
            phase = "expression" if name.endswith(".exp3.json") else (
                "loop" if "loop" in words or (pose == "idle" and "entry" not in words) else "entry")
            return pose + "." + phase
    return None


def inspect_model(path, side=2048):
    if side not in SIDES:
        raise ValueError("请选择 1024、1536 或 2048")
    path = Path(path).resolve(strict=True)
    root = path.parent
    model = read_json(path)
    refs = model.get("FileReferences")
    if model.get("Version", 3) != 3 or not isinstance(refs, dict):
        raise ValueError("需要 Cubism 3 格式的模型清单")
    textures = refs.get("Textures")
    if not isinstance(textures, list) or not textures or len(textures) > 63:
        raise ValueError("贴图清单为空或超过文件数上限")
    moc = dependency(root, refs.get("Moc"), ".moc3")
    with moc.open("rb") as stream:
        header = stream.read(5)
    if header[:4] != b"MOC3":
        raise ValueError("MOC3 文件头无效")
    files = {refs["Moc"]: moc}
    for field, suffix in OPTIONAL.items():
        if refs.get(field):
            files[refs[field]] = dependency(root, refs[field], suffix)
            read_json(files[refs[field]])
    sizes = {}
    for name in textures:
        image = dependency(root, name, ".png")
        with image.open("rb") as stream:
            sizes[name] = png_size(stream.read(24))
        files[name] = image
    if len(files) > 63 or len({f.casefold() for f in files}) != len(files):
        raise ValueError("模型依赖数量超限或路径大小写冲突")
    ratios = {key: min(1, side / max(dims)) for key, dims in sizes.items()}
    pixels = sum(w * h * ratios[key] ** 2 for key, (w, h) in sizes.items())
    scale = min(1, math.sqrt(BUDGET / (4 * pixels)))
    planned = {k: tuple(max(1, int(x * ratios[k] * scale)) for x in dims) for k, dims in sizes.items()}
    cost = lambda items: sum(w * h * 4 for w, h in items.values())
    candidates, issues, mapping = {}, [], {}
    # Only search for loose motions where there is no ambiguity about the owner.
    unique = len(list(root.glob("*.model3.json"))) == 1
    for field, ext in (("Motions", ".motion3.json"), ("Expressions", ".exp3.json")):
        groups = refs.get(field, {})
        if isinstance(groups, list):
            groups = {"": groups}
        if not isinstance(groups, dict):
            raise ValueError(f"{field} 格式无效")
        for group, items in groups.items():
            if not isinstance(items, list):
                raise ValueError(f"{field} 分组格式无效")
            for item in items:
                try:
                    name = item.get("File") if isinstance(item, dict) else None
                    source = dependency(root, name, ext)
                    candidates[str(source)] = classify(name.split("/")[-1]) or classify(group + ext)
                except ValueError as exc:
                    issues.append(str(exc))
        if unique:
            for source in sorted(root.rglob("*" + ext)):
                if source.resolve().is_relative_to(root) and source.is_file():
                    candidates.setdefault(str(source.resolve()), classify(source.name))
    for file, key in candidates.items():
        if key:
            mapping.setdefault(key, file)
    return dict(model=str(path), moc_version=header[4] if len(header) == 5 else None,
                files=files, sizes=sizes, planned=planned, before=cost(sizes), after=cost(planned),
                candidates=candidates, mapping=mapping, issues=issues)


def scan(directory, side=2048):
    root = Path(directory).resolve(strict=True)
    for file in sorted(root.rglob("*.model3.json")):
        try:
            if not file.resolve().is_relative_to(root):
                raise ValueError("模型引用超出扫描目录")
            yield inspect_model(file, side)
        except (OSError, ValueError, TypeError, RecursionError, RuntimeError) as exc:
            yield dict(model=str(file), error=str(exc))


def describe(report):
    if "error" in report:
        return report["error"]
    rows = [f"MOC3 版本字节 {report['moc_version']} · SDK 兼容性需在游戏验证",
            f"模型纹理 {report['before']/MB:.2f} → {report['after']/MB:.2f} MiB / 32 MiB"]
    for name, (w, h) in report["sizes"].items():
        a, b = report["planned"][name]
        size = report["files"][name].stat().st_size / MB
        rows.append(f"{name}  {size:.2f} MiB  {w}×{h} → {a}×{b}")
    rows += [f"{k} ← {Path(v).name}" for k, v in report["mapping"].items()]
    rows += [f"待手动选择 · {Path(f).name}" for f, k in report["candidates"].items()
             if report["mapping"].get(k) != f]
    return "\n".join(rows + report["issues"])


def texture_copy(source, dimensions):
    data = source.read_bytes()
    if png_size(data) == dimensions and len(data) <= 8 * MB:
        return data
    try:
        from PIL import Image
    except ImportError as exc:
        raise ValueError("缩小贴图需要安装 Pillow，请运行 python -m pip install Pillow") from exc
    with Image.open(io.BytesIO(data)) as image:
        if image.format != "PNG":
            raise ValueError("模型贴图必须为 PNG")
        rgba = image.convert("RGBA")
        while True:
            buf = io.BytesIO()
            rgba.resize(dimensions, Image.Resampling.LANCZOS).save(buf, format="PNG", compress_level=6)
            if buf.tell() <= 8 * MB:
                return buf.getvalue()
            dimensions = tuple(max(1, int(x * .85)) for x in dimensions)
