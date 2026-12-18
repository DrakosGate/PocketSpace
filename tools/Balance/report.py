#!/usr/bin/env python3
"""Stream local JSONL. Reports are deliberately restricted to one build and one source at a time."""
import argparse
import csv
import json
from collections import Counter, defaultdict
from pathlib import Path
from statistics import fmean, stdev

FIELDS = ("Suite", "Ship", "Sector", "Pilot", "Policy", "Workshop", "Weapon", "Branch", "Level", "Support")
EFFECTS = ("DPS", "Bank", "XP", "Ore", "Survival", "Win", "Seconds", "Breaks", "EndLevel")


def describe(r):
    direct = [v for k, v in r["Sources"].items() if k not in ("volatile", "ram")]
    def total(k):
        return sum(v[k] for v in direct)
    damage, waste = total("Damage"), total("Overkill")
    survived = r["Outcome"] == "Survived"
    def support(key, field="Damage"):
        return r["Sources"].get(key, {}).get(field, 0)
    return dict(
        Seconds=r["Seconds"], Survival=100 * survived, Win=100 * (survived and r["BossCrackedAt"] is not None),
        Crack=100 * (r["BossCrackedAt"] is not None), CrackAt=r["BossCrackedAt"],
        EndLevel=r["Level"], Breaks=r["Broken"], Bank=sum(r["Banked"]), Ore=sum(r["Collected"]),
        XP=sum(v["Xp"] for v in r["Minutes"].values()), LivesLost=sum(i["Lost"] == "life" for i in r["Impacts"]),
        Blasts=sum(i["Cause"] == "blast" for i in r["Impacts"]), DPS=damage / max(r["Seconds"], 0.001),
        BossDamage=total("BossDamage"), Damage=damage, Waste=waste, Shots=total("Projectiles"),
        Contacts=total("Connected"), Misses=total("ExpiredUnhit"),
        AssistedHits=r.get("MarkedHits", 0),
        Pulls=support("magnet", "Activations"), PulledDamage=support("magnet"), BreachDamage=support("breach"),
        Echoes=support("damper", "Activations"), EchoDamage=support("damper"),
        Aftershocks=support("aftershock", "Activations"), AftershockDamage=support("aftershock"),
        Evolutions=sum(d["Pick"] is not None and d["Offered"][d["Pick"]].startswith("Evolution/") for d in r["Decisions"]),
    )


def summary(group, cases):
    values = list(cases.values())
    row = dict(zip(FIELDS, group), N=len(values))
    for field in values[0]:
        samples = [v[field] for v in values if v[field] is not None]
        row[field] = round(fmean(samples), 3) if samples else None
    for label, num, den in [("WastePct", "Waste", "Damage"), ("ContactPct", "Contacts", "Misses")]:
        n, m = (sum(v[k] for v in values) for k in (num, den))
        row[label] = round(n * 100 / (n + m), 2) if n + m else None
    return row


def contrasts(groups):
    # Same seeds and pilot. Report the policy change including runs where the priority never appeared.
    for group, runs in sorted(groups.items()):
        suite, ship, sector, pilot, policy, workshop, weapon, branch, level, support = group
        if suite == "draft" and policy not in ("random", "weapons"):
            ref = "aimed" if policy == "auto" else "weapons"
            control = (suite, ship, sector, pilot, ref, workshop, weapon, branch, level, support)
        elif suite in ("support", "build", "synergy") and support:
            control = ("arsenal" if suite == "support" and workshop == "fresh" else suite, *group[1:-1], "")
        else:
            continue
        if control not in groups:
            continue
        # Paired difference in differences for two supports, in addition to their combined effect.
        terms = [("delta", [(group, 1), (control, -1)])]
        if "+" in support:
            a, b = [(*group[:-1], part) for part in support.split("+")]
            if a in groups and b in groups:
                terms.append(("interaction", [(group, 1), (control, 1), (a, -1), (b, -1)]))
        for kind, terms_for_row in terms:
            seeds = sorted(set.intersection(*(set(groups[k]) for k, _ in terms_for_row)))
            if not seeds:
                continue
            result = dict(zip(FIELDS, group), Contrast=kind, N=len(seeds))
            for field in EFFECTS:
                differences = [sum(sign * groups[k][s][field] for k, sign in terms_for_row) for s in seeds]
                result[field] = round(fmean(differences), 3)
                result[field + "SE"] = round(stdev(differences) / len(seeds)**0.5, 3) if len(seeds) > 1 else None
            yield result


def write(path, rows):
    with path.open("w", newline="", encoding="utf-8") as file:
        writer = None
        for row in rows:
            if not writer:
                writer = csv.DictWriter(file, fieldnames=row)
                writer.writeheader()
            writer.writerow(row)


def observe_builds(builds, group, r):
    # Compare runs that all reached the same time. The next hand records the loadout BEFORE the next choice.
    if r["Start"] != 0 or r["Limit"] != 300:
        return
    for cutoff in (60, 120, 180, 240):
        if r["Seconds"] < cutoff:
            continue
        owned = next((d["Before"] for d in r["Decisions"] if d["Time"] >= cutoff), r["Build"])
        paths = [v.rsplit("/", 1)[0].rstrip("/") for v in owned]
        weapons = [k for k in paths if not k.startswith(("passive/", "mod/"))]
        supports = [k for k in paths if k.startswith(("passive/", "mod/"))]
        for weapon in weapons:
            for support in ["any", *supports]:
                bucket = builds[group, cutoff, weapon, support]
                bucket["N"] += 1
                bucket["Survived"] += r["Outcome"] == "Survived"
                bucket["Won"] += r["Outcome"] == "Survived" and r["BossCrackedAt"] is not None
                bucket["Banked"] += sum(r["Banked"])


def build_rows(builds):
    for (group, cutoff, weapon, support), stats in sorted(builds.items()):
        base = builds[group, cutoff, weapon, "any"]
        n = stats["N"]
        without = base["N"] - n
        yield dict(zip(FIELDS, group), At=cutoff, Owned=weapon, Alongside=support, N=n, Without=without,
                   Sparse=min(n, without) < 20, Survival=round(100 * stats["Survived"] / n, 2),
                   SurvivalWithout=round(100 * (base["Survived"] - stats["Survived"]) / without, 2) if without else None,
                   Wins=stats["Won"], Bank=round(stats["Banked"] / n, 2))


def read(paths, source, only_seed=None, rounds=None):
    version = None
    builds = defaultdict(Counter)
    groups, choices, minutes = defaultdict(dict), defaultdict(Counter), defaultdict(Counter)
    for path in paths:
        with path.open(encoding="utf-8") as file:
            for number, line in enumerate(file, 1):
                record = json.loads(line)
                if record["Source"] != source:
                    continue
                r = record["Round"]
                if r["Schema"] != 1:
                    raise ValueError(f"{path}:{number} unsupported schema")
                round_seed = r.get("Seed", record.get("Seed"))
                if "Trial" in record and round_seed != record["Seed"]:
                    raise ValueError(f"{path}:{number} trial and round seeds disagree")
                if only_seed is not None and round_seed != only_seed:
                    continue
                identity = r["Version"]
                if record.get("AppBuild"):
                    identity += " · " + record["AppBuild"]
                if version is None:
                    version = identity
                if identity != version:
                    raise ValueError("Separate logs by game version before comparing")
                if "Trial" in record:
                    group = tuple(record["Trial"][f] for f in FIELDS)
                    seed = record["Seed"]
                else:
                    # Never join users or expose an identifier. Keep control, viewport and progression separate.
                    control = f'{r["Controls"]} {"auto-fire" if r["AutoFire"] else "manual"} {r["Width"]}x{r["Height"]}'
                    upgrades = sum(r["Permanent"].values())
                    # Selected openings are a biased sample. Keep retries, separate from ordinary play.
                    policy = f"seed {round_seed}" if r.get("SeedSelected") else ""
                    group = (source, r["Ship"], r["Sector"], control, policy, f"{upgrades // 10 * 10}+ levels", "", "", 0, "")
                    seed = len(groups[group])
                if seed in groups[group]:
                    raise ValueError(f"{path}:{number} duplicate seed for {group}")
                result = describe(r)
                groups[group][seed] = result
                if rounds is not None and (source != "simulation" or group[0] == "match"):
                    rounds.append(dict(Source=source, Seed=round_seed, Selected=r.get("SeedSelected"),
                                       Ship=r["Ship"], Sector=r["Sector"], Policy=group[4], Controls=r["Controls"],
                                       AutoFire=r["AutoFire"], Width=r["Width"], Height=r["Height"],
                                       Build=" ".join(r["Build"]), Outcome=r["Outcome"], **result))
                if group[0] in ("player", "draft", "demo"):
                    observe_builds(builds, group, r)
                for minute, data in r["Minutes"].items():
                    minutes[group, int(minute)].update(data)
                for d in r["Decisions"]:
                    for i, offer in enumerate(d["Offered"]):
                        # Compare at the choice, never label earlier survival with later picks.
                        when = int(d["Time"] // 60)
                        build = "" if source == "simulation" else " ".join(sorted(d["Before"]))
                        counts = choices[group, when, build, offer]
                        action = "Picked" if i == d["Pick"] else "Passed"
                        counts[action] += 1
                        counts["Rerolled"] += d["Pick"] is None
                        counts[action + "Survived"] += r["Outcome"] == "Survived"
                        counts[action + "Won"] += result["Win"] > 0
    if not groups:
        raise ValueError("No rounds of the requested source")
    return version, groups, choices, minutes, builds


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("logs", type=Path, nargs="+")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--source", choices=["player", "simulation", "demo", "test"], required=True)
    parser.add_argument("--seed", type=int, help="Include only rounds played with this seed")
    args = parser.parse_args()
    rounds = []
    version, groups, choices, minutes, builds = read(args.logs, args.source, args.seed, rounds)
    args.out.mkdir(parents=True, exist_ok=True)
    rows = [summary(k, runs) for k, runs in sorted(groups.items())]
    pairs = list(contrasts(groups))
    write(args.out / "outcomes.csv", rows)
    if rounds:
        write(args.out / "rounds.csv", rounds)
    write(args.out / "effects.csv", pairs)
    write(args.out / "builds.csv", build_rows(builds))
    write(args.out / "minutes.csv", (dict(zip(FIELDS, k), Minute=m, **{f: round(v[f] / len(groups[k]), 3)
        for f in ("Damage", "Kills", "Ore", "Xp")}) for (k, m), v in sorted(minutes.items())))
    write(args.out / "choices.csv", (dict(zip(FIELDS, k), Minute=m, Before=b, Offer=o,
        Offered=v["Picked"] + v["Passed"], PickPct=round(100 * v["Picked"] / (v["Picked"] + v["Passed"]), 1),
        Sparse=min(v["Picked"], v["Passed"]) < 20, **{f: v[f] for f in (
            "Picked", "Passed", "Rerolled", "PickedSurvived", "PassedSurvived", "PickedWon", "PassedWon")})
        for (k, m, b, o), v in sorted(choices.items())))
    total = sum(r["N"] for r in rows)
    print(f"{version} · {args.source} · {total:,} rounds · {len(rows)} groups")
    if args.source == "simulation":
        page = Path(__file__).with_name("report.html").read_text(encoding="utf-8")
        data = json.dumps([version, rows, pairs], separators=(",", ":")).replace("<", "\\u003c")
        (args.out / "index.html").write_text(page.replace("/*RESULTS*/null", data), encoding="utf-8")


if __name__ == "__main__":
    main()
