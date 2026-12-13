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
    require(total + len(files["pack.json"]) <= 64 * MB, "资源包超过 64 MiB")
    require(out.suffix.lower() == ".zip", "输出文件应为 ZIP")
    with tempfile.TemporaryDirectory(dir=out.parent) as tmp:
        temp = Path(tmp) / "export.zip"
        with zipfile.ZipFile(temp, "w", zipfile.ZIP_DEFLATED) as archive:
            for name, data in files.items():
                archive.writestr(name, data)
        temp.replace(out)
    return manifest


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
                    require(isinstance(values, dict) and all(isinstance(v, str) for v in values.values()), "工程格式错误")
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
