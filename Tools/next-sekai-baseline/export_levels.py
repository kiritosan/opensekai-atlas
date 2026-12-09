"""Export the upstream engine's built-in test levels as LevelData JSON.

Runs inside the upstream engine's virtual environment:

    python -I export_levels.py <upstream checkout> <output directory> [--check]

Each level is written to <output>/<level name>/level-data.json.gz with a level.json holding its name and title, the
same layout as Tools/fixtures/next-sekai-stage/<level>/, which NextSekaiStageGoldenTests reads, so the output may be
the fixture directory itself. The level data is compact JSON, gzip level 9 with a zero timestamp.

gzip bytes depend on the zlib build as well as the data (the upstream environment's Python ships zlib-ng, which
compresses differently from classic zlib), so files are compared by content: a level whose data and title are
unchanged keeps its file as it is, and exporting over the fixtures leaves git clean whatever zlib wrote them.

--check writes nothing. It reports every level whose content differs from <output>, and every level missing from
either side, and exits with 1 if there is any.

The levels are part of the MIT-licensed upstream source; their background music is not exported.
"""

import gzip
import json
import sys
from pathlib import Path


def level_data_bytes(data) -> bytes:
    return json.dumps(data, separators=(",", ":")).encode("utf-8")


def read_level_data(path: Path):
    """The decompressed level data at path, or None when there is none."""
    if not path.is_file():
        return None
    return gzip.decompress(path.read_bytes())


def read_info(path: Path):
    if not path.is_file():
        return None
    return json.loads(path.read_text(encoding="utf-8"))


def main() -> None:
    arguments = [argument for argument in sys.argv[1:] if argument != "--check"]
    check = len(arguments) != len(sys.argv) - 1
    upstream = Path(arguments[0]).resolve()
    output = Path(arguments[1]).resolve()
    sys.path.insert(0, str(upstream))

    from sonolus.build.level import build_level_data

    from sekai.test_level import load_levels

    problems = []
    exported = set()
    for level in load_levels():
        exported.add(level.name)
        directory = output / level.name
        text = level_data_bytes(build_level_data(level.data))
        info = {"name": level.name, "title": level.title}
        data_path = directory / "level-data.json.gz"
        info_path = directory / "level.json"
        same_data = read_level_data(data_path) == text
        same_info = read_info(info_path) == info

        if check:
            if not same_data:
                problems.append(f"{level.name}: level-data.json.gz " + ("is missing" if not data_path.is_file() else "differs"))
            if not same_info:
                problems.append(f"{level.name}: level.json " + ("is missing" if not info_path.is_file() else "differs"))
            continue

        directory.mkdir(parents=True, exist_ok=True)
        # An uncompressed copy left by an older export would sit next to the fixture and never be read.
        (directory / "level-data.json").unlink(missing_ok=True)
        if not same_data:
            data_path.write_bytes(gzip.compress(text, compresslevel=9, mtime=0))
        if not same_info:
            info_path.write_text(json.dumps(info, ensure_ascii=False, indent=1), encoding="utf-8")
        print(f"{level.name}: {'unchanged' if same_data and same_info else 'written'}")

    if check:
        if output.is_dir():
            for directory in sorted(path for path in output.iterdir() if path.is_dir()):
                if directory.name not in exported and (directory / "level-data.json.gz").is_file():
                    problems.append(f"{directory.name}: not an upstream test level")
        for problem in problems:
            print(problem)
        print(f"{len(exported)} levels checked, {len(problems)} problem(s)")
        sys.exit(1 if problems else 0)


if __name__ == "__main__":
    main()
