"""Summarize companion events from one exported live log without copying other log lines."""
import argparse
from collections import Counter
from pathlib import Path
import re

EVENT = re.compile(r"\[CompanionReport\] ms=(-?\d+) stage=(\d+) cue=([\w.]+) status=([\w-]+) clip=([a-fA-F0-9-]+) mode=(\w+)")
STATUS = {"started": "已启动", "failed": "启动失败", "no-match": "无匹配或加载失败",
          "unavailable": "未准备", "inactive": "暂停或结束", "cooldown": "冷却中",
          "busy": "语音占用", "hidden": "伙伴隐藏", "disabled": "语音关闭",
          "model": "模型", "hidden": "未显示"}


def report(lines):
    rows = []
    counts = Counter()
    for line in lines:
        match = EVENT.search(line)
        if not match:
            continue
        ms, stage, cue, status, clip, mode = match.groups()
        label = STATUS.get(status, status)
        if cue.startswith("crew."):
            counts[label] += 1
        rows.append(f"| {int(ms)/1000:.3f} | {stage} | {mode} | {cue} | {label} | {clip} |")
    if not rows:
        raise ValueError("未发现伙伴记录，请检查游戏版本、测试模式与日志范围")
    totals = "，".join(f"{key} {value} 次" for key, value in counts.items()) or "无局内语音请求"
    return "\n".join(["# 伙伴演出报告", "", totals, "", "| 秒 | 阶段 | 模式 | 事件 | 状态 | 录音哈希前缀 |",
                      "| ---: | ---: | --- | --- | --- | --- |", *rows, ""])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if args.output.resolve() == args.log.resolve():
        parser.error("请指定不同的输出文件")
    with args.log.open(encoding="utf-8-sig", errors="replace") as stream:
        result = report(stream)
    args.output.write_text(result, encoding="utf-8")
