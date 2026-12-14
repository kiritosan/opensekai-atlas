"""Rebuild a verified recommendation folder into a separate, compact release."""
import argparse
from collections import defaultdict
from html import escape
import json
from pathlib import Path
import re
import shutil
import zipfile

from companion_assets import check
from companion_collections import export
from merge_companions import merge
from recommend_companions import digest, manifest, page


def bind_series(path, series, version):
    with zipfile.ZipFile(path) as z:
        data = {name: z.read(name) for name in z.namelist()}
    spec = json.loads(data["pack.json"])
    spec["version"] = version
    for group in spec["groups"]:
        ext = group.get("extensions", {})
        if "opensekai.companion" in ext or "opensekai.voiceLibrary" in ext:
            ext["opensekai.companionSeries"] = series
    data["pack.json"] = json.dumps(spec, ensure_ascii=False, separators=(",", ":")).encode()
    check(len(data["pack.json"]) <= 256 * 1024 and sum(map(len, data.values())) <= 64 * 1024**2, path)
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        for key, value in data.items():
            z.writestr(key, value)


def rebuild(source, target, version, tagged=()):
    catalog = json.loads((source / "sha256.json").read_text(encoding="utf8"))
    roles = defaultdict(list)
    for key, sha in catalog.items():
        check(re.fullmatch(r"[A-Z0-9-]+/(Characters|Voices)/[a-zA-Z0-9_.-]+\.zip", key), key)
        path = source / key
        check(digest(path) == sha, key)
        roles[key.split("/")[0]].append(path)
    check(set(tagged) <= set(roles), "未知角色")
    target.mkdir(parents=True, exist_ok=False)
    report, hashes, links = {}, {}, []
    for role, parts in sorted(roles.items()):
        folder = target / role
        packs = sorted((p for p in parts if p.parent.name == "Characters"),
                       key=lambda p: ("-part" in p.stem, p.name))
        voices = sorted(p for p in parts if p.parent.name == "Voices")
        body = '<a href="../index.html">返回全部角色</a>'
        outputs = []
        series = None
        if packs:
            dest = folder / "Characters" / packs[0].name
            dest.parent.mkdir(parents=True)
            row = report[role] = merge(packs, dest, version)
            outputs.append(dest)
            if role in tagged:
                series = row["packId"]
            body += f'<section><a download href="../Collections/{role}.zip">下载完整合集</a>　{row["outfits"]} 个形象 · {len(voices)} 个语音库</section>'
            print(role, row["outfits"], flush=True)
        for voice in voices:
            dest = folder / "Voices" / voice.name
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(voice, dest)
            outputs.append(dest)
        for dest in outputs:
            if series:
                bind_series(dest, series, version)
            hashes[dest.relative_to(target).as_posix()] = digest(dest)
            meta = manifest(dest)
            if dest.parent.name == "Characters":
                with zipfile.ZipFile(dest) as z:
                    row["after"] = sum(i.file_size for i in z.infolist())
                row["zipBytes"] = dest.stat().st_size
            labels = [escape(g.get("displayName") or g["id"]) for g in meta["groups"] if g["category"] == "hud"]
            body += f'<section><a download href="{dest.parent.name}/{dest.name}">{dest.name}</a>　v{escape(meta["version"])}<br><small>{" · ".join(labels)}</small></section>'
        title = role if packs else "未关联语音"
        page(folder / "index.html", title, body)
        desc = f'{row["outfits"]} 个形象 · {row["after"]/1024**2:.2f} MiB 解压后 · ' if packs else ""
        links.append(f'<section><a href="{role}/index.html">{title}</a>　{desc}{len(voices)} 个语音库</section>')
    for name, data in (("sha256", hashes), ("capacity", report)):
        (target / (name + ".json")).write_text(json.dumps(data, indent=2), encoding="utf8")
    export(target)
    page(target / "index.html", "角色资源包 · " + escape(version),
         '<a href="Collections/index.html">一键安装合集</a>　每个角色一个主包，独立语音可选。' + "".join(links))
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("target", type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--tag-series", action="append", default=[], metavar="ROLE")
    args = parser.parse_args()
    rebuild(args.source, args.target, args.version, args.tag_series)
