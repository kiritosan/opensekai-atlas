"""Atlas companion pack editor. Run without arguments for the desktop editor."""
import argparse
import io
import json
import math
from pathlib import Path
import re
import tempfile
import wave
import zipfile

POSES = dict(zip("idle celebrate break lowLife clear fullCombo allPerfect failure hello coach memory".split(),
                 "待机 庆祝 断连 担心 通关 全连 完美 失败 问候 指导 纪念".split()))
VOICES = dict(zip("Combo ComboAlt Break Hello Coach Memory".split(), "鼓励一 鼓励二 安慰 问候 指导 纪念".split()))
MB = 1024 * 1024


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def valid_path(name):
    return (0 < len(name) <= 512 and not re.search(r'[\x00-\x1f\\:"*?<>|]', name)
            and all(p and not p.endswith((".", " ")) and not re.match(
                r"(?i)^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)", p) for p in name.split("/")))


EVENTS = "见面 点击 训练 纪念 上部 中部 下部 待机一 待机二 休息提醒 AP FC 积分新高 近全连 通关 失败 连续失败".split()
DEFAULTS = [(8, 0), (1, 1), (9, 5), (10, 6), (8, 4), (1, 1), (9, 5), (8, 4), (1, 1),
            (9, 5), (6, 6), (5, 2), (1, 1), (9, 5), (4, 1), (7, 3), (9, 5)]


def check_script(script):
    require(isinstance(script, dict) and set(script) <= {"events", "regions"}, "互动配置无效")
    events, regions = script.get("events", {}), script.get("regions", [])
    require(isinstance(events, dict), "事件列表无效")
    for key, options in events.items():
        require(key in {str(i) for i in range(len(EVENTS))} and isinstance(options, list)
                and 1 <= len(options) <= 8, "事件编号无效或组合超过 8 组")
        for item in options:
            require(isinstance(item, dict) and set(item) == {"pose", "voice", "line"}
                    and type(item["pose"]) is int and 0 <= item["pose"] < len(POSES)
                    and type(item["voice"]) is int and 0 <= item["voice"] <= len(VOICES)
                    and isinstance(item["line"], str) and len(item["line"].encode("utf-16-le")) <= 60,
                    "动作或语音无效，台词最多 30 字（表情符号可能占两字）")
    require(isinstance(regions, list) and len(regions) <= 16, "最多 16 个热区")
    for region in regions:
        require(isinstance(region, dict) and set(region) == {"event", "points"}
                and type(region["event"]) is int and 4 <= region["event"] <= 6, "热区需绑定上部、中部或下部")
        points = region["points"]
        require(isinstance(points, list) and 3 <= len(points) <= 16 and all(
            isinstance(p, list) and len(p) == 2 and all(type(v) in (int, float) and 0 <= v <= 1 for v in p)
            for p in points), "热区需要图片内 3 到 16 个顶点")
        area = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(points, points[1:] + points[:1]))
        require(abs(area) > .000001, "热区面积过小，请重新绘制")
    return script


def build(project, out):
    out = Path(out)
    pack_id = project["packId"].strip()
    require(re.fullmatch("[a-z][a-z0-9.-]{0,127}", pack_id) and valid_path(pack_id), "无效的资源包 ID")
    version = project["version"].strip()
    require(0 < len(version) <= 128, "版本号不能为空或超过 128 字")
    files = {}
    paths = set()
    total = 0

    def add(name, path, suffix):
        nonlocal total
        source = Path(path).resolve(strict=True)
        require(source != out.resolve() and source.is_file() and source.name.lower().endswith(suffix),
                f"源文件无效：{source}")
        require(valid_path(name) and name.casefold() not in paths, f"资源路径冲突或无效：{name}")
        size = source.stat().st_size
        total += size
        require(0 < size <= (24 if suffix == ".moc3" else 8) * MB and total <= 64 * MB,
                f"文件为空或超过资源包大小限制：{source.name}")
        data = source.read_bytes()
        if suffix == ".png":
            require(data.startswith(b"\x89PNG\r\n\x1a\n") and data[12:16] == b"IHDR", "需要 PNG 图片")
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
    for key in VOICES:
        if path := project.get(key + ".wav"):
            voices["audio.companion" + key] = {"file": add(f"voices/{key}.wav", path, ".wav")}
    ext = {"opensekai.companion": sprites}
    if project.get("script") is not None:
        script = check_script(project["script"])
        if script.get("events") or script.get("regions"):
            ext["opensekai.companionScript"] = script
    groups = [{"id": "buddy", "category": "hud", "extensions": ext}]
    if voices:
        groups.append({"id": "voices", "category": "audio", "slots": voices})
        model["voiceGroup"] = "voices"
    motion_keys = [(p, phase) for p in POSES for phase in ("entry", "loop", "expression") if project.get(p + "." + phase)]
    if path := project.get("model"):
        root = Path(path).resolve().parent
        main = add("model/role.model3.json", path, ".model3.json")
        refs = json.loads(files[main].decode("utf-8-sig"))["FileReferences"]
        require(isinstance(refs["Textures"], list) and refs["Textures"], "模型缺少贴图")
        dependencies = [(refs["Moc"], ".moc3")] + [(t, ".png") for t in refs["Textures"]]
        for field, suffix in (("Physics", ".physics3.json"), ("Pose", ".pose3.json"),
                              ("DisplayInfo", ".cdi3.json"), ("UserData", ".userdata3.json")):
            if refs.get(field):
                dependencies.append((refs[field], suffix))
        for name, suffix in dict.fromkeys(dependencies):
            require(valid_path(name) and name.lower().endswith(suffix), "无效的模型依赖路径")
            src = (root / name).resolve()
            require(root in src.parents, "模型依赖超出了模型目录")
            add("model/" + name, src, suffix)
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
        deps = [name for name in files if name.startswith(("model/", "motion/"))]
        require(len(deps) <= 64, "模型及动作合计最多 64 个文件")
        model.update(file=main, files=deps, motions=motions)
    else:
        require(not motion_keys, "绑定动作前请先选择 model3.json")
    if model:
        ext["opensekai.companionModel"] = model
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


def interactions(app, project):
    import copy
    import tkinter as tk
    from tkinter import messagebox, ttk

    window = tk.Toplevel(app)
    window.title("伙伴工坊 · 互动与热区")
    window.transient(app)
    window.grab_set()
    script = copy.deepcopy(project.get("script", {}))
    events = script.setdefault("events", {})
    regions = script.setdefault("regions", [])
    frame = ttk.Frame(window, padding=16)
    frame.pack()
    canvas = tk.Canvas(frame, width=420, height=420, bg="#24283b", highlightthickness=0)
    canvas.grid(row=0, column=0, padx=(0, 16))
    tabs = ttk.Notebook(frame, width=396, height=412)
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

    event = field(editor, "事件", EVENTS)
    option = field(editor, "随机组合", ["游戏默认"])
    pose = field(editor, "动作", pose_names)
    voice = field(editor, "语音", voice_names)
    line = tk.StringVar()
    ttk.Label(editor, text="台词 · 留空使用游戏文案").pack(anchor="w")
    ttk.Entry(editor, textvariable=line).pack(fill="x", pady=4)
    buttons = ttk.Frame(editor)
    buttons.pack(fill="x", pady=8)
    ttk.Label(editor, text="编辑即覆盖本事件。删除最后一组可恢复游戏默认。", wraplength=360).pack(anchor="w")

    mode = field(drawing, "绘制方式", ["矩形 · 拖动", "多边形 · 逐点点击"])
    target = field(drawing, "响应事件", EVENTS[4:7])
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
            color = ("#64e2e8", "#ff9eb4", "#f7dc73")[item["event"] - 4]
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
        choices[number] = dict(pose=pose.current(), voice=voice.current(), line=line.get())
        preview()

    def add():
        choices = events.setdefault(str(active), [])
        if len(choices) == 8:
            status.set("每个事件最多 8 组")
            return
        choices.append(dict(pose=pose.current(), voice=voice.current(), line=line.get()))
        load(active, len(choices) - 1)

    def remove():
        choices = events.get(str(active))
        if choices:
            choices.pop(number)
            if not choices:
                del events[str(active)]
            load(active, max(0, number - 1))

    def listen():
        try:
            import winsound
            if not voice.current():
                winsound.PlaySound(None, 0)
                status.set("此组为静音")
                return
            path = project.get(list(VOICES)[voice.current() - 1] + ".wav")
            require(path, "请先在主窗口绑定此语音")
            winsound.PlaySound(path, winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_NODEFAULT)
        except Exception as err:
            status.set(str(err))

    def refresh_regions():
        listing.delete(0, "end")
        for i, region in enumerate(regions):
            listing.insert("end", f'{i + 1}   {EVENTS[region["event"]]}   ·   {len(region["points"])} 个顶点')
        redraw()

    def finish():
        if not pending:
            return
        region = dict(event=target.current() + 4, points=pending.copy())
        try:
            check_script({"regions": regions + [region]})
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
            project[key(ext)] = path
            refresh()

    def remove(ext):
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
            if action == "试听":
                import winsound
                winsound.PlaySound(project[key("wav")], winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_NODEFAULT)
                return
            if action == "打开工程":
                path = dialog.askopenfilename(filetypes=[("伙伴工程", "*.buddy.json")])
                if path:
                    values = json.loads(Path(path).read_text(encoding="utf-8"))
                    require(isinstance(values, dict) and all(isinstance(v, str) for k, v in values.items() if k != "script"), "工程格式错误")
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
    for action in ("试听", "打开工程", "保存工程", "导出 ZIP"):
        ttk.Button(footer, text=action, command=lambda a=action: run(a)).pack(side="left", padx=6)
    ttk.Label(body, text="姿态图即时预览  ·  仅待机 PNG 必填  ·  Live2D 动作请在游戏内检查").grid(row=11, columnspan=2)
    refresh()
    app.mainloop()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", nargs="?", type=Path)
    parser.add_argument("output", nargs="?", type=Path)
    args = parser.parse_args()
    if args.project and args.output:
        build(json.loads(args.project.read_text(encoding="utf-8")), args.output)
    elif args.project:
        parser.error("需要同时指定工程和输出 ZIP")
    else:
        studio()
