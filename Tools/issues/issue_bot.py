#!/usr/bin/env python3
"""Checks 申请 Ranked and 段位特殊奖牌 issues and carries out approved Ranked requests.

Run by .github/workflows/issue-requests.yml; see CONTRIBUTING.md for the flow. Standard library only.

    issue_bot.py check               reply to the issue in $ISSUE_NUMBER with what was found
    issue_bot.py rank-add            add the approved level to the community Ranked list (no network
                                     writes; the workflow commits and opens the pull request)
    issue_bot.py dan-approved        reply with the row a maintainer pastes into DanSpecialPlates.cs

The link rules mirror SonolusServerAddress.TryParse and the auto-Ranked rules mirror
ChartRankCache.IsRankedLevel; keep them in step.
"""

import hashlib
import json
import math
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RANK_LIST = os.path.join(ROOT, "Assets", "Game", "Resources", "Ranked", "community-ranked.json")
API = os.environ.get("GITHUB_API_URL", "https://api.github.com")
REPO = os.environ.get("GITHUB_REPOSITORY", "")
TOKEN = os.environ.get("GITHUB_TOKEN", "")
USER_AGENT = "opensekai-atlas-issue-bot"
DAN_PREFIX = "OpenSekai-Dan/1"
MARKER = "<!-- issue-bot -->"
# The values a check found, kept in the bot's reply so that approval adds exactly what was reviewed.
RECORD = "<!-- issue-bot-record "
# Comments are the bot's only when the workflow's token wrote them, whatever their text says. The workflow
# names the account its token writes as; GITHUB_TOKEN writes as github-actions[bot].
BOT_LOGIN = os.environ.get("ISSUE_BOT_LOGIN") or "github-actions[bot]"


# ---------------------------------------------------------------- GitHub

def github(method, path, body=None):
    request = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode())
    request.add_header("Authorization", "Bearer " + TOKEN)
    request.add_header("Accept", "application/vnd.github+json")
    request.add_header("User-Agent", USER_AGENT)
    with urllib.request.urlopen(request, timeout=30) as response:
        text = response.read().decode()
        return json.loads(text) if text else None


def issue():
    return github("GET", f"/repos/{REPO}/issues/{os.environ['ISSUE_NUMBER']}")


def comments(number):
    """Every comment on the issue, page by page: a long discussion can push the bot's reply past the first."""
    found, page = [], 1
    while True:
        batch = github("GET", f"/repos/{REPO}/issues/{number}/comments?per_page=100&page={page}") or []
        found.extend(batch)
        if len(batch) < 100:
            return found
        page += 1


def bot_comments(number):
    """The bot's own replies: written by the workflow's token and starting with the marker. Anyone can
    post the marker, so the author decides (I13)."""
    return [c for c in comments(number)
            if (c.get("user") or {}).get("login") == BOT_LOGIN and (c.get("body") or "").startswith(MARKER)]


def reply(number, text, record=None):
    """Keeps one bot comment per issue up to date rather than adding one per edit. A record is kept at its end."""
    body = MARKER + "\n" + text
    if record is not None:
        # '>' only occurs inside JSON strings, so escaping it keeps the comment's HTML comment closed.
        body += "\n\n" + RECORD + json.dumps(record, ensure_ascii=True).replace(">", "\\u003e") + " -->"
    mine = bot_comments(number)
    if mine:
        github("PATCH", f"/repos/{REPO}/issues/comments/{mine[-1]['id']}", {"body": body})
    else:
        github("POST", f"/repos/{REPO}/issues/{number}/comments", {"body": body})


def set_label(number, name, present):
    try:
        if present:
            github("POST", f"/repos/{REPO}/issues/{number}/labels", {"labels": [name]})
        else:
            github("DELETE", f"/repos/{REPO}/issues/{number}/labels/{urllib.parse.quote(name)}")
    except urllib.error.HTTPError as error:
        if error.code != 404:
            raise


def fields(body):
    """The answers of an issue form: each '### Label' heading and the text under it."""
    answers = {}
    label = None
    lines = []
    for line in (body or "").splitlines():
        heading = re.match(r"^###\s+(.+?)\s*$", line)
        if heading:
            if label is not None:
                answers[label] = "\n".join(lines).strip()
            label, lines = heading.group(1), []
        elif label is not None:
            lines.append(line)
    if label is not None:
        answers[label] = "\n".join(lines).strip()
    return {key: ("" if value == "_No response_" else value) for key, value in answers.items()}


def reviewed(number):
    """The record of the bot's latest check on the issue, or None."""
    for comment in reversed(bot_comments(number)):
        match = re.search(re.escape(RECORD) + r"(\{.*\}) -->", comment.get("body") or "", re.S)
        if match:
            try:
                return json.loads(match.group(1))
            except (json.JSONDecodeError, RecursionError):
                return None
    return None


def digest(text):
    return hashlib.sha256((text or "").encode("utf-8")).hexdigest()


def unfence(text):
    match = re.search(r"```[^\n]*\n(.*?)\n?```", text, re.S)
    return match.group(1) if match else text


# ---------------------------------------------------------------- Sonolus

def parse_link(text):
    """(host, prefix, level name) as SonolusServerAddress.TryParse reads a level link; raises ValueError."""
    text = (text or "").strip()
    if not text or len(text) > 2048:
        raise ValueError("链接为空或过长")
    rest = text
    if "://" in text:
        scheme, rest = text.split("://", 1)
        if scheme.lower() not in ("https", "sonolus"):
            raise ValueError("只支持 https:// 或 sonolus:// 链接")
    rest = re.split(r"[?#]", rest, 1)[0]
    host, _, path = rest.partition("/")
    host = host.lower()
    segments = [s for s in path.split("/") if s]
    if host == "open.sonolus.com" and segments:
        host = segments.pop(0).lower()
    if not re.fullmatch(r"[a-z0-9.-]+(:[0-9]{1,5})?", host) or "." not in host:
        raise ValueError("服务器地址无效")
    if len(segments) < 2 or segments[-2] != "levels":
        raise ValueError("这不是一张谱面的链接（应当以 /levels/谱面名 结尾）")
    name = urllib.parse.unquote(segments[-1])
    segments = segments[:-2]
    if segments and segments[-1] == "sonolus":
        segments.pop()
    if any(s in (".", "..") for s in segments) or name in ("", ".", ".."):
        raise ValueError("链接无效")
    return host, "".join("/" + s for s in segments), name


def level_page(host, prefix, name):
    return f"https://{host}{prefix}/levels/{urllib.parse.quote(name, safe='')}"


def read_level(host, prefix, name):
    url = f"https://{host}{prefix}/sonolus/levels/{urllib.parse.quote(name, safe='')}"
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Accept": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        details = json.loads(response.read().decode())
    item = details.get("item") if isinstance(details, dict) else None
    if not isinstance(item, dict) or item.get("name") != name:
        raise ValueError("服务器返回的谱面详情无效")
    return item


def already_ranked(host, prefix, item):
    bare = host.removesuffix(":443")
    if bare in ("sonolus.sbuga.com", "sonolus.sekai.best"):
        return bare + " 上的谱面已经全部是 Ranked"
    if bare == "untitledcharts.com" and prefix == "" and any(
            isinstance(tag, dict) and tag.get("icon") == "trophy" and str(tag.get("title") or "").lower() in ("", "staff pick")
            for tag in (item.get("tags") if isinstance(item.get("tags"), list) else [])):
        return "这张谱面带有 Staff Pick 标签，已经是 Ranked"
    return None


def one_line(text):
    """A server-supplied text as one short line, safe for a commit message and a step output."""
    return re.sub(r"[\x00-\x1f\x7f  ]+", " ", str(text or "")).strip()[:80]


def markdown(text):
    """A one-line text shown literally in a comment: no formatting, links, HTML or @mentions."""
    escaped = re.sub(r"([\\`*_\[\]()<>#|~!])", r"\\\1", one_line(text))
    return escaped.replace("@", "@​")


# Sonolus serves SHA-1 hex; allow other plain hashes, but nothing a JSON reader or a comment could trip on.
HASH_PATTERN = re.compile(r"[0-9A-Za-z]{8,128}")
MAX_RATING = 1000


def valid_rating(value):
    # An int is compared as it is: one too large for a float would raise in isfinite (R-H-g1).
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return False
    if isinstance(value, int):
        return 0 < value <= MAX_RATING
    return math.isfinite(value) and 0 < round_half_even(value) <= MAX_RATING


def round_half_even(value):
    return int(round(float(value)))  # Python rounds half to even, as C#'s Math.Round does


def load_list():
    with open(RANK_LIST, encoding="utf-8") as file:
        return json.load(file)


def listed(data, host, prefix, name):
    for entry in data.get("levels", []):
        try:
            if parse_link(entry.get("link")) == (host, prefix, name):
                return entry
        except ValueError:
            continue
    return None


# ---------------------------------------------------------------- Ranked

def inspect_rank(answers):
    """(entry or None, message lines) for a 申请 Ranked issue."""
    try:
        host, prefix, name = parse_link(answers.get("谱面链接", ""))
    except ValueError as error:
        return None, [f"❌ 谱面链接无法识别：{error}。请编辑 issue，填入谱面在 Sonolus 服务器上的链接。"]
    try:
        item = read_level(host, prefix, name)
    except (urllib.error.URLError, ValueError, json.JSONDecodeError, TimeoutError, RecursionError) as error:
        return None, [f"❌ 无法从 `{host}{prefix}` 读取这张谱面（{error}）。请确认链接可以公开访问。"]
    rating = item.get("rating")
    data = item.get("data")
    data_hash = data.get("hash") if isinstance(data, dict) else None
    # The title goes into the list, a commit message and a step output; the level name falls back
    # through the same cleaning (H-g2).
    title = one_line(item.get("title")) or one_line(name)
    lines = [f"**{markdown(title)}**（作者：{markdown(item.get('author')) or '未知'}）", "",
             f"- 服务器：{markdown(host + prefix)}", f"- 谱面名：{markdown(name)}",
             f"- 等级：{markdown(rating)}", f"- 谱面文件哈希：{markdown(data_hash)}", ""]
    reason = already_ranked(host, prefix, item)
    if reason:
        return None, lines + [f"ℹ️ {reason}。"]
    # Whatever is written must read back in CommunityRanks.Parse: an int rating and a plain string hash (H-g1).
    if not valid_rating(rating):
        return None, lines + [f"❌ 服务器没有给出有效的等级（1–{MAX_RATING}），无法收录。"]
    if not isinstance(data_hash, str) or not HASH_PATTERN.fullmatch(data_hash):
        return None, lines + ["❌ 服务器没有给出有效的谱面文件哈希，无法收录。"]
    known = listed(load_list(), host, prefix, name)
    if known and (known.get("dataHash") or "").lower() == data_hash.lower() and known.get("rating") == round_half_even(rating):
        return None, lines + [f"ℹ️ 这张谱面已经在收录名单里（#{known.get('issue')}）。"]
    entry = {"link": level_page(host, prefix, name), "title": title, "rating": round_half_even(rating), "dataHash": data_hash,
             "issue": int(os.environ["ISSUE_NUMBER"])}
    note = "（会替换名单里的旧版本）" if known else ""
    return entry, lines + [f"✅ 信息完整，等待维护者审核{note}。审核通过后会自动开一个 PR，把它加入收录名单，下一个版本起生效。"]


def check_rank(item):
    entry, lines = inspect_rank(fields(item["body"]))
    info = entry is None and any(line.startswith("ℹ️") for line in lines)
    # Each change to what would be added counts, so a reviewer and the pull request can see an edit
    # that landed after they last looked.
    previous = reviewed(item["number"])
    revision = previous.get("revision", 1) if isinstance(previous, dict) and isinstance(previous.get("revision"), int) else 0
    if not isinstance(previous, dict) or previous.get("entry") != entry:
        revision += 1
    if revision > 1:
        lines = lines + [f"🔁 这是第 {revision} 版申请内容：和上次检查的结果不同，请按这一版审核。"]
    record = {"body": digest(item.get("body")), "entry": entry, "info": info, "lines": lines, "revision": revision}
    reply(item["number"], "\n".join(lines), record)
    set_label(item["number"], "needs-info", entry is None and not info)


def output(**values):
    with open(os.environ.get("GITHUB_OUTPUT", os.devnull), "a", encoding="utf-8") as out:
        for key, value in values.items():
            out.write(f"{key}={one_line(value)}\n")


def valid_entry(entry):
    """An entry from a record: what inspect_rank writes, checked again since the record sits in a comment."""
    try:
        parse_link(entry.get("link"))
    except (ValueError, AttributeError):
        return False
    return isinstance(entry.get("title"), str) and isinstance(entry.get("rating"), int) and valid_rating(entry["rating"]) \
        and isinstance(entry.get("dataHash"), str) and HASH_PATTERN.fullmatch(entry["dataHash"]) is not None \
        and entry.get("issue") == int(os.environ["ISSUE_NUMBER"])


def rank_add():
    """Adds what the bot's last check found and the maintainer reviewed: the issue and the server are not
    read again, and an issue edited since that check is refused (I12)."""
    item = issue()
    number = item["number"]
    record = reviewed(number)
    if not isinstance(record, dict):
        reply(number, "审核通过，但找不到 bot 对这个申请的检查结果。请编辑一下 issue 让 bot 重新检查，再重新加上 approved 标签。")
        output(changed="false")
        sys.exit(1)
    lines = record.get("lines") if isinstance(record.get("lines"), list) else []
    if record.get("body") != digest(item.get("body")):
        reply(number, "\n".join(["⚠️ issue 在 bot 上次检查之后改过，名单没有改动。请编辑一下 issue 让 bot 按现在的内容"
                                 "重新检查，审核后再加 approved 标签。以下是上次检查的结果：", ""] + lines), record)
        set_label(number, "approved", False)
        output(changed="false")
        sys.exit(1)
    entry = record.get("entry")
    if entry is None:
        info = record.get("info") is True
        reply(number, "\n".join([("审核通过，不需要改动名单：" if info else "审核通过，但现在无法加入名单："), ""] + lines), record)
        output(changed="false")
        sys.exit(0 if info else 1)
    if not isinstance(entry, dict) or not valid_entry(entry):
        reply(number, "审核通过，但 bot 的检查记录无效，名单没有改动。请编辑一下 issue 让 bot 重新检查。")
        output(changed="false")
        sys.exit(1)
    data = load_list()
    host, prefix, name = parse_link(entry["link"])
    data["levels"] = [e for e in data.get("levels", []) if listed({"levels": [e]}, host, prefix, name) is None] + [entry]
    with open(RANK_LIST, "w", encoding="utf-8", newline="\n") as file:
        json.dump(data, file, ensure_ascii=False, indent=2)
        file.write("\n")
    revision = record.get("revision") if isinstance(record.get("revision"), int) else 1
    output(changed="true", title=entry["title"], rating=entry["rating"], hash=entry["dataHash"], link=entry["link"],
           revision=revision)


# ---------------------------------------------------------------- 段位特殊奖牌

def inspect_dan(answers):
    """(share text or None, code, message lines) for a 段位特殊奖牌 issue."""
    share = unfence(answers.get("段位分享文本", "")).strip()
    code = answers.get("识别码", "").strip().upper()
    first, _, body = share.partition("\n")
    problems = []
    course = None
    if first.strip() != DAN_PREFIX:
        problems.append(f"分享文本应当以 `{DAN_PREFIX}` 开头，请在段位页点「分享」重新复制整段文本")
    else:
        try:
            course = json.loads(body)
        except (json.JSONDecodeError, RecursionError) as error:
            reason = error.msg if isinstance(error, json.JSONDecodeError) else "嵌套过深"
            problems.append(f"分享文本不完整或被改动过（{reason}），请重新复制整段文本")
        else:
            # Valid JSON need not be an object: null, a list or a number is a damaged share, not a crash (R-H-g1).
            if not isinstance(course, dict):
                problems.append("分享文本不完整或被改动过，请重新复制整段文本")
                course = None
    if course is not None and (not isinstance(course.get("songs"), list) or len(course["songs"]) < 2):
        problems.append("段位至少需要两首曲目")
    if not re.fullmatch(r"[0-9A-F]{6}", code):
        problems.append("识别码应当是 6 位，由数字和 A–F 组成，在曲间休息页或段位结算页可以看到")
    if problems:
        return None, code, ["❌ " + p for p in problems]
    style = course.get("style") if isinstance(course.get("style"), dict) else {}
    lines = [f"**{style.get('label', '？')}**", "", f"- 曲目：{len(course['songs'])} 首", f"- 初始生命：{course.get('initialLife')}",
             f"- 识别码：`{code}`", "",
             "✅ 格式正确，等待维护者审核。维护者会核对分享文本与识别码是否对应；获批后奖牌需要专门绘制，下一个版本起生效。"]
    return share, code, lines


def check_dan(item):
    share, _, lines = inspect_dan(fields(item["body"]))
    reply(item["number"], "\n".join(lines))
    set_label(item["number"], "needs-info", share is None)


def dan_approved():
    item = issue()
    share, code, lines = inspect_dan(fields(item["body"]))
    if share is None:
        reply(item["number"], "\n".join(["审核通过，但申请内容还有问题：", ""] + lines))
        sys.exit(1)
    verbatim = share.replace('"', '""')
    row = f'new Entry("NAME", {item["number"]}, "{code}", @"{verbatim}", () => new SpecialPlateArt.NameDanArt()),'
    reply(item["number"], "\n".join([
        "✅ 已获批，等待绘制奖牌。", "",
        "维护者：在 `Assets/Game/Runtime/OpenSekai/App/UI/Medals/SpecialPlateArt.Dan{Name}.cs` 画好奖牌，"
        "再把下面这行加进 `DanSpecialPlates.cs` 的 `_granted`（把 NAME 换成奖牌名）。`DanSpecialPlatesTests` 会核对识别码。", "",
        "```csharp", row, "```"]))


# ---------------------------------------------------------------- entry

def main():
    command = sys.argv[1] if len(sys.argv) > 1 else ""
    if command == "check":
        item = issue()
        labels = {label["name"] for label in item.get("labels", [])}
        if "rank-request" in labels:
            check_rank(item)
        elif "dan-plate" in labels:
            check_dan(item)
    elif command == "rank-add":
        rank_add()
    elif command == "dan-approved":
        dan_approved()
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main()
