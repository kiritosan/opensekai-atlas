"""Build a local, offline companion collection from an exported wardrobe catalog."""
import argparse
import csv
import hashlib
import json
import re
import shutil
import zipfile
from collections import defaultdict
from html import escape
from pathlib import Path


def manifest(path):
    with zipfile.ZipFile(path) as z:
        return json.loads(z.read("pack.json"))


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def page(path, title, body):
    path.write_text(f"""<!doctype html><html lang="zh"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>{title}</title>
<style>body{{font:17px/1.7 system-ui;background:#101929;color:#edf5ff;margin:5% auto;width:90%;max-width:920px}}
a{{color:#79ebdb}} section{{background:#1c2940;padding:1em;border-radius:16px;margin:12px 0}}
small{{color:#bed0ee}}h1{{line-height:1.2}}</style><small>ATLAS　/　伙伴收藏</small>
<h1>{title}</h1>{body}</html>""", encoding="utf8")


def build(root, aliases):
    target = root / "RecommendedPacks"
    roles = defaultdict(dict)
    voices = dict(aliases)
    with (root / "catalog.csv").open(encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            name, role, voice = (row[k] for k in ("安装包", "角色", "语音库"))
            if not re.fullmatch("[a-z][a-z0-9-]*", role) or not re.fullmatch(r"[a-z0-9-]+\.zip", name):
                raise ValueError(row)
            roles[role].setdefault(name, []).append(row["服装"])
            if voice and voices.setdefault(voice, role) != role:
                raise ValueError(voice)
    banks = defaultdict(list)
    for p in sorted((root / "VoicePacks").glob("*.zip")):
        role = voices.get(p.stem, "unassigned")
        if role not in roles and role != "unassigned":
            raise ValueError(role)
        banks[role].append(p)
    if banks.get("unassigned"):
        roles["unassigned"] = {}
    index, hashes = [], {}
    for role, packs in sorted(roles.items()):
        folder = target / role.upper()
        body = '<a href="../index.html">全部角色</a>'
        files = []
        for name, suits in sorted(packs.items(), key=lambda pair: ("-part" in pair[0], pair[0])):
            src = root / "Packs" / name
            old = manifest(src)
            alt = root / "MotionPacks" / name
            if alt.exists():
                new = manifest(alt)
                def groups(m):
                    return {(g["category"], g["id"]) for g in m["groups"]}
                if old["packId"] != new["packId"] or not groups(old) <= groups(new):
                    raise ValueError(f"Incomplete upgrade: {name}")
                src = alt
            label = "增强版" if src == alt else "补充包" if "-part" in name else "角色包"
            files.append((src, "Characters", label, " · ".join(suits)))
        files.extend((p, "Voices", "独立语音", "安装后在伙伴面板选择语音库") for p in banks[role])
        for src, kind, label, detail in files:
            dest = folder / kind / src.name
            dest.parent.mkdir(parents=True, exist_ok=True)
            sha = digest(src)
            if not dest.exists():
                with src.open("rb") as f, dest.open("xb") as out:
                    shutil.copyfileobj(f, out, 1024 * 1024)
            if digest(dest) != sha:
                raise ValueError(f"Different or incomplete file: {dest}")
            hashes[dest.relative_to(target).as_posix()] = sha
            version = escape(str(manifest(src)["version"]))
            body += f'<section>{label}　<a download href="{kind}/{escape(src.name)}">{escape(src.name)}</a>　v{version}<br><small>{escape(detail)}</small></section>'
        title = role.upper() if packs else "未关联语音"
        page(folder / "index.html", title, body)
        index.append(f'<section><a href="{folder.name}/index.html">{title}</a>　{sum(map(len,packs.values()))} 套服装 · {len(banks[role])} 个语音库</section>')
    page(target / "index.html", "推荐资源包", "先导入角色包和补充包，再按需导入独立语音。"+ "".join(index))
    (target / "sha256.json").write_text(json.dumps(hashes, indent=2), encoding="utf8")
    print(len(hashes), "verified", list(p.name for p in banks["unassigned"]))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--voice", action="append", default=[], metavar="BANK=ROLE")
    args = parser.parse_args()
    build(args.root, (item.split("=", 1) for item in args.voice))
