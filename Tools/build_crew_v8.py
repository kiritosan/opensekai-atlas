"""Compile reviewed character packs into self-contained Crew v8 packages."""
import argparse
import hashlib
import json
import re
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

MODEL = "opensekai.companionModel"
RESULTS = ("clear", "fullCombo", "allPerfect", "failure")
ROUTES = Path(__file__).with_name("crew_routes.json")


def compile_model(model, route):
    motions = model.pop("motions")
    scenes = model.pop("sceneMotions", [])
    banks = model.pop("speech", [])
    phases = [motions["idle"], *model.pop("idleStages", [])]
    if len(scenes) not in (0, 1, len(phases)) or len(banks) not in (0, 1, len(phases)):
        raise ValueError("Incomplete scene or voice routing")
    for patch in route.get("patches", []):
        target = phases[patch["stage"]]
        if patch["field"] not in ("entry", "exit") or patch["field"] in target or patch["file"] not in model["files"]:
            raise ValueError(patch)
        target[patch["field"]] = patch["file"]
    assets = {}
    ids = {}

    def ref(path):
        if path not in model["files"]:
            raise ValueError(path)
        if path not in ids:
            key = f"clip-{len(ids) + 1:02}"
            ids[path] = key
            assets[key] = path
        return ids[path]

    def action(mapping):
        return {k: ref(v) for k, v in mapping.items()}

    def step(item):
        pose, field = item["motion"].split(".")
        return dict(item, motion=ref(motions[pose][field]))

    directed = model.pop("resultsOnly", False)
    model.pop("continuousIdle", None)
    crew = model["crew"] = dict(version=8, assets=assets, resultsOnly=directed,
                                clock="song" if scenes else "automatic", stages=[],
                                live={} if directed else {k: action(v) for k, v in motions.items()
                                                          if k in ("celebrate", "break", "lowLife")},
                                performances={name: [step(x) for x in items] for name, items in
                                              route.get("performances", {}).items()},
                                triggers=route.get("triggers", []))
    for i, phase in enumerate(phases):
        scene = scenes[min(i, len(scenes) - 1)] if scenes else motions
        home = {k: action(v) for k, v in scene.items() if k not in RESULTS}
        if not scenes and i:
            home["idle"] = {"loop": ref(phase["loop"])}
        result = {k: action(scene[k]) if k in scene else dict(home["idle"]) for k in RESULTS}
        stage = dict(idle=action(phase), home=home, result=result)
        if banks:
            stage["voiceBank"] = banks[0 if len(banks) == 1 else i]
        crew["stages"].append(stage)
    return crew


def audit(model, archive, speech):
    crew = model["crew"]
    assets = crew["assets"]
    if (crew["version"] != 8 or crew["clock"] not in ("song", "automatic")
            or not 1 <= len(crew["stages"]) <= 9 or not 1 <= len(assets) <= 64
            or not isinstance(crew["resultsOnly"], bool)
            or set(crew) - {"assets", "version", "clock", "stages", "live", "performances", "triggers", "resultsOnly"}
            or not all(re.fullmatch(r"[a-z][a-z0-9.-]{0,127}", k) for k in [*assets, *crew["performances"]])):
        raise ValueError("Invalid Crew definition")
    used = set()
    durations = {}
    for key, path in assets.items():
        if path not in model["files"]:
            raise ValueError(path)
        if path.endswith(".motion3.json"):
            duration = json.loads(archive.read(path))["Meta"]["Duration"]
            if not 0 < duration <= 60:
                raise ValueError(path)
            durations[key] = duration

    def visit(action):
        if not action or set(action) - {"entry", "loop", "exit", "expression"}:
            raise ValueError(action)
        for field, key in action.items():
            if (key not in assets or (field != "expression" and key not in durations)
                    or (field == "expression" and not assets[key].endswith(".exp3.json"))):
                raise ValueError(key)
            used.add(key)

    for action in crew["live"].values():
        visit(action)
    stages = crew["stages"]
    if sum("voiceBank" in s for s in stages) not in (0, len(stages)):
        raise ValueError("Partial voice routing")
    fallback = []
    for index, stage in enumerate(stages):
        if (set(stage) - {"idle", "home", "result", "voiceBank"} or set(stage["result"]) != set(RESULTS)
                or set(stage["home"]) - {"idle", "celebrate", "break", "lowLife", "hello", "coach", "memory"}):
            raise ValueError(stage)
        visit(stage["idle"])
        if "loop" not in stage["idle"] or "loop" not in stage["home"]["idle"]:
            raise ValueError(stage)
        for action in stage["home"].values():
            visit(action)
        for key in RESULTS:
            visit(stage["result"][key])
            if stage["result"][key] == stage["home"]["idle"]:
                fallback.append([index, key])
        if "voiceBank" in stage and stage["voiceBank"] not in speech:
            raise ValueError(stage["voiceBank"])
    timeline = []
    if set(crew["performances"]) != {t["play"] for t in crew["triggers"]}:
        raise ValueError("Unreachable or missing sequence")
    if len(crew["triggers"]) > 32:
        raise ValueError("Too many rules")
    for rule in crew["triggers"]:
        i = rule["stage"]
        when, at = rule["when"], rule.get("value", 0)
        if (set(rule) - {"stage", "when", "value", "maxPlays", "priority", "play"}
                or when not in {"sceneEnter", "stageEnter", "sceneExit", "comboBreak", "lifeLow",
                                "stageElapsed", "idleLoops", "songTime", "songProgress", "combo", "randomIdle"}
                or not 0 <= at <= 86400 or when == "songProgress" and at > 1
                or when == "sceneEnter" and i != 0
                or when in {"sceneEnter", "stageEnter", "sceneExit", "comboBreak", "lifeLow"} and at != 0
                or when in {"idleLoops", "randomIdle", "combo"} and (not isinstance(at, int) or at < 1)
                or not 1 <= rule.get("maxPlays", 1) <= 32 or not 0 <= rule.get("priority", 0) <= 100):
            raise ValueError(rule)
        if not all(type(value) is int for value in (i, rule.get("maxPlays", 1), rule.get("priority", 0))):
            raise ValueError(rule)
        if not 0 <= i < len(stages):
            raise ValueError(rule)
        seq = crew["performances"][rule["play"]]
        if not 1 <= len(seq) <= 16:
            raise ValueError(rule)
        seconds = 0
        for step in seq:
            key = step["motion"]
            loops = step.get("loops", 1)
            if not isinstance(loops, int) or not 1 <= loops <= 32:
                raise ValueError(step)
            used.add(key)
            offset = step.get("offset", 0)
            if not 0 <= offset < durations[key]:
                raise ValueError(step)
            length = (durations[key] - offset) * loops
            if (set(step) - {"motion", "offset", "loops", "voice", "voiceDelay"}
                    or not 0 <= step.get("voiceDelay", 0) < length or step.get("voiceDelay", 0) > 60
                    or step.get("voice") not in {None, "crew.start", "crew.combo", "crew.break", "crew.low"}
                    or step.get("voiceDelay") and not step.get("voice")):
                raise ValueError(step)
            if step.get("voice") and not any(c.get("cue") == step["voice"]
                    for c in speech.get(stages[i].get("voiceBank"), {}).get("clips", [])):
                raise ValueError("Missing voice cue: " + step["voice"])
            seconds += length
        idle = stages[i]["idle"]
        start = rule.get("value", 0)
        if rule["when"] == "idleLoops":
            start *= durations[idle["loop"]]
        if rule["when"] in ("stageElapsed", "idleLoops", "stageEnter", "sceneEnter"):
            start += durations.get(idle.get("entry"), 0)
        else:
            start = None
        timeline.append(dict(rule, startAfterExit=None if start is None else round(start, 3), duration=round(seconds, 3)))
    paths = {p for p in model["files"] if p.endswith(".motion3.json")}
    missing = paths - {assets[k] for k in used}
    if missing or used != set(assets):
        raise ValueError(f"Unreachable clips: {missing}, {set(assets) - used}")
    return dict(motions=len(paths), stages=len(stages), timeline=timeline, idleFallbacks=fallback, unreachable=sorted(missing),
                voices=[s.get("voiceBank") for s in stages])


def build(source, output, routes, definitions=None, preview=False):
    """Keep media immutable. Allow editing logical actions directly on a v8 re-build."""
    definitions = definitions or {}
    resolved = {}
    output.mkdir(parents=True, exist_ok=True)
    report, hashes = {}, []
    for path in sorted(source.glob("*.zip")):
        with ZipFile(path) as archive:
            manifest = json.loads(archive.read("pack.json"))
            manifest["version"] = "8.0.0"
            speech = manifest.get("extensions", {}).get("opensekai.speech", {})
            for group in manifest["groups"]:
                key = group["id"]
                model = group["extensions"][MODEL]
                if "crew" not in model:
                    compile_model(model, routes.get(key, {}))
                if key in definitions:
                    model["crew"] = definitions[key]
                resolved[key] = model["crew"]
                try:
                    if key in report:
                        raise ValueError("duplicate outfit")
                    report[key] = audit(model, archive, speech)
                except Exception as error:
                    raise ValueError(f"{path}: {key}: {error}") from error
            if preview:
                continue
            dest = output / path.name
            with ZipFile(dest, "w", ZIP_DEFLATED, compresslevel=2) as target:
                for name in archive.namelist():
                    data = (json.dumps(manifest, ensure_ascii=False, separators=(",", ":")).encode()
                            if name == "pack.json" else archive.read(name))
                    target.writestr(archive.getinfo(name), data)
            hashes.append(f"{hashlib.sha256(dest.read_bytes()).hexdigest()}  {path.name}")
    if not report or set(definitions) - report.keys():
        raise ValueError("Empty input or unused outfit definitions")
    (output / "definitions.json").write_text(json.dumps(resolved, indent=2), encoding="utf8")
    (output / "audit.json").write_text(json.dumps(report, indent=2), encoding="utf8")
    if preview:
        for name, row in report.items():
            for event in row["timeline"]:
                print(name, "stage", event["stage"], event["when"], "->", event["play"],
                      "@", event["startAfterExit"], "duration", event["duration"])
        return
    (output / "SHA256SUMS.txt").write_text("\n".join(hashes) + "\n", encoding="utf8")
    print(len(hashes), "packs", len(report), "outfits", sum(r["stages"] for r in report.values()),
          "stages", sum(r["motions"] for r in report.values()), "motions")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("output", type=Path)
    cli.add_argument("--routes", type=Path, default=ROUTES)
    cli.add_argument("--definitions", type=Path, help="JSON object keyed by outfit id")
    cli.add_argument("--preview", action="store_true", help="Check routes and show timings without writing any ZIP")
    args = cli.parse_args()
    if args.source.resolve() == args.output.resolve():
        cli.error("Use a separate destination")
    definitions = json.loads(args.definitions.read_text(encoding="utf8")) if args.definitions else {}
    build(args.source, args.output, json.loads(args.routes.read_text(encoding="utf8")), definitions, args.preview)
