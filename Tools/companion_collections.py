"""Export one installable ZIP per character from a verified recommendation folder."""
import argparse
import hashlib
import json
import re
import shutil
import tempfile
import zipfile
from collections import defaultdict
from pathlib import Path

from recommend_companions import digest, manifest, page


def export(folder):
    catalog = json.loads((folder / "sha256.json").read_text(encoding="utf8"))
    roles = defaultdict(list)
    for key, sha in catalog.items():
        if not re.fullmatch(r"[A-Z0-9-]+/(Characters|Voices)/[a-zA-Z0-9_.-]+\.zip", key):
            raise ValueError(key)
        roles[key.split("/")[0]].append((folder / key, sha))
    output = folder / "Collections"
    output.mkdir(exist_ok=True)
    links = []
    for name, entries in sorted(roles.items()):
        entries.sort(key=lambda x: (x[0].parent.name, "-part" in x[0].stem, x[0].name))
        count = sum(p.parent.name == "Characters" for p, _ in entries)
        if not count:
            continue
        if len(entries) > 8 or len({manifest(p)["packId"] for p, _ in entries}) != len(entries):
            raise ValueError(name)
        dest = output / (name + ".zip")
        with tempfile.TemporaryDirectory(dir=output) as temp:
            archive = Path(temp) / dest.name
            with zipfile.ZipFile(archive, "w", zipfile.ZIP_STORED) as z:
                for i, (source, sha) in enumerate(entries):
                    if source.stat().st_size > 65 * 1024**2 or not re.fullmatch("[0-9a-f]{64}", sha):
                        raise ValueError(source)
                    with source.open("rb") as src, z.open(f"atlas-v1/{i:02}-{sha}.zip", "w") as dst:
                        shutil.copyfileobj(src, dst, 1024**2)
            if archive.stat().st_size > 256 * 1024**2:
                raise ValueError(name)
            with zipfile.ZipFile(archive) as z:
                for member, (_, sha) in zip(z.infolist(), entries, strict=True):
                    with z.open(member) as stream:
                        if hashlib.file_digest(stream, "sha256").hexdigest() != sha:
                            raise ValueError(member.filename)
            if dest.exists():
                if digest(archive) != digest(dest):
                    raise FileExistsError(dest)
            else:
                archive.rename(dest)
        links.append(f'<section><a download href="{dest.name}">{name}</a>　{count} 个角色包 · '
                     f'{len(entries)-count} 个语音库 · {dest.stat().st_size/1024**2:.1f} MiB　'
                     f'<a href="../{name}/index.html">查看分包</a></section>')
        print(name, len(entries), flush=True)
    page(output / "index.html", "一键安装角色合集", "下载角色 ZIP 后直接在游戏资源包页导入，无需解压。已有相同内容会跳过。" + "".join(links))
    print("Verified", len(links), "collections")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    export(parser.parse_args().folder)
