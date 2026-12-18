"""Compose explicitly reviewed scene variants into a single playable outfit."""

MODEL = "opensekai.companionModel"
SCRIPT = "opensekai.companionScript"


def combine(manifest, files, rules):
    groups = manifest["groups"]
    by_id = {g["extensions"][SCRIPT]["costumeId"]: g for g in groups}
    if len(groups) != len(by_id):
        raise ValueError("Duplicate source costume")
    for target, rule in rules.items():
        game, scenes = rule["game"], rule.get("scenes", [])
        members = [game, *scenes, *rule.get("omit", [])]
        if len(set(members)) != len(members) or not set(members) <= by_id.keys():
            raise ValueError(f"Missing or duplicate source for {target}")
        base = by_id[game]
        ext = base["extensions"]
        model, script = ext[MODEL], ext[SCRIPT]
        count = 1 + len(model.get("idleStages", []))
        if len(scenes) not in (0, 1, count):
            raise ValueError(f"Unexpected phase count for {target}")

        def artwork(asset):
            return sorted(f for f in asset["files"] if f.endswith((".moc3", ".png", ".physics3.json")))

        for member in members[1:]:
            source = by_id[member]["extensions"]
            other = source[MODEL]
            if source[SCRIPT]["characterId"] != script["characterId"] or artwork(other) != artwork(model):
                raise ValueError(f"Incompatible model for {member}")
            if member in scenes:
                phase = scenes.index(member)
                banks = model.get("speech", [])
                expected = banks if len(banks) <= 1 else [banks[phase]]
                if other.get("speech", []) != expected or other.get("idleStages"):
                    raise ValueError(f"Unexpected voice or animation phase for {member}")
                actions = other["motions"]
                if not actions.get("idle", {}).get("loop"):
                    raise ValueError(f"Missing scene idle for {member}")
                model.setdefault("sceneMotions", []).append(actions)
                paths = {path for action in actions.values() for path in action.values() if path}
                if not paths <= set(other["files"]):
                    raise ValueError(f"Undeclared scene animation for {member}")
                model["files"] = sorted(set(model["files"]) | paths)
            groups.remove(by_id[member])
        if scenes:
            ext["opensekai.companion"] = by_id[scenes[0]]["extensions"]["opensekai.companion"]
        base["displayName"] = rule["name"]
        base["id"] = f'role.{script["characterId"]}.{target}'
        script["costumeId"] = target

    if not rules:
        return
    kept = set()
    banks = set()
    for group in groups:
        ext = group["extensions"]
        kept.update(ext[MODEL]["files"])
        kept.add(ext["opensekai.companion"]["hud.companion.idle"]["file"])
        banks.update(ext[MODEL].get("speech", []))
    speech = manifest.get("extensions", {}).get("opensekai.speech", {})
    for key in list(speech):
        if key not in banks:
            del speech[key]
            continue
        kept.update(f'voices/custom/{clip["clip"]}.wav' for clip in speech[key]["clips"])
    if not kept <= files.keys():
        raise ValueError("Missing referenced file")
    for path in list(files):
        if path not in kept:
            del files[path]
