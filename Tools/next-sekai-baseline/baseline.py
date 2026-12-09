"""Run a level through the compiled upstream play mode and write geometry baselines.

Runs inside the upstream engine's virtual environment:

    python -I baseline.py --build <compile output> --level <level-data.json[.gz]> --out <baseline.json>
        [--times 1,2.5,4] [--every 0.5 [--until 30]] [--fps 60] [--aspect 1.7778]
        [--option NAME=VALUE ...] [--touches touches.json] [--no-draws]

The output holds, after preprocessing, every entity's data fields (hit boxes, target times, resolved lanes), and
for each sampled frame the level-memory globals (camera layout and the like), every stage's shared memory and
every draw call; after the last sampled frame, every scored entity's state and EntityInput. With --touches the
touch script (touch_script.py writes one) is fed in and kept in the output. Without --until, --every samples up to
one second after the last judgment time.
Numbers are rounded to 6 decimal places.
"""

from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import sys
import threading
from pathlib import Path

PRECISION = 6


def rounded(value):
    if isinstance(value, float):
        result = round(value, PRECISION)
        return 0.0 if result == 0 else result
    if isinstance(value, list):
        return [rounded(v) for v in value]
    if isinstance(value, dict):
        return {k: rounded(v) for k, v in value.items()}
    return value


def parse_args(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--level", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--times", default="")
    parser.add_argument("--every", type=float, default=0.0)
    parser.add_argument("--until", type=float, default=0.0)
    parser.add_argument("--fps", type=float, default=60.0)
    parser.add_argument("--aspect", type=float, default=16 / 9)
    parser.add_argument("--option", action="append", default=[])
    parser.add_argument("--touches", type=Path)
    parser.add_argument("--no-draws", action="store_true")
    return parser.parse_args(argv)


def level_json_bytes(path: Path) -> bytes:
    """The level data's JSON bytes: a .gz (or any gzip-magic) file is decompressed first."""
    raw = path.read_bytes()
    return gzip.decompress(raw) if raw[:2] == b"\x1f\x8b" else raw


def sample_frames(args, last_target_time: float) -> list[int]:
    """Frame numbers to record. Frame n runs at time n / fps."""
    times = [float(t) for t in args.times.split(",") if t.strip()]
    if args.every > 0:
        until = args.until if args.until > 0 else last_target_time + 1.0
        n = 0
        while n * args.every <= until + 1e-9:
            times.append(n * args.every)
            n += 1
    if not times:
        raise SystemExit("Give --times or --every")
    return sorted({round(t * args.fps) for t in times})


def run(args) -> None:
    from sonolus_play import PlayRuntime, Touch, read_level_data

    level = read_level_data(args.level)
    options = {}
    for item in args.option:
        name, _, value = item.partition("=")
        options[name] = float(value)
    runtime = PlayRuntime(args.build, level, aspect_ratio=args.aspect, options=options)
    touches = []
    script = json.loads(args.touches.read_text(encoding="utf-8")) if args.touches else []
    for t in script:
        touches.append(Touch(id=int(t["id"]), path=[tuple(map(float, p)) for p in t["path"]]))

    runtime.prepare()
    level_data = runtime.global_values(2001)
    entities = [
        {
            "index": e.index,
            "archetype": runtime.archetype_name(e),
            "name": e.name,
            "data": runtime.entity_fields(e, "data"),
            "shared": runtime.entity_fields(e, "shared"),
        }
        for e in runtime.entities
    ]

    last_target_time = max((e["data"].get("target_time", 0.0) for e in entities), default=0.0)
    frames = sample_frames(args, last_target_time)
    wanted = set(frames)
    records = []
    dt = 1 / args.fps
    for n in range(frames[-1] + 1):
        runtime.step(n * dt, dt, touches)
        if n not in wanted:
            continue
        stages = [
            {"index": e.index, "state": e.state, "shared": runtime.entity_fields(e, "shared")}
            for e in runtime.entities
            if runtime.archetype_name(e) == "Stage"
        ]
        record = {"frame": n, "time": n * dt, "levelMemory": runtime.global_values(2000), "stages": stages}
        if not args.no_draws:
            record["draws"] = runtime.draws
        records.append(record)
        print(f"frame {n} ({n * dt:.3f} s): {len(runtime.draws)} draws", file=sys.stderr)

    # After the last sampled frame: every scored entity's state and EntityInput (judgment, accuracy, bucket,
    # bucket value, haptic), which is what the scripted touches are checked by.
    inputs = [
        {"index": e.index, "state": e.state, "input": (e.input + [0.0] * 5)[:5]}
        for e in runtime.entities
        if e.from_level and runtime.archetypes[e.archetype_id].get("hasInput")
    ]
    upstream = json.loads((Path(__file__).parent / "upstream.json").read_text(encoding="utf-8"))
    result = {
        "upstream": upstream,
        "engineSha1": hashlib.sha1((args.build / "play.json").read_bytes()).hexdigest(),
        # Like engineSha1 (taken over play.json, not the gzip EnginePlay.bytes), levelSha1 is over the decompressed
        # level JSON, so it names the level content whatever gzip header or compression level the file carries.
        "levelSha1": hashlib.sha1(level_json_bytes(args.level)).hexdigest(),
        "fps": args.fps,
        "aspectRatio": args.aspect,
        "options": options,
        "levelData": level_data,
        "drawFormat": ["sprite", "x1", "y1", "x2", "y2", "x3", "y3", "x4", "y4", "z", "alpha"],
        "entities": entities,
        "frames": records,
        "touches": script,
        "inputs": inputs,
    }
    args.out.parent.mkdir(parents=True, exist_ok=True)
    text = json.dumps(rounded(result), separators=(",", ":")).encode("utf-8")
    # A .gz output is written with a fixed timestamp so regenerating identical data gives identical bytes.
    args.out.write_bytes(gzip.compress(text, mtime=0) if args.out.suffix == ".gz" else text)


def main() -> None:
    args = parse_args(sys.argv[1:])
    sys.path.insert(0, str(Path(__file__).parent))
    # Compiled callbacks nest deeply; the interpreter recurses once per node level.
    sys.setrecursionlimit(1_000_000)
    threading.stack_size(256 * 1024 * 1024 - 4096)
    error = []

    def target():
        try:
            run(args)
        except BaseException as e:  # noqa: BLE001 - re-raised on the main thread
            error.append(e)

    worker = threading.Thread(target=target)
    worker.start()
    worker.join()
    if error:
        raise error[0]


if __name__ == "__main__":
    main()
