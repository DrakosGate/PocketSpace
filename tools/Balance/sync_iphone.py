#!/usr/bin/env python3
"""Read only Pocket Space playtest exports from a paired iPhone. Requires Xcode and Python 3.10+."""
import argparse
import json
import os
import re
import subprocess
import sys
import tempfile
from collections import Counter
from datetime import datetime
from pathlib import Path

from report import decision_rows


ROOT = Path(__file__).resolve().parent / "bin/track"
REMOTE = "Documents/Playtests"
FINAL = re.compile(r"player-([0-9]+)\.jsonl")
PARTIAL = re.compile(r"partial-([0-9]+)-([0-9a-f]{32})\.json")


def device_call(device, *args):
    command = ["xcrun", "devicectl", "device", *args, "--device", device, "--domain-type",
               "appDataContainer", "--domain-identifier", "nz.drake.pocketspace", "--quiet"]
    result = subprocess.run(command, capture_output=True, text=True, timeout=30)
    if result.returncode:
        error = result.stderr.strip() or result.stdout.strip() or "Check pairing and the playtest installation."
        raise RuntimeError(error[:400])
    return result.stdout


def records(path, match, partial):
    lines = path.read_bytes().splitlines()
    if not lines or (partial and len(lines) != 1):
        raise ValueError(f"Unexpected number of records in {path.name}")
    for line in lines:
        data = json.loads(line)
        r = data["Round"]
        valid = (data["Source"] == "partial" and r["Outcome"] == "Partial" and r["RunId"] == match[2]
                 if partial else data["Source"] == "player" and r["Outcome"] in ("Died", "ReturnedEarly", "Survived"))
        if not valid or r["Schema"] != 1 or not data["AppBuild"].endswith(f"({match[1]})"):
            raise ValueError(f"Unexpected playtest data in {path.name}")
        yield r


def sync(device, root=ROOT):
    listing = json.loads(device_call(device, "info", "files", "--subdirectory", REMOTE,
                                     "--no-recurse", "--json-output", "-"))
    if listing["info"]["outcome"] != "success":
        raise RuntimeError("Could not list playtests on the iPhone.")
    files = []
    for entry in listing["result"]["files"]:
        name = entry["relativePath"]
        match = FINAL.fullmatch(name) or PARTIAL.fullmatch(name)
        if not match or entry["resources"]["isSymbolicLink"] or entry["resources"]["isDirectory"]:
            continue
        meta = entry["metadata"]
        modified = datetime.fromisoformat(meta["lastModDate"].replace("Z", "+00:00"))
        files.append((modified, name, meta["size"], match))

    finished = set()
    seen_partials = set()
    latest = {}
    copies = transferred = new_rounds = total = partials = updated = 0
    # Import finals first in case a crash left a checkpoint alongside its result.
    for modified, name, size, match in sorted(files, key=lambda f: (f[3].re == PARTIAL, -f[0].timestamp(), f[1])):
        partial = match.re == PARTIAL
        if partial and (match[2] in finished or match[2] in seen_partials):
            continue
        target = root / ("partials" if partial else "logs") / name
        target.parent.mkdir(parents=True, exist_ok=True)
        # Mirror the remote modification date on verified copies. No index or extra phone call.
        stamp = round(modified.timestamp() * 1000) * 1_000_000
        if target.is_symlink():
            raise ValueError(f"Refusing local symlink {name}")
        stat = target.stat() if target.exists() else None
        changed = not stat or (stat.st_size, stat.st_mtime_ns) != (size, stamp)
        if changed:
            with tempfile.TemporaryDirectory(dir=target.parent) as temp:
                incoming = Path(temp) / name
                device_call(device, "copy", "from", "--source", f"{REMOTE}/{name}", "--destination", str(incoming))
                if incoming.stat().st_size != size:
                    raise ValueError(f"{name} changed during transfer. Sync again.")
                rounds = list(records(incoming, match, partial))
                if not partial:
                    old = target.read_bytes() if stat else b""
                    if not incoming.read_bytes().startswith(old):
                        raise ValueError(f"{name} diverged from the local export. Kept the local file.")
                    new_rounds += len(rounds) - len(old.splitlines())
                else:
                    updated += 1
                os.utime(incoming, ns=(stamp, stamp))
                incoming.replace(target)
            copies += 1
            transferred += size
        else:
            rounds = list(records(target, match, partial))
        if partial:
            seen_partials.add(match[2])
            partials += 1
        else:
            total += len(rounds)
            finished.update(r["RunId"] for r in rounds if r.get("RunId"))
        latest.setdefault(partial, (modified, name, rounds[-1]))
    print(f"Synced {copies} files ({transferred} bytes). Finished {total} (+{new_rounds}). "
          f"Partial {partials} ({updated} updated).")
    return sorted(latest.values(), reverse=True)


def show(latest, choices):
    for modified, name, r in latest:
        when = modified.astimezone().strftime("%Y-%m-%d %H:%M:%S")
        outcome = r["Outcome"]
        if r.get("MissingOpening"):
            outcome += f" from {r['Start']:.1f}s, {r.get('EndOutcome') or 'in progress'} at"
        print(f"{when} {name}  {outcome} {r.get('Start', 0) + r['Seconds']:.1f}s  seed {r['Seed']}  "
              f"{r['Ship']} {r['Sector']} L{r['Level']}  {len(r['Decisions'])} hands")
    if choices and latest:
        r = latest[0][2]
        print("Latest loadout", " ".join(r["Build"]))
        rows = list(decision_rows(r))
        for action in ("Picked", "Passed", "Only", "Rerolled"):
            counts = Counter(e["Item"] for e in rows if e["Action"] == action)
            if counts:
                print(action, ", ".join(f"{k} ×{v}" for k, v in counts.most_common()))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--device", required=True, help="Paired iPhone name or UDID")
    parser.add_argument("--choices", action="store_true", help="Summarize item choices for the latest attempt")
    args = parser.parse_args()
    try:
        show(sync(args.device), args.choices)
    except subprocess.TimeoutExpired:
        sys.exit("Sync timed out. Check that the paired iPhone is reachable.")
    except (OSError, RuntimeError, ValueError, KeyError, TypeError, AttributeError, IndexError) as error:
        sys.exit(f"Sync incomplete. {error}")
