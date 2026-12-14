"""Atlas companion pack editor. Run without arguments for the desktop editor."""
import argparse
import copy
import hashlib
import shutil
import stat
import io
import json
import math
from pathlib import Path
import re
import tempfile
import wave
import zipfile

from companion_models import BUDGET, SIDES, describe, inspect_model, png_size, scan, texture_copy, valid_path

POSES = dict(zip("idle celebrate break lowLife clear fullCombo allPerfect failure hello coach memory".split(),
                 "待机 庆祝 断连 担心 通关 全连 完美 失败 问候 指导 纪念".split()))
VOICES = dict(zip("Combo ComboAlt Break Hello Coach Memory".split(), "鼓励一 鼓励二 安慰 问候 指导 纪念".split()))
MB = 1024 * 1024


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


EVENTS = "见面 点击 训练 纪念 上部 中部 下部 待机一 待机二 休息提醒 AP FC 积分新高 近全连 通关 失败 连续失败 凌晨 早晨 中午 下午 晚上 深夜".split()
DEFAULTS = [(8, 0), (1, 1), (9, 5), (10, 6), (8, 4), (1, 1), (9, 5), (8, 4), (1, 1),
            (9, 5), (6, 6), (5, 2), (1, 1), (9, 5), (4, 1), (7, 3), (9, 5)] + [(8, 0)] * 14


def check_script(script):
    require(isinstance(script, dict) and set(script) <= {"events", "regions", "names"}, "互动配置无效")
    events, regions = script.get("events", {}), script.get("regions", [])
    names = script.get("names", [])
    require(isinstance(names, list) and len(names) <= 8 and all(
        isinstance(n, str) and n.strip() and len(n.encode("utf-16-le")) <= 16
        and not any(c in "<>" or not c.isprintable() for c in n) for n in names)
        and len(set(names)) == len(names), "自定义事件最多 8 个，名称须唯一且不超过 8 字")
    require(isinstance(events, dict), "事件列表无效")
    for key, options in events.items():
        require(key in {str(i) for i in range(len(EVENTS) + len(names))} and isinstance(options, list)
                and 1 <= len(options) <= 8, "事件编号无效或组合超过 8 组")
        for item in options:
            require(isinstance(item, dict) and {"pose", "voice", "line"} <= set(item)
                    and set(item) <= {"pose", "voice", "line", "clip", "weight", "priority", "cooldown",
                                      "minScore", "minAttempts", "priorFailures", "firstClear"}
                    and type(item.get("firstClear", False)) is bool
                    and all(type(item.get(k, low)) is int and low <= item.get(k, low) <= high for k, low, high in
                            (("weight", 1, 100), ("priority", 0, 100), ("cooldown", 0, 86400),
                             ("minScore", 0, 1000000), ("minAttempts", 0, 10000), ("priorFailures", 0, 10000)))
                    and ("clip" not in item or (isinstance(item["clip"], str) and item["clip"]))
                    and type(item["pose"]) is int and 0 <= item["pose"] < len(POSES)
                    and type(item["voice"]) is int and 0 <= item["voice"] <= len(VOICES)
                    and isinstance(item["line"], str) and len(item["line"].encode("utf-16-le")) <= 60,
                    "动作或语音无效，台词最多 30 字（表情符号可能占两字）")
    require(isinstance(regions, list) and len(regions) <= 16, "最多 16 个热区")
    for region in regions:
        require(isinstance(region, dict) and set(region) == {"event", "points"}
                and type(region["event"]) is int and (4 <= region["event"] <= 6 or len(EVENTS) <= region["event"] < len(EVENTS) + len(names)),
                "热区需绑定触摸分区或自定义事件")
        points = region["points"]
        require(isinstance(points, list) and 3 <= len(points) <= 16 and all(
            isinstance(p, list) and len(p) == 2 and all(type(v) in (int, float) and 0 <= v <= 1 for v in p)
            for p in points), "热区需要图片内 3 到 16 个顶点")
        area = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(points, points[1:] + points[:1]))
        require(abs(area) > .000001, "热区面积过小，请重新绘制")
    return script


def motion_variants(rows):
    for row in rows:
        yield row, ""
        schemes = row.get("motionSets", {})
        require(isinstance(schemes, dict) and len(schemes) <= 12, "每套服装最多 12 个附加动作方案")
        for name, changes in schemes.items():
            require(re.fullmatch("[a-z][a-z0-9-]{0,29}", name) and isinstance(changes, dict) and changes,
                    "动作方案 ID 无效或未指定动作")
            require(all(k in {p + "." + phase for p in POSES for phase in ("entry", "loop", "expression")}
                        and isinstance(v, str) for k, v in changes.items()), "方案只能覆盖动作与表情")
            yield dict(row, project={**row["project"], **changes}), name


def wardrobe(catalog, out):
    """Compile shared role defaults into regular HUD groups for the existing installer."""
    files, groups, seen = {}, [], set()
    total = 0
    with tempfile.TemporaryDirectory(dir=out.parent) as tmp:
        for item, scheme in motion_variants(catalog["costumes"]):
            role, suit = item["characterId"], item["costumeId"]
            require(all(re.fullmatch("[a-z][a-z0-9-]{0,39}", x) for x in (role, suit)), "角色、服装 ID 无效")
            key = role + "." + suit + ("." + scheme if scheme else "")
            require(key not in seen, "重复的服装 " + key)
            seen.add(key)
            shared = catalog.get("shared", {}).get(role, {})
            local = item["project"]
            project = {**shared, **local, "packId": catalog["packId"], "version": catalog["version"]}
            base, extra = shared.get("script", {}), local.get("script", {})
            project["script"] = {**base, **extra, "events": {**base.get("events", {}), **extra.get("events", {})}}
            require("costumes" not in project and all(Path(v).resolve() != out.resolve() for k, v in project.items()
                    if k not in ("script", "version", "packId", "textureSide", "idleStages")), "无效嵌套或输出覆盖素材")
            part = Path(tmp) / "part.zip"
            hud, *audio = build(project, part)["groups"]
            hud.update(id="role." + key, displayName=item.get("name", role + "." + suit) + (" · " + scheme if scheme else ""))
            require(0 < len(hud["displayName"]) <= 64, "显示名长度无效")
            ext = hud["extensions"]
            set_series(hud, item.get("seriesId", catalog.get("seriesId")))
            ext.setdefault("opensekai.companionScript", {}).update(characterId=role, costumeId=suit)
            paths = {}
            with zipfile.ZipFile(part) as archive:
                # The model loader resolves textures relative to the descriptor.
                # Hash the complete dependency tree together to preserve those paths.
                base = hashlib.sha256()
                for dep in sorted(p for p in archive.namelist() if p.startswith("model/") and p != "model/role.model3.json"):
                    base.update(dep.encode() + b"\0" + hashlib.sha256(archive.read(dep)).digest())
                prefix = "models/" + base.hexdigest()[:20] + "/"
                for path in archive.namelist():
                    if path == "pack.json":
                        continue
                    data = archive.read(path)
                    if path == "model/role.model3.json":
                        name = prefix + hashlib.sha256(data).hexdigest()[:20] + ".model3.json"
                    elif path.startswith("model/"):
                        name = prefix + path[6:]
                    elif path.startswith("motion/"):
                        name = "motion/" + hashlib.sha256(data).hexdigest() + (".exp3.json" if path.endswith(".exp3.json") else ".motion3.json")
                    elif path.startswith(("voices/custom/", "decor/")):
                        name = path
                    else:
                        name = "shared/" + hashlib.sha256(data).hexdigest() + Path(path).suffix
                    paths[path] = name
                    require(name not in files or files[name] == data, "共享素材名称冲突")
                    if name not in files:
                        total += len(data)
                        require(total <= 64 * MB and len(files) < 255, "衣柜超过单包限制")
                        files[name] = data
            for sprite in ext["opensekai.companion"].values():
                sprite["file"] = paths[sprite["file"]]
            model = ext.get("opensekai.companionModel", {})
            if "file" in model:
                model["file"] = paths[model["file"]]
                model["files"] = list(dict.fromkeys(paths[x] for x in model["files"]))
                for phases in [*model["motions"].values(), *model.get("idleStages", [])]:
                    phases.update({k: paths[v] for k, v in phases.items()})
            if audio:
                audio[0]["id"] = model["voiceGroup"] = "voice." + key
                for slot in audio[0]["slots"].values():
                    slot["file"] = paths[slot["file"]]
            groups.extend([hud, *audio])
    require(groups, "衣柜为空")
    return write_pack(catalog["packId"].strip(), catalog["version"].strip(), groups, files, total, out)


def voice_library(project, out):
    pack_id = project["packId"]
    version = project["version"]
    require(re.fullmatch("[a-z][a-z0-9.-]{0,127}", pack_id) and valid_path(pack_id)
            and isinstance(version, str) and 0 < len(version) <= 128, "无效的语音包标识")
    files, entries, total = {}, [], 0
    for item in project["voiceLibrary"]:
        source = Path(item["file"])
        require(source.suffix.lower() == ".wav" and source.stat().st_size <= 8 * MB, "需要 8 MiB 以内 WAV")
        data = source.read_bytes()
        with wave.open(io.BytesIO(data), "rb") as sound:
            require(sound.getframerate() in (44100, 48000) and sound.getsampwidth() == 2
                    and sound.getnchannels() in (1, 2) and sound.getnframes() > 0, "需要 44.1/48 kHz PCM16 WAV")
        key = hashlib.sha256(data).hexdigest()
        path = f"voices/custom/{key}.wav"
        if path not in files:
            total += len(data)
            require(total < 64 * MB, "语音包超过 64 MiB，请拆分")
            files[path] = data
        name = item.get("name", source.stem)
        caption = item.get("caption", "")
        events = item.get("events", [])
        require(isinstance(events, list) and len(events) <= 31 and all(type(i) is int and 0 <= i < 31 for i in events)
                and name.strip() and len(name.encode("utf-16-le")) <= 128 and len(caption.encode("utf-16-le")) <= 160
                and len(entries) < 255, "语音名称、字幕、事件或条目数无效")
        entries.append(dict(clip=key, name=name, caption=caption, events=events))
    require(entries, "语音库为空")
    group = dict(id="voice-library", category="audio",
                 slots={"audio.companionHello": {"file": next(iter(files))}},
                 extensions={"opensekai.voiceLibrary": entries})
    set_series(group, project.get("seriesId"))
    return write_pack(pack_id, version, [group], files, total, Path(out))


def build(project, out):
    if "voiceLibrary" in project:
        return voice_library(project, out)
    if "costumes" in project:
        return wardrobe(project, Path(out))
    out = Path(out)
    pack_id = project["packId"].strip()
    require(re.fullmatch("[a-z][a-z0-9.-]{0,127}", pack_id) and valid_path(pack_id), "无效的资源包 ID")
    version = project["version"].strip()
    require(0 < len(version) <= 128, "版本号不能为空或超过 128 字")
    files = {}
    paths = set()
    total = 0

    def add(name, path, suffix, dimensions=None):
        nonlocal total
        source = Path(path).resolve(strict=True)
        require(source != out.resolve() and source.is_file() and source.name.lower().endswith(suffix),
                f"源文件无效：{source}")
        require(valid_path(name) and name.casefold() not in paths, f"资源路径冲突或无效：{name}")
        data = texture_copy(source, dimensions) if dimensions else None
        size = len(data) if data else source.stat().st_size
        total += size
        require(0 < size <= (24 if suffix == ".moc3" else 8) * MB and total <= 64 * MB,
                f"文件为空或超过资源包大小限制：{source.name}")
        data = data or source.read_bytes()
        if suffix == ".png":
            require(data.startswith(b"\x89PNG\r\n\x1a\n") and data[12:16] == b"IHDR", "需要 PNG 图片")
            require(max(png_size(data)) <= 2048, f"图片最长边超过 2048：{source.name}")
        elif suffix == ".wav":
            with wave.open(io.BytesIO(data), "rb") as audio:
                require(audio.getsampwidth() == 2 and audio.getnchannels() in (1, 2)
                        and audio.getframerate() in (44100, 48000) and audio.getnframes() > 0,
                        "语音需要 44.1 或 48 kHz、16 位、单或双声道 PCM WAV")
        elif suffix.endswith(".json"):
            json.loads(data.decode("utf-8-sig"))
        elif suffix == ".moc3":
            require(data.startswith(b"MOC3"), "无效的 moc3 文件")
        files[name] = data
        paths.add(name.casefold())
        return name

    sprites, voices, model = {}, {}, {}
    require(project.get("idle.png"), "请选择待机 PNG")
    for key in POSES:
        if path := project.get(key + ".png"):
            sprites["hud.companion." + key] = {"file": add(f"poses/{key}.png", path, ".png")}
    require(sum(math.prod(png_size(data)) * 4 for data in set(files.values())) <= BUDGET,
            "姿态图解码合计超过 32 MiB")
    for key in VOICES:
        if path := project.get(key + ".wav"):
            voices["audio.companion" + key] = {"file": add(f"voices/{key}.wav", path, ".wav")}
    ext = {"opensekai.companion": sprites}
    if project.get("script") is not None:
        script = json.loads(json.dumps(check_script(project["script"])))
        for options in script.get("events", {}).values():
            for option in options:
                if "clip" not in option:
                    continue
                source = Path(option["clip"])
                require(source.is_file() and source.stat().st_size <= 8 * MB and source.suffix.lower() == ".wav"
                        and source.resolve() != out.resolve(), "独立语音必须为不超过 8 MiB 的 WAV")
                digest = hashlib.sha256(source.read_bytes()).hexdigest()
                name = f"voices/custom/{digest}.wav"
                if name not in files:
                    add(name, source, ".wav")
                    require(hashlib.sha256(files[name]).hexdigest() == digest, "打包期间语音发生变化")
                option["clip"] = digest
        if script.get("events") or script.get("regions") or script.get("names"):
            ext["opensekai.companionScript"] = script
    if project.get("backdrop"):
        require(re.fullmatch("#[0-9a-fA-F]{6}", project["backdrop"]), "背景颜色需为 #RRGGBB")
        ext.setdefault("opensekai.companionScript", {})["backdrop"] = project["backdrop"]
    if project.get("ornament"):
        src = Path(project["ornament"])
        require(src.stat().st_size <= 8 * MB, "装饰过大")
        digest = hashlib.sha256(src.read_bytes()).hexdigest()
        name = add("decor/" + digest + ".png", src, ".png")
        require(max(png_size(files[name])) <= 512 and hashlib.sha256(files[name]).hexdigest() == digest,
                "装饰应为最长边不超过 512 的 PNG")
        ext.setdefault("opensekai.companionScript", {})["ornament"] = digest
    groups = [{"id": "buddy", "category": "hud", "extensions": ext}]
    if voices:
        groups.append({"id": "voices", "category": "audio", "slots": voices})
        model["voiceGroup"] = "voices"
    motion_keys = [(p, phase) for p in POSES for phase in ("entry", "loop", "expression") if project.get(p + "." + phase)]
    if path := project.get("model"):
        report = inspect_model(path, int(project.get("textureSide", 2048)))
        main = add("model/role.model3.json", path, ".model3.json")
        for name, src in report["files"].items():
            suffix = ".png" if name in report["sizes"] else ".moc3" if name.lower().endswith(".moc3") else ".json"
            add("model/" + name, src, suffix, report["planned"].get(name))
        motions = {}
        for pose, phase in motion_keys:
            suffix = ".exp3.json" if phase == "expression" else ".motion3.json"
            clip = add(f"motion/{pose}-{phase}{suffix}", project[pose + "." + phase], suffix)
            if phase == "expression":
                params = json.loads(files[clip].decode("utf-8-sig")).get("Parameters")
                require(isinstance(params, list) and len(params) <= 1024, "需要有效的表情参数列表")
                seen = set()
                for item in params:
                    value = item.get("Value")
                    name = item.get("Id")
                    require(isinstance(name, str) and name.strip() and name not in seen
                            and item.get("Blend", "Add") in ("Add", "Multiply", "Overwrite")
                            and type(value) in (float, int) and math.isfinite(value), "表情参数无效")
                    seen.add(name)
            motions.setdefault(pose, {})[phase] = clip
        stages = project.get("idleStages", [])
        require(isinstance(stages, list) and len(stages) <= 8, "待机阶段最多 8 组")
        for i, stage in enumerate(stages):
            require(isinstance(stage, dict) and "loop" in stage and set(stage) <= {"loop", "entry"}, "待机阶段必须包含循环")
            model.setdefault("idleStages", []).append({
                key: add(f"motion/stage-{i}-{key}.motion3.json", value, ".motion3.json") for key, value in stage.items()})
        deps = [name for name in files if name.startswith(("model/", "motion/"))]
        require(len(deps) <= 64, "模型及动作合计最多 64 个文件")
        model.update(file=main, files=deps, motions=motions)
    else:
        require(not motion_keys and not project.get("idleStages"), "绑定动作前请先选择 model3.json")
    if model:
        ext["opensekai.companionModel"] = model
    for group in groups:
        if group["category"] == "hud":
            set_series(group, project.get("seriesId"))
    return write_pack(pack_id, version, groups, files, total, out)


def set_series(group, series):
    if series is None:
        return
    require(isinstance(series, str) and re.fullmatch("[a-z][a-z0-9.-]{0,127}", series), "角色系列 ID 无效")
    group.setdefault("extensions", {})["opensekai.companionSeries"] = series


def write_pack(pack_id, version, groups, files, total, out):
    manifest = dict(schemaVersion=1, packId=pack_id, version=version, groups=groups)
    files["pack.json"] = json.dumps(manifest, ensure_ascii=False).encode("utf-8")
    require(len(files["pack.json"]) <= 256 * 1024 and len(files) <= 256, "清单或文件数量超过资源包限制")
    require(total + len(files["pack.json"]) <= 64 * MB, "资源包超过 64 MiB")
    require(out.suffix.lower() == ".zip", "输出文件应为 ZIP")
    with tempfile.TemporaryDirectory(dir=out.parent) as tmp:
        temp = Path(tmp) / "export.zip"
        with zipfile.ZipFile(temp, "w", zipfile.ZIP_DEFLATED) as archive:
            for name, data in files.items():
                archive.writestr(name, data)
        temp.replace(out)
    return manifest


def import_pack(path, destination):
    """Create a new editable project without trusting ZIP paths or source references."""
    path = Path(path)
    require(path.stat().st_size <= 65 * MB, "压缩包超过 65 MiB")
    folder = Path(tempfile.mkdtemp(prefix="AtlasBuddy-", dir=destination)).resolve()
    try:
        with zipfile.ZipFile(path) as archive:
            entries = archive.infolist()
            require(0 < len(entries) <= 256 and sum(e.file_size for e in entries) <= 64 * MB, "文件数量或总大小超限")
            files = {}
            seen = set()
            for e in entries:
                name = e.filename.rstrip("/")
                require(e.orig_filename == e.filename and valid_path(name) and name.casefold() not in seen
                        and not stat.S_ISLNK(e.external_attr >> 16), "压缩包存在无效路径、链接或重名文件")
                seen.add(name.casefold())
                if e.is_dir():
                    continue
                limit = 256 * 1024 if name == "pack.json" else (24 if name.endswith(".moc3") else 8) * MB
                require(0 < e.file_size <= limit and name.lower().endswith((".png", ".wav", ".json", ".moc3")),
                        "文件类型不支持或文件超限")
                target = (folder / "media" / name).resolve()
                require(folder in target.parents, "素材路径越界")
                target.parent.mkdir(parents=True, exist_ok=True)
                with archive.open(e) as src, target.open("xb") as dst:
                    shutil.copyfileobj(src, dst)
                files[name] = str(target)

        def media(name):
            require(isinstance(name, str) and name in files, "资源包缺少引用的文件")
            return files[name]

        manifest = json.loads(Path(media("pack.json")).read_text(encoding="utf-8-sig"))
        require(manifest["schemaVersion"] == 1, "不支持此清单版本")
        groups = manifest["groups"]
        partners = [g for g in groups if g.get("category") == "hud"
                    and "opensekai.companion" in g.get("extensions", {})]
        require(len(partners) == 1, "请选择只含一个伙伴组的资源包")
        ext = partners[0]["extensions"]
        project = dict(packId=manifest["packId"], version=manifest["version"])
        for key, item in ext["opensekai.companion"].items():
            pose = key.removeprefix("hud.companion.")
            require(pose in POSES and set(item) == {"file"}, "暂不支持图集裁剪或变换，请使用独立姿态图")
            project[pose + ".png"] = media(item["file"])
        model = ext.get("opensekai.companionModel", {})
        require("id" not in model, "内置模型没有可还原的模型源文件")
        if "file" in model:
            project["model"] = media(model["file"])
            if model.get("idleStages"):
                project["idleStages"] = [{k: media(v) for k, v in step.items()} for step in model["idleStages"]]
            for pose, phases in model.get("motions", {}).items():
                for phase, name in phases.items():
                    require(pose in POSES and phase in ("entry", "loop", "expression"), "动作映射不支持")
                    project[pose + "." + phase] = media(name)
        audio = [g for g in groups if g["category"] == "audio"]
        for group in audio:
            if group["id"] != model.get("voiceGroup") and ("voiceGroup" in model or len(audio) > 1):
                continue
            for key in VOICES:
                slot = group.get("slots", {}).get("audio.companion" + key)
                if slot:
                    project[key + ".wav"] = media(slot["file"])
        if "opensekai.companionScript" in ext:
            script = ext["opensekai.companionScript"]
            if "ornament" in script:
                digest = script.pop("ornament")
                project["ornament"] = media(f"decor/{digest}.png")
                require(hashlib.sha256(Path(project["ornament"]).read_bytes()).hexdigest() == digest, "装饰校验失败")
            if "backdrop" in script:
                project["backdrop"] = script.pop("backdrop")
            project["script"] = check_script(script)
            for choices in script.get("events", {}).values():
                for choice in choices:
                    if "clip" in choice:
                        digest = choice["clip"]
                        require(re.fullmatch("[0-9a-f]{64}", digest), "语音编号无效")
                        clip = media(f"voices/custom/{digest}.wav")
                        require(hashlib.sha256(Path(clip).read_bytes()).hexdigest() == digest, "独立语音校验失败")
                        choice["clip"] = clip
        with tempfile.TemporaryDirectory(dir=folder) as tmp:
            build(project, Path(tmp) / "validate.zip")
        output = folder / "partner.buddy.json"
        output.write_text(json.dumps(project, ensure_ascii=False, indent=2), encoding="utf-8")
        return output
    except Exception:
        shutil.rmtree(folder)
        raise


def interactions(app, project):
    import tkinter as tk
    from tkinter import messagebox, ttk

    from tkinter import simpledialog, filedialog
    window = tk.Toplevel(app)
    window.title("伙伴工坊 · 互动与热区")
    window.transient(app)
    window.grab_set()
    script = copy.deepcopy(project.get("script", {}))
    events = script.setdefault("events", {})
    regions = script.setdefault("regions", [])
    names = script.setdefault("names", [])
    clip = tk.StringVar()
    frame = ttk.Frame(window, padding=16)
    frame.pack()
    canvas = tk.Canvas(frame, width=420, height=420, bg="#24283b", highlightthickness=0)
    canvas.grid(row=0, column=0, padx=(0, 16))
    tabs = ttk.Notebook(frame, width=414, height=466)
    tabs.grid(row=0, column=1, sticky="nsew")
    editor, drawing = (ttk.Frame(tabs, padding=12) for _ in range(2))
    tabs.add(editor, text="互动事件")
    tabs.add(drawing, text="触摸热区")
    status = tk.StringVar()
    ttk.Label(frame, textvariable=status, wraplength=410).grid(row=1, column=0, sticky="w")
    footer = ttk.Frame(frame)
    footer.grid(row=1, column=1, sticky="e", pady=(12, 0))
    pending = []
    bounds = None
    active = 0
    number = 0
    loading = False
    image_path = None
    pose_names = list(POSES.values())
    voice_names = ["静音", *VOICES.values()]

    def field(parent, title, choices):
        ttk.Label(parent, text=title).pack(anchor="w")
        box = ttk.Combobox(parent, state="readonly", values=choices, height=17)
        box.pack(fill="x", pady=(2, 8))
        box.current(0)
        return box

    event = field(editor, "事件", EVENTS + names)
    option = field(editor, "随机组合", ["游戏默认"])
    pose = field(editor, "动作", pose_names)
    voice = field(editor, "语音", voice_names)
    line = tk.StringVar()
    ttk.Label(editor, text="台词 · 留空使用游戏文案").pack(anchor="w")
    ttk.Entry(editor, textvariable=line).pack(fill="x", pady=4)
    buttons = ttk.Frame(editor)
    buttons.pack(fill="x", pady=8)
    clip_row = ttk.Frame(editor)
    clip_row.pack(fill="x")
    clip_label = ttk.Label(editor)
    clip_label.pack(anchor="w", pady=4)

    mode = field(drawing, "绘制方式", ["矩形 · 拖动", "多边形 · 逐点点击"])
    target = field(drawing, "响应事件", EVENTS[4:7] + names)
    name_row = ttk.Frame(drawing)
    name_row.pack(fill="x", pady=6)
    listing = tk.Listbox(drawing, height=7, exportselection=False)
    listing.pack(fill="x")
    tools = ttk.Frame(drawing)
    tools.pack(fill="x", pady=8)
    ttk.Label(drawing, text="在待机图上绘制。多边形最多 16 个顶点，点击完成闭合。"
              "可绘制 16 个热区，重叠时后画的优先。游戏中需开启分区互动。", wraplength=355).pack(anchor="w")

    def redraw():
        canvas.delete("region")
        if not bounds or tabs.index("current") != 1:
            return
        x, y, w, h = bounds
        for i, item in enumerate(regions):
            coords = [(x + u * w, y + v * h) for u, v in item["points"]]
            color = ("#64e2e8", "#ff9eb4", "#f7dc73")[(item["event"] - 4) % 3]
            canvas.create_polygon(coords, outline=color, fill="", width=4 if i in listing.curselection() else 2, tags="region")
            canvas.create_text(*coords[0], text=str(i + 1), anchor="nw", fill=color, tags="region")
        points = [(x + u * w, y + v * h) for u, v in pending]
        if len(points) > 1:
            canvas.create_line(points, fill="white", width=2, tags="region")
        for px, py in points:
            canvas.create_oval(px - 3, py - 3, px + 3, py + 3, fill="white", tags="region")

    def preview(*_):
        nonlocal bounds, image_path
        draw = tabs.index("current") == 1
        path = project.get("idle.png")
        if not draw:
            path = project.get(list(POSES)[pose.current()] + ".png") or path
        if path != image_path or not bounds:
            image_path = path
            canvas.delete("all")
            bounds = None
            try:
                if not path:
                    raise ValueError()
                image = tk.PhotoImage(file=path)
                factor = max(1, math.ceil(max(image.width(), image.height()) / 420))
                zoom = max(1, 420 // max(image.width(), image.height()))
                canvas.pic = image.zoom(zoom) if zoom > 1 else image.subsample(factor)
                width, height = canvas.pic.width(), canvas.pic.height()
                bounds = ((420 - width) // 2, (420 - height) // 2, width, height)
                canvas.create_image(*bounds[:2], image=canvas.pic, anchor="nw")
                x, y, w, h = bounds
                canvas.create_rectangle(x, y, x + w, y + h, outline="#888fa8")
            except (ValueError, tk.TclError):
                canvas.create_text(210, 210, text="请先选择有效的待机 PNG", fill="white")
        clip_label.configure(text="优先播放 " + Path(clip.get()).name[:32] if clip.get() else "使用上方语音选项")
        status.set("待机图 · 仅在图片边框内绘制" if draw else line.get() or "使用游戏默认台词")
        redraw()

    def load(index, selected):
        nonlocal active, number, loading
        loading = True
        active, number = index, selected
        choices = events.get(str(index), [])
        option.configure(values=[f"第 {i + 1} 组" for i in range(len(choices))] or ["游戏默认"])
        option.current(number)
        p, v = DEFAULTS[index]
        item = choices[number] if choices else dict(pose=p, voice=v, line="")
        pose.current(item["pose"])
        voice.current(item["voice"])
        clip.set(item.get("clip", ""))
        line.set(item["line"])
        loading = False
        preview()

    def update(*_):
        if loading:
            return
        choices = events.setdefault(str(active), [])
        if not choices:
            choices.append({})
            option.configure(values=["第 1 组"])
            option.current(0)
        choices[number].update(pose=pose.current(), voice=voice.current(), line=line.get())
        choices[number].pop("clip", None)
        if clip.get():
            choices[number]["clip"] = clip.get()
        preview()

    def add():
        choices = events.setdefault(str(active), [])
        if len(choices) == 8:
            status.set("每个事件最多 8 组")
            return
        choices.append(dict(choices[number]) if choices else dict(pose=pose.current(), voice=voice.current(), line=line.get()))
        load(active, len(choices) - 1)

    def remove():
        choices = events.get(str(active))
        if choices:
            choices.pop(number)
            if not choices:
                del events[str(active)]
            load(active, max(0, number - 1))

    def choose_clip(clear=False):
        path = "" if clear else filedialog.askopenfilename(parent=window, filetypes=[("语音", "*.wav")])
        if path or clear:
            clip.set(path)
            update()

    def custom(action):
        selected = target.current() - 3
        if action != "new" and selected < 0:
            status.set("请先在响应事件中选择自定义事件")
            return
        if action == "remove":
            if selected != len(names) - 1 or any(r["event"] == len(EVENTS) + selected for r in regions):
                status.set("为保留事件编号，只能删除最后一个未绑定热区的自定义事件")
                return
            if not messagebox.askyesno("删除事件", "删除事件及其所有互动组合？", parent=window):
                return
            names.pop()
            events.pop(str(len(EVENTS) + selected), None)
            current = 0
        else:
            if action == "new" and len(names) >= 8:
                status.set("最多创建 8 个自定义事件")
                return
            text = simpledialog.askstring("自定义事件", "事件名称（最多 8 字）", parent=window,
                                          initialvalue="" if action == "new" else names[selected])
            if text is None:
                return
            text = text.strip()
            if (not text or text in EVENTS or text in names or len(text.encode("utf-16-le")) > 16
                    or any(c in "<>" or not c.isprintable() for c in text)):
                status.set("请输入新的有效名称，最多 8 字")
                return
            if action == "new":
                selected = len(names)
                names.append(text)
            else:
                names[selected] = text
            current = selected + len(EVENTS)
        target.configure(values=EVENTS[4:7] + names)
        target.current(selected + 3 if current else 0)
        event.configure(values=EVENTS + names)
        event.current(current)
        load(current, 0)
        refresh_regions()

    def listen():
        try:
            import winsound
            if not clip.get() and not voice.current():
                winsound.PlaySound(None, 0)
                status.set("此组为静音")
                return
            path = clip.get() or project.get(list(VOICES)[voice.current() - 1] + ".wav")
            require(path, "请先在主窗口绑定此语音")
            winsound.PlaySound(path, winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_NODEFAULT)
        except Exception as err:
            status.set(str(err))

    def refresh_regions():
        listing.delete(0, "end")
        for i, region in enumerate(regions):
            listing.insert("end", f'{i + 1}   {(EVENTS + names)[region["event"]]}   ·   {len(region["points"])} 个顶点')
        redraw()

    def finish():
        if not pending:
            return
        index = target.current()
        region = dict(event=index + 4 if index < 3 else len(EVENTS) + index - 3, points=pending.copy())
        try:
            check_script({"regions": regions + [region], "names": names})
        except ValueError as err:
            status.set(str(err))
            return
        regions.append(region)
        pending.clear()
        status.set("热区已添加")
        refresh_regions()

    def pointer(e, phase):
        if not bounds or tabs.index("current") != 1:
            return
        x, y, w, h = bounds
        u, v = (e.x - x) / w, (e.y - y) / h
        if phase == "start" and not (0 <= u <= 1 and 0 <= v <= 1):
            return
        point = [max(0, min(1, u)), max(0, min(1, v))]
        if mode.current():
            if phase == "start":
                if len(pending) < 16:
                    pending.append(point)
                else:
                    status.set("已达 16 个顶点，请先完成多边形")
        elif phase == "start":
            pending[:] = [point]
        elif pending:
            a, b = pending[0]
            pending[1:] = [[point[0], b], point, [a, point[1]]]
            if phase == "end":
                finish()
                pending.clear()
        redraw()

    def undo():
        if pending:
            pending.pop()
        redraw()

    def delete():
        if listing.curselection():
            regions.pop(listing.curselection()[0])
            refresh_regions()

    def apply():
        try:
            require(not pending, "请先完成或撤销正在绘制的热区")
            project["script"] = check_script(script)
            window.destroy()
        except ValueError as err:
            messagebox.showerror("无法应用", str(err), parent=window)

    for parent, actions in [(buttons, [("新增组合", add), ("删除当前", remove), ("试听", listen)]),
                            (clip_row, [("绑定独立 WAV", choose_clip), ("清除独立 WAV", lambda: choose_clip(True))]),
                            (name_row, [("新增事件", lambda: custom("new")), ("重命名", lambda: custom("rename")),
                                        ("删除事件", lambda: custom("remove"))]),
                            (tools, [("完成多边形", finish), ("撤销点", undo), ("删除选区", delete)]),
                            (footer, [("取消", window.destroy), ("应用到工程", apply)])]:
        for title, command in actions:
            ttk.Button(parent, text=title, command=command).pack(side="left", padx=4)
    event.bind("<<ComboboxSelected>>", lambda _: load(event.current(), 0))
    option.bind("<<ComboboxSelected>>", lambda _: load(active, option.current()))
    pose.bind("<<ComboboxSelected>>", update)
    voice.bind("<<ComboboxSelected>>", update)
    line.trace_add("write", update)
    mode.bind("<<ComboboxSelected>>", lambda _: (pending.clear(), redraw()))
    listing.bind("<<ListboxSelect>>", lambda _: redraw())
    tabs.bind("<<NotebookTabChanged>>", preview)
    for sequence, state in [("<Button-1>", "start"), ("<B1-Motion>", "move"), ("<ButtonRelease-1>", "end")]:
        canvas.bind(sequence, lambda e, phase=state: pointer(e, phase))
    refresh_regions()
    load(0, 0)
    return window


def model_browser(app, project, directory, refresh):
    import tkinter as tk
    from tkinter import ttk, messagebox
    from concurrent.futures import ThreadPoolExecutor

    window = tk.Toplevel(app)
    window.title("模型检查与动作匹配")
    window.transient(app)
    window.grab_set()
    body = ttk.Frame(window, padding=14)
    body.pack(fill="both", expand=True)
    bar = ttk.Frame(body)
    bar.pack(fill="x", pady=6)
    ttk.Label(bar, text="导出贴图最长边").pack(side="left")
    side = ttk.Combobox(bar, values=SIDES, width=8, state="readonly")
    side.set(project.get("textureSide", "2048"))
    side.pack(side="left", padx=6)
    status = tk.StringVar(value="正在扫描…")
    ttk.Label(bar, textvariable=status).pack(side="left")
    listing = tk.Listbox(body, width=90, height=8, exportselection=False)
    listing.pack(fill="both", expand=True)
    details = tk.Text(body, height=14, width=90, wrap="word", state="disabled")
    details.pack(fill="both", expand=True, pady=6)
    rows = []

    def selected(*_):
        if not listing.curselection():
            return
        report = rows[listing.curselection()[0]]
        apply_button.configure(state="disabled" if "error" in report else "normal")
        details.configure(state="normal")
        details.delete("1.0", "end")
        details.insert("end", describe(report))
        details.configure(state="disabled")

    def apply():
        report = rows[listing.curselection()[0]]
        previous = project.get("model")
        if previous and Path(previous).resolve() != Path(report["model"]):
            if not messagebox.askyesno("更换模型", "清除上一模型的动作及表情映射？其他姿态图和语音保留。", parent=window):
                return
            for key in list(project):
                if key.endswith((".entry", ".loop", ".expression")):
                    del project[key]
        if not previous or Path(previous).resolve() != Path(report["model"]):
            project.pop("idleStages", None)
        if stages := idle_stages(report):
            project.setdefault("idleStages", stages)
        project.update(model=report["model"], textureSide=side.get())
        for key, source in report["mapping"].items():
            project.setdefault(key, source)
        refresh()
        window.destroy()

    def start(*_):
        side.configure(state="disabled")
        apply_button.configure(state="disabled")
        status.set("正在扫描…")
        listing.delete(0, "end")
        pool = ThreadPoolExecutor(max_workers=1)
        limit = int(side.get())
        job = pool.submit(lambda: list(scan(directory, limit)))
        pool.shutdown(wait=False)

        def poll():
            if not job.done():
                window.after(80, poll)
                return
            side.configure(state="readonly")
            try:
                rows[:] = job.result()
                for row in rows:
                    label = "错误" if "error" in row else "提示" if row["issues"] else "可选"
                    listing.insert("end", f'[{label}]  {Path(row["model"]).relative_to(Path(directory).resolve())}')
                status.set(f"共 {len(rows)} 个模型 · 仅导出副本会缩小，原图不变")
                if rows:
                    listing.selection_set(0)
                    selected()
            except Exception as err:
                status.set(str(err))
        poll()

    apply_button = ttk.Button(body, text="应用所选模型并补全空缺动作", command=apply)
    apply_button.pack(side="right")
    ttk.Label(body, text="待机 PNG 需另选。未匹配的动作请手动绑定。").pack(side="left")
    listing.bind("<<ListboxSelect>>", selected)
    side.bind("<<ComboboxSelected>>", start)
    start()
    return window


def idle_stages(report):
    model = Path(report["model"])
    groups = json.loads(model.read_text(encoding="utf-8-sig"))["FileReferences"].get("Motions", {})
    paths = {key.lower(): str((model.parent / values[0]["File"]).resolve()) for key, values in groups.items()
             if values and isinstance(values[0], dict) and isinstance(values[0].get("File"), str)}
    available = report["candidates"]
    stages = []
    for key, path in sorted(paths.items()):
        if not re.fullmatch("idle[2-9][a-z]?", key) or path not in available:
            continue
        entry = paths.get("change" + key[4:]) or paths.get("in" + key[4:])
        stages.append({"loop": path, **({"entry": entry} if entry in available else {})})
    return stages[:8]


def model_projects(directory, defaults, template=None):
    for report in scan(directory, int(defaults.get("textureSide", 2048))):
        if "error" in report:
            yield report, None
            continue
        project = {k: v for k, v in defaults.items()
                   if not k.endswith((".entry", ".loop", ".expression")) and k != "model"}
        project.pop("idleStages", None)
        if stages := idle_stages(report):
            project["idleStages"] = stages
        project.update(report["mapping"], model=report["model"])
        for key, name in (template or {}).items():
            require(key in {p + "." + phase for p in POSES for phase in ("entry", "loop", "expression")},
                    "模板中的动作槽无效")
            matches = [f for f in report["candidates"] if Path(f).name == name]
            if len(matches) == 1:
                project[key] = matches[0]
            else:
                report["issues"].append(f"{key} · 未找到唯一的 {name}")
        yield report, project


def wardrobe_editor(app, defaults):
    import tkinter as tk
    from tkinter import ttk, filedialog, simpledialog, messagebox
    window = tk.Toplevel(app)
    window.title("角色与服装 · 批量工坊")
    window.transient(app)
    window.grab_set()
    data = dict(packId=defaults["packId"], version=defaults["version"], costumes=[], shared={})
    template = {}
    tools = ttk.Frame(window)
    tools.pack(fill="x")
    tree = ttk.Treeview(window, columns=("name",), height=12)
    tree.heading("#0", text="角色 / 服装")
    tree.heading("name", text="显示名")
    tree.pack(fill="both", expand=True)
    usage = ttk.Progressbar(window, maximum=BUDGET)
    usage.pack(fill="x")
    report = tk.Text(window, height=9, width=92)
    report.pack(fill="both", expand=True)

    def info(text, size=0):
        usage["value"] = size
        report.delete("1.0", "end")
        report.insert("end", text)

    def redraw():
        tree.delete(*tree.get_children())
        for i, row in enumerate(data["costumes"]):
            role = "role:" + row["characterId"]
            if not tree.exists(role):
                tree.insert("", "end", role, text=row["characterId"], open=True)
            tree.insert(role, "end", str(i), text=row["costumeId"], values=(row.get("name", ""),))

    def selected(*_):
        if not tree.focus().isdigit():
            return
        row = data["costumes"][int(tree.focus())]
        project = {**data.get("shared", {}).get(row["characterId"], {}), **row["project"]}
        if not project.get("model"):
            info("静态姿态图")
            return
        try:
            item = inspect_model(project["model"], int(project.get("textureSide", 2048)))
            info("附加方案 · " + ", ".join(row.get("motionSets", {})) + "\n" + describe(item), item["after"])
        except Exception as error:
            info(str(error))

    tree.bind("<<TreeviewSelect>>", selected)

    def run(action):
        try:
            def ask(label, value):
                return simpledialog.askstring(action, label, initialvalue=value, parent=window)
            if action == "打开":
                path = filedialog.askopenfilename(parent=window, filetypes=[("衣柜", "*.json")])
                if not path:
                    return
                loaded = json.loads(Path(path).read_text(encoding="utf-8"))
                require(isinstance(loaded.get("costumes"), list), "请选择衣柜工程")
                data.clear()
                data.update(loaded)
            elif action in ("保存", "整包导出"):
                suffix = ".zip" if action == "整包导出" else ".wardrobe.json"
                path = filedialog.asksaveasfilename(parent=window, defaultextension=suffix)
                if not path:
                    return
                if suffix == ".zip":
                    build(data, path)
                else:
                    Path(path).write_text(json.dumps(data, indent=2, ensure_ascii=False), encoding="utf-8")
                info("已保存 " + path)
            elif action == "分包导出":
                folder = filedialog.askdirectory(parent=window)
                if not folder:
                    return
                results = []
                for role in sorted({item["characterId"] for item in data["costumes"]}):
                    require(re.fullmatch("[a-z][a-z0-9-]{0,39}", role), "无效角色 ID")
                    dest = Path(folder) / (role + ".zip")
                    try:
                        require(not dest.exists(), "文件已存在")
                        build(dict(data, packId=data["packId"] + "." + role,
                                   costumes=[row for row in data["costumes"] if row["characterId"] == role]), dest)
                        results.append(role + " ✓")
                    except Exception as error:
                        results.append(role + " " + str(error))
                info("\n".join(results))
            elif action == "移除":
                if tree.focus().isdigit():
                    data["costumes"].pop(int(tree.focus()))
            elif action == "模板":
                path = filedialog.askopenfilename(parent=window, filetypes=[("动作槽到文件名", "*.json")])
                if path:
                    values = json.loads(Path(path).read_text(encoding="utf-8"))
                    require(isinstance(values, dict), "模板应为对象")
                    template.clear()
                    template.update(values)
                    info(str(template))
            elif action == "动作方案":
                require(tree.focus().isdigit(), "请选择服装")
                row = data["costumes"][int(tree.focus())]
                name = ask("方案 ID，输入已有 ID 可更新该方案", "alternate")
                if not name:
                    return
                changes = {k: v for k, v in defaults.items() if k.endswith((".entry", ".loop", ".expression"))}
                schemes = row.setdefault("motionSets", {})
                if name in schemes and messagebox.askyesno(action, "删除该方案？选否使用主窗口动作更新。", parent=window):
                    del schemes[name]
                else:
                    require(defaults.get("model") == row["project"].get("model") and changes, "请先在主窗口选择相同模型并绑定动作")
                    list(motion_variants([dict(row, motionSets={name: changes})]))
                    schemes[name] = changes
                info("附加方案 · " + ", ".join(schemes))
            elif action == "编辑":
                require(tree.focus().isdigit(), "请选择服装")
                row = data["costumes"][int(tree.focus())]
                for key in ("characterId", "costumeId", "name"):
                    value = ask(key, row.get(key, ""))
                    if value:
                        row[key] = value
            else:
                role = ask("角色 ID", "buddy")
                if not role:
                    return
                if action == "公共设置":
                    data.setdefault("shared", {})[role] = {k: v for k, v in defaults.items()
                                                         if k.endswith(".wav") or k == "script"}
                elif action == "加入当前":
                    suit = ask("服装 ID", "default")
                    if not suit:
                        return
                    data["costumes"].append(dict(characterId=role, costumeId=suit, project=copy.deepcopy(defaults)))
                else:
                    folder = filedialog.askdirectory(parent=window)
                    if not folder:
                        return
                    seen, lines = {}, []
                    for item, project in model_projects(folder, defaults, template):
                        if project is None:
                            lines.append(item["model"] + " " + item["error"])
                            continue
                        for path in item["files"].values():
                            digest = hashlib.sha256(path.read_bytes()).digest()
                            if digest in seen:
                                lines.append(f"重复 · {path} = {seen[digest]}")
                            seen[digest] = path
                        lines.extend(item["issues"])
                        name = Path(item["model"]).name.removesuffix(".model3.json")
                        suit = "s" + hashlib.sha256(Path(item["model"]).relative_to(Path(folder).resolve()).as_posix().encode()).hexdigest()[:10]
                        data["costumes"].append(dict(characterId=role, costumeId=suit, name=name, project=project))
                    info("\n".join(lines) or "扫描完成，点选服装查看贴图预算")
            redraw()
        except Exception as error:
            messagebox.showerror(action, str(error), parent=window)

    for action in ("打开", "加入当前", "公共设置", "模板", "批量扫描", "动作方案", "编辑", "移除", "保存", "整包导出", "分包导出"):
        ttk.Button(tools, text=action, command=lambda a=action: run(a)).pack(side="left")


def studio():
    import tkinter as tk
    from tkinter import filedialog as dialog, messagebox, ttk
    app = tk.Tk()
    app.title("Atlas  ·  伙伴资源包工坊")
    app.minsize(810, 515)
    body = ttk.Frame(app, padding=20)
    body.pack(fill="both", expand=True)
    body.columnconfigure(1, weight=1)
    project = {}
    pack_id, version = tk.StringVar(value="my.companion"), tk.StringVar(value="1")
    pose, voice = tk.StringVar(value="待机"), tk.StringVar(value="鼓励一")
    preview = ttk.Label(body, text="选择一张待机 PNG", anchor="center", width=32)
    preview.grid(row=0, column=0, rowspan=10, sticky="nsew", padx=(0, 18))
    fields = ttk.Frame(body)
    fields.grid(row=0, column=1, sticky="ew")
    for column, (name, var, width) in enumerate([("资源包 ID", pack_id, 26), ("版本", version, 9)]):
        ttk.Label(fields, text=name).grid(row=0, column=column * 2)
        ttk.Entry(fields, textvariable=var, width=width).grid(row=0, column=column * 2 + 1, padx=6)
    for row, name, mapping, var in [(2, "当前姿态", POSES, pose), (7, "当前语音", VOICES, voice)]:
        box = ttk.LabelFrame(body, text=name, padding=4)
        box.grid(row=row, column=1, sticky="ew")
        menu = ttk.Combobox(box, textvariable=var, values=list(mapping.values()), state="readonly")
        menu.pack(side="left")
        menu.bind("<<ComboboxSelected>>", lambda _: refresh())
    labels = {}

    def key(ext):
        if ext == "model":
            return ext
        mapping, var = (VOICES, voice) if ext == "wav" else (POSES, pose)
        return next(k for k, v in mapping.items() if v == var.get()) + "." + ext

    def refresh():
        for ext, label in labels.items():
            label.config(text=Path(project[key(ext)]).name if project.get(key(ext)) else "未绑定")
        image = project.get(key("png")) or project.get("idle.png")
        preview.config(image="", text="请选择待机 PNG")
        if image:
            try:
                pic = tk.PhotoImage(file=image)
                preview.pic = pic.subsample(max(1, math.ceil(max(pic.width(), pic.height()) / 270)))
                preview.config(image=preview.pic, text="")
            except tk.TclError:
                preview.config(text="无法预览图片")

    def choose(ext, suffix):
        path = dialog.askopenfilename(filetypes=[(suffix, "*." + suffix)])
        if path:
            if ext == "model" and project.get("model") != path:
                project.pop("idleStages", None)
            project[key(ext)] = path
            refresh()

    def browse():
        if directory := dialog.askdirectory(title="查找 Cubism 模型"):
            model_browser(app, project, directory, refresh)

    ttk.Button(body, text="扫描模型目录 · 检查贴图与自动匹配动作", command=browse).grid(row=9, column=1, sticky="ew")

    def remove(ext):
        if ext == "model":
            project.pop("idleStages", None)
        project.pop(key(ext), None)
        refresh()

    for row, title, ext, suffix in [(1, "选择模型", "model", "model3.json"), (3, "姿态图片", "png", "png"),
                                    (4, "进入动作", "entry", "motion3.json"), (5, "循环动作", "loop", "motion3.json"),
                                    (6, "表情文件", "expression", "exp3.json"), (8, "语音文件", "wav", "wav")]:
        bar = ttk.Frame(body, padding=4)
        bar.grid(row=row, column=1, sticky="ew")
        ttk.Button(bar, text=title, command=lambda e=ext, s=suffix: choose(e, s)).pack(side="left")
        labels[ext] = ttk.Label(bar, width=27)
        labels[ext].pack(side="left", padx=6)
        ttk.Button(bar, text="清除", width=6, command=lambda e=ext: remove(e)).pack(side="right")

    def run(action):
        try:
            project.update(packId=pack_id.get(), version=version.get())
            if action == "语音包":
                folder = dialog.askdirectory(title="选择 WAV 目录，可在保存的 JSON 中添加字幕和事件")
                if not folder:
                    return
                folder = Path(folder)
                library = dict(packId=pack_id.get(), version=version.get(),
                               voiceLibrary=[dict(file=str(wav)) for wav in sorted(folder.rglob("*.wav"))])
                archive = dialog.asksaveasfilename(defaultextension=".zip", filetypes=[("语音包", "*.zip")])
                if archive:
                    config = Path(archive).with_suffix(".voices.json")
                    require(not config.exists(), "同名语音工程已存在，请另存")
                    build(library, archive)
                    config.write_text(json.dumps(library, indent=2, ensure_ascii=False), encoding="utf-8")
                    messagebox.showinfo(action, "已生成语音包和可编辑工程")
                return
            if action == "外观":
                from tkinter import colorchooser
                if messagebox.askyesno("背景", "选择背景色？选否恢复透明。"):
                    color = colorchooser.askcolor()[1]
                    if color:
                        project["backdrop"] = color
                else:
                    project.pop("backdrop", None)
                if messagebox.askyesno("装饰", "选择透明边饰 PNG（最长边 512）？选否移除。"):
                    path = dialog.askopenfilename(filetypes=[("PNG", "*.png")])
                    if path:
                        project["ornament"] = path
                else:
                    project.pop("ornament", None)
                return
            if action == "衣柜":
                wardrobe_editor(app, copy.deepcopy(project))
                return
            if action == "试听":
                import winsound
                winsound.PlaySound(project[key("wav")], winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_NODEFAULT)
                return
            if action in ("打开工程", "导入 ZIP"):
                if action == "导入 ZIP":
                    source = dialog.askopenfilename(filetypes=[("伙伴资源包", "*.zip")])
                    if not source:
                        return
                    dest = dialog.askdirectory(title="选择工程保存目录（会创建新子目录）")
                    if not dest:
                        return
                    path = import_pack(source, dest)
                    messagebox.showinfo(action, f"已创建工程 {path}\n只还原伙伴素材与互动，其他资源组和元数据不会随工程重新导出。")
                else:
                    path = dialog.askopenfilename(filetypes=[("伙伴工程", "*.buddy.json")])
                if path:
                    values = json.loads(Path(path).read_text(encoding="utf-8"))
                    require(isinstance(values, dict) and all(isinstance(v, str) for k, v in values.items() if k not in ("script", "idleStages")), "工程格式错误")
                    check_script(values.get("script", {}))
                    pack_id.set(values["packId"])
                    version.set(values["version"])
                    project.clear()
                    project.update(values)
                    refresh()
                return
            suffix = ".zip" if action == "导出 ZIP" else ".buddy.json"
            path = dialog.asksaveasfilename(defaultextension=suffix, filetypes=[(action, "*" + suffix)])
            if path:
                if suffix == ".zip":
                    build(project, path)
                else:
                    require(path.endswith(suffix), "工程文件应以 .buddy.json 结尾")
                    Path(path).write_text(json.dumps(project, ensure_ascii=False, indent=2), encoding="utf-8")
                messagebox.showinfo(action, "已保存到 " + path)
        except Exception as err:
            messagebox.showerror(action, str(err))

    footer = ttk.Frame(body)
    footer.grid(row=10, column=0, columnspan=2, pady=12)
    ttk.Button(footer, text="互动与热区", command=lambda: interactions(app, project)).pack(side="left", padx=6)
    for action in ("语音包", "外观", "衣柜", "试听", "打开工程", "导入 ZIP", "保存工程", "导出 ZIP"):
        ttk.Button(footer, text=action, command=lambda a=action: run(a)).pack(side="left", padx=6)
    ttk.Label(body, text="姿态图即时预览  ·  仅待机 PNG 必填  ·  Live2D 动作请在游戏内检查").grid(row=11, columnspan=2)
    refresh()
    app.mainloop()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", nargs="?", type=Path)
    parser.add_argument("output", nargs="?", type=Path)
    parser.add_argument("--scan", type=Path, help="只读扫描模型目录")
    parser.add_argument("--side", type=int, choices=SIDES, help="导出贴图最长边")
    args = parser.parse_args()
    if args.scan:
        reports = list(scan(args.scan, args.side or 2048))
        for report in reports:
            print(report["model"], describe(report), sep="\n")
        raise SystemExit(int(not reports or any("error" in r for r in reports)))
    if args.project and args.output:
        project = json.loads(args.project.read_text(encoding="utf-8"))
        if args.side:
            project["textureSide"] = str(args.side)
        build(project, args.output)
    elif args.project:
        parser.error("需要同时指定工程和输出 ZIP")
    else:
        studio()
