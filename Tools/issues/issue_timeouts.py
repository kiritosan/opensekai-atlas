#!/usr/bin/env python3
"""Closes issues that have waited too long for the reporter, and reopens them when the reporter answers.

Run by .github/workflows/issue-timeouts.yml; see CONTRIBUTING.md for the flow. Standard library only.

    issue_timeouts.py sweep      once a day: remind, warn and close issues by how long their waiting label has stood
    issue_timeouts.py comment    on a new comment: the reporter's answer ends the wait or reopens a closed issue

Two waiting labels, two clocks (the clock is the time the label was last added, not the issue's last activity):

    awaiting-verification   a fix is out, the reporter has been asked to check
                            day 7 remind, day 14 warn, day 21 close as completed + `unverified`
    needs-info              nothing can be done without more information
                            day 7 remind, day 14 close as not planned + `insufficient-information`

A timeout close is not a confirmed fix: `unverified` says the fix was never checked. Issues with `no-auto-close`
(data loss, security, severe crashes) are never touched. DRY_RUN=1 only prints the writes it would make.

Rate limits (403/429), server errors and dropped connections are retried a few times. An issue that still fails is
skipped and the sweep goes on; it exits 1 at the end, so the workflow shows the failure and tomorrow's run retries.
"""

import datetime
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

API = os.environ.get("GITHUB_API_URL", "https://api.github.com")
REPO = os.environ.get("GITHUB_REPOSITORY", "")
TOKEN = os.environ.get("GITHUB_TOKEN", "")
# Same convention as issue_bot.py: comments are the bot's only when this account wrote them.
BOT_LOGIN = os.environ.get("ISSUE_BOT_LOGIN") or "github-actions[bot]"
DRY_RUN = bool(os.environ.get("DRY_RUN"))
USER_AGENT = "opensekai-atlas-issue-timeouts"

DAY = 24 * 3600
# The sweep runs once a day and cron starts late, so "7 days after the warning" is judged with half a day to spare.
GRACE = 12 * 3600
MARKER = "<!-- issue-timeout "
EXEMPT = "no-auto-close"
# Issues the issue-requests bot manages: it adds and removes needs-info itself when the issue is edited, so a
# comment says nothing about whether the missing information was supplied.
BOT_MANAGED = ("rank-request", "dan-plate")

LABELS = {
    "awaiting-verification": ("FBCA04", "已尝试修复，等反馈者验证"),
    "verified": ("2DA44E", "反馈者已确认修复"),
    "unverified": ("C5DEF5", "已尝试修复，但超时未获验证"),
    "insufficient-information": ("CFD3D7", "信息不足，超时关闭"),
    EXEMPT: ("B60205", "不适用超时自动关闭（数据丢失、安全、严重崩溃等）"),
}

WAITING = {
    "awaiting-verification": {
        "close_label": "unverified",
        "reason": "completed",
        "stages": [
            (7, "remind",
             "👋 修复发布一段时间了，想确认一下问题还在不在？请用最新版本试一下，在这里回复结果就行，"
             "无论是已解决还是仍然存在。"),
            (14, "warn",
             "还没有收到验证结果。7 天内仍无回复的话，这个 issue 会被关闭，并标记为 `unverified`"
             "（已尝试修复，但未获验证）。关闭之后问题依然存在的话，直接回复就会重新打开。"),
            (21, "close",
             "21 天没有收到验证结果，先关闭这个 issue。\n\n这不代表修复已经得到确认，所以标记为 `unverified`。"
             "如果问题依然存在，直接在这里回复，会自动重新打开。"),
        ],
    },
    "needs-info": {
        "close_label": "insufficient-information",
        "reason": "not_planned",
        "stages": [
            (7, "remind",
             "👋 还在等待补充信息。没有这些信息无法继续处理，请按上面的提示补充；"
             "申请类的 issue 请直接编辑正文，机器人会重新检查。"),
            (14, "close",
             "14 天没有收到补充信息，先关闭这个 issue（未解决，标记 `insufficient-information`）。"
             "补充信息后在这里回复，会自动重新打开。"),
        ],
    },
}


# ---------------------------------------------------------------- GitHub

# A sweep writes a dozen comments, labels and closes in a row, which GitHub's secondary rate limit answers with 403
# or 429. Those, server errors and dropped connections are retried; GitHub asks for at least a minute's wait on a
# secondary limit when it gives no Retry-After. A wait longer than MAX_WAIT (a primary limit resetting in most of an
# hour) is not sat out: the request fails, the sweep records it and tomorrow's run picks the issue up again.
MAX_ATTEMPTS = 5
FIRST_BACKOFF = 60
MAX_WAIT = 600
sleep = time.sleep  # replaced in tests


def retry_delay(error, attempt, now=None):
    """Seconds to wait before retrying a failed request, or None when it is not worth retrying."""
    if isinstance(error, urllib.error.HTTPError):
        headers = error.headers or {}
        retry_after = headers.get("Retry-After")
        remaining = headers.get("x-ratelimit-remaining")
        reset = headers.get("x-ratelimit-reset")
        if error.code == 403 and retry_after is None and remaining != "0" and not getattr(error, "rate_limited", False):
            return None  # a plain permission error
        if error.code not in (403, 429) and error.code < 500:
            return None
        if retry_after is not None and retry_after.strip().isdigit():
            return int(retry_after)
        if remaining == "0" and reset is not None and reset.strip().isdigit():
            current = time.time() if now is None else now
            return max(1, int(reset) - int(current) + 1)
    elif not isinstance(error, (urllib.error.URLError, TimeoutError, ConnectionError)):
        return None
    return FIRST_BACKOFF * 2 ** attempt


def github(method, path, body=None):
    if DRY_RUN and method != "GET":
        print(f"[dry-run] {method} {path} {json.dumps(body, ensure_ascii=False) if body else ''}")
        return None
    for attempt in range(MAX_ATTEMPTS):
        request = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode())
        request.add_header("Authorization", "Bearer " + TOKEN)
        request.add_header("Accept", "application/vnd.github+json")
        request.add_header("User-Agent", USER_AGENT)
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                text = response.read().decode()
                return json.loads(text) if text else None
        except (urllib.error.URLError, TimeoutError, ConnectionError) as error:
            if isinstance(error, urllib.error.HTTPError) and error.code == 403:
                # A secondary limit can come back as a bare 403 whose body names it.
                try:
                    error.rate_limited = "rate limit" in error.read().decode(errors="replace").lower()
                except OSError:
                    error.rate_limited = False
            delay = retry_delay(error, attempt)
            if delay is None or attempt == MAX_ATTEMPTS - 1 or delay > MAX_WAIT:
                raise
            print(f"{method} {path}: {error}; retrying in {delay} s", file=sys.stderr)
            sleep(delay)
    raise AssertionError("unreachable")


def pages(path):
    """Every item of a list endpoint, page by page."""
    joiner = "&" if "?" in path else "?"
    found, page = [], 1
    while True:
        batch = github("GET", f"{path}{joiner}per_page=100&page={page}") or []
        found.extend(batch)
        if len(batch) < 100:
            return found
        page += 1


def parse_time(text):
    return datetime.datetime.strptime(text, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=datetime.timezone.utc)


def label_names(item):
    return {label["name"] for label in item.get("labels", [])}


def comment(number, text):
    github("POST", f"/repos/{REPO}/issues/{number}/comments", {"body": text})


def add_label(number, name):
    github("POST", f"/repos/{REPO}/issues/{number}/labels", {"labels": [name]})


def remove_label(number, name):
    try:
        github("DELETE", f"/repos/{REPO}/issues/{number}/labels/{urllib.parse.quote(name)}")
    except urllib.error.HTTPError as error:
        if error.code != 404:
            raise


def ensure_labels():
    for name, (color, description) in LABELS.items():
        try:
            github("POST", f"/repos/{REPO}/labels", {"name": name, "color": color, "description": description})
        except urllib.error.HTTPError as error:
            if error.code != 422:  # 422: it exists already
                raise


# ---------------------------------------------------------------- sweep

def labeled_at(number, label):
    """When the label was last added: the clock restarts if it is removed and added again."""
    events = [event for event in pages(f"/repos/{REPO}/issues/{number}/events")
              if event.get("event") == "labeled" and (event.get("label") or {}).get("name") == label]
    return parse_time(events[-1]["created_at"]) if events else None


def sent_stages(number):
    """The reminders this tool already wrote on the issue: marker -> when. Anyone can type a marker, so the
    author decides."""
    return {c["body"].split("\n", 1)[0]: parse_time(c["created_at"])
            for c in pages(f"/repos/{REPO}/issues/{number}/comments")
            if (c.get("user") or {}).get("login") == BOT_LOGIN and (c.get("body") or "").startswith(MARKER)}


def close(number, label, spec, text, marker, sent):
    # A run that commented but then failed to label or close the issue left the close comment behind; the next run
    # finishes the close without saying it twice. Labelling and closing again are harmless.
    if marker in sent:
        print(f"#{number}: close comment already posted, finishing the close")
    else:
        comment(number, marker + "\n" + text)
    add_label(number, spec["close_label"])
    remove_label(number, label)
    github("PATCH", f"/repos/{REPO}/issues/{number}", {"state": "closed", "state_reason": spec["reason"]})


def sweep_issue(item, label, spec, now):
    number = item["number"]
    since = labeled_at(number, label)
    if since is None:
        print(f"#{number}: no '{label}' event found, left alone")
        return
    age = (now - since).total_seconds()
    sent = sent_stages(number)
    previous_days, previous_at = 0, None
    for days, key, text in spec["stages"]:
        if age < days * DAY:
            return
        marker = f"{MARKER}{label} {key} {since.strftime('%Y-%m-%dT%H:%M:%SZ')} -->"
        if key == "close":
            # Closing follows a reminder that was really sent, and only once it has had its full notice.
            if previous_at is not None and (now - previous_at).total_seconds() < (days - previous_days) * DAY - GRACE:
                return
            print(f"#{number}: closing ({label}, {age / DAY:.0f} days)")
            close(number, label, spec, text, marker, sent)
            return
        if marker in sent:
            previous_days, previous_at = days, sent[marker]
            continue
        print(f"#{number}: {key} ({label}, {age / DAY:.0f} days)")
        comment(number, marker + "\n" + text)
        return


def sweep():
    """Handles every waiting issue; one that fails is reported and the rest still run. Returns the failures."""
    now = datetime.datetime.now(datetime.timezone.utc)
    failures = []
    try:
        ensure_labels()
    except (urllib.error.URLError, TimeoutError, ConnectionError) as error:
        failures.append(f"labels: {error}")
        print(f"creating labels failed: {error}", file=sys.stderr)
    for label, spec in WAITING.items():
        try:
            items = pages(f"/repos/{REPO}/issues?state=open&labels={urllib.parse.quote(label)}")
        except (urllib.error.URLError, TimeoutError, ConnectionError) as error:
            failures.append(f"listing {label}: {error}")
            print(f"listing '{label}' issues failed: {error}", file=sys.stderr)
            continue
        for item in items:
            if "pull_request" in item or EXEMPT in label_names(item):
                continue
            try:
                sweep_issue(item, label, spec, now)
            except (urllib.error.URLError, TimeoutError, ConnectionError, KeyError, ValueError) as error:
                failures.append(f"#{item['number']} ({label}): {error}")
                print(f"#{item['number']}: failed, left for the next run: {error}", file=sys.stderr)
    if failures:
        print(f"{len(failures)} failure(s):\n  " + "\n  ".join(failures), file=sys.stderr)
    return failures


# ---------------------------------------------------------------- the reporter answers

def on_comment(event):
    item, answer = event["issue"], event["comment"]
    if "pull_request" in item or answer["user"]["type"] == "Bot" or answer["user"]["login"] != item["user"]["login"]:
        return
    number, names = item["number"], label_names(item)
    if item["state"] == "open":
        # The answer ends the wait: the issue is the maintainer's to look at again.
        for label in WAITING:
            if label in names and not (label == "needs-info" and names & set(BOT_MANAGED)):
                print(f"#{number}: reporter answered, removing {label}")
                remove_label(number, label)
        return
    for label, spec in WAITING.items():
        if spec["close_label"] in names:
            print(f"#{number}: reporter answered a closed issue, reopening")
            comment(number, "收到回复，已重新打开这个 issue。")
            remove_label(number, spec["close_label"])
            github("PATCH", f"/repos/{REPO}/issues/{number}", {"state": "open", "state_reason": "reopened"})
            return


def main(argv):
    if len(argv) != 2 or argv[1] not in ("sweep", "comment"):
        print(__doc__)
        return 2
    if argv[1] == "sweep":
        # The workflow goes red when anything failed, after every other issue has been handled.
        return 1 if sweep() else 0
    else:
        with open(os.environ["GITHUB_EVENT_PATH"], encoding="utf-8") as handle:
            on_comment(json.load(handle))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
