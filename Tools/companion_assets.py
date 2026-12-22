"""Deduplicate Cubism assets within a wardrobe without changing their media bytes."""
import hashlib
import json
from pathlib import PurePosixPath

from companion_models import OPTIONAL, valid_path


def check(ok, message):
    if not ok:
        raise ValueError(message)


def share_model(spec, source, output, *, studio=False):
    """Relocate one declared model into a shared directory. Mutates only its pack spec."""
    main = spec["file"]
    declared = set(spec["files"])
    check(main in declared and main.endswith(".model3.json") and 2 <= len(declared) <= 64, main)
    check(all(valid_path(p) and p in source for p in declared), "模型依赖缺失或路径无效")
    paths = {}

    def put(raw, suffix):
        name = "models/" + hashlib.sha256(raw).hexdigest() + suffix
        check(output.setdefault(name, raw) == raw, "共享文件内容冲突")
        return name

    suffixes = (".png", ".moc3", ".motion3.json", ".exp3.json", *OPTIONAL.values())
    for name in sorted(declared - {main}):
        suffix = next((s for s in suffixes if name.lower().endswith(s)), None)
        check(suffix, "未知模型依赖 " + name)
        paths[name] = put(source[name], suffix)

    doc = json.loads(source[main].decode("utf-8-sig"))
    refs = doc["FileReferences"]
    base = PurePosixPath(main).parent

    def relative(name, suffix):
        check(valid_path(name) and name.lower().endswith(suffix), "无效模型引用 " + str(name))
        path = str(base / name)
        check(path in paths, "模型引用未声明 " + path)
        return PurePosixPath(paths[path]).name

    refs["Moc"] = relative(refs["Moc"], ".moc3")
    check(isinstance(refs["Textures"], list) and refs["Textures"], "缺少模型贴图")
    refs["Textures"] = [relative(name, ".png") for name in refs["Textures"]]
    for key, suffix in OPTIONAL.items():
        if refs.get(key):
            refs[key] = relative(refs[key], suffix)

    for field, suffix in (("Motions", ".motion3.json"), ("Expressions", ".exp3.json")):
        if studio:
            # Studio exports only the clips bound in the pack, not the source SDK's catalog.
            refs.pop(field, None)
            continue
        groups = refs.get(field, {})
        for items in (groups.values() if isinstance(groups, dict) else [groups]):
            for item in items:
                check(not item.get("Sound"), "不支持外部动作音频引用")
                item["File"] = relative(item["File"], suffix)
    if "crew" in spec:
        assets = spec["crew"]["assets"]
        for key, old in assets.items():
            assets[key] = paths[old]
    for phases in [*spec.get("motions", {}).values(), *spec.get("idleStages", []),
                   *(action for scene in spec.get("sceneMotions", []) for action in scene.values())]:
        for key, old in phases.items():
            suffix = ".exp3.json" if key == "expression" else ".motion3.json"
            check(old in paths and paths[old].endswith(suffix), "无效的动作引用 " + str(old))
            phases[key] = paths[old]
    raw = json.dumps(doc, ensure_ascii=False, separators=(",", ":")).encode()
    spec["file"] = put(raw, ".model3.json")
    spec["files"] = [spec["file"], *sorted(set(paths.values()))]
    return declared
