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


def hauler_trial(r):
    """Keep the historical support trial separate from cumulative Hauler deliveries."""
    if r.get("OreDelivered") is not None:
        return []
    if "FeatEligible" in r:
        if r.get("FeatHull") != "hauler" or r.get("Outcome") not in ("Survived", "ReturnedEarly"):
            return []
        return [k for i, k in enumerate(("magnet", "yield", "hooks")) if r["FeatEligible"] & (1 << i)]
    if r["Start"] != 0 or sum(r["Banked"]) < 100:
        return []
    methods = []
    for d in r["Decisions"]:
        if d["Pick"] is None or d["Time"] + 45 > r["Seconds"]:
            continue
        kind, key, _, _ = d["Offered"][d["Pick"]].split("/")
        if kind == "NewPassive" and key in ("hooks", "magnet", "yield"):
            methods.append(key)
    return methods


def hauler_progress(r):
    if r.get("OreDelivered") is not None and r.get("FeatProgress"):
        return int(r["FeatProgress"][0])
    return None


def high_risk_win(r):
    return r["Outcome"] == "Survived" and r.get("Sector") == "hard" and r["BossCrackedAt"] is not None


def describe(r):
    direct = [v for k, v in r["Sources"].items() if k not in ("volatile", "ram")]
    def total(k):
        return sum(v[k] for v in direct)
    damage, waste = total("Damage"), total("Overkill")
    survived = r["Outcome"] == "Survived"
    def support(key, field="Damage"):
        return r["Sources"].get(key, {}).get(field, 0)
    evolutions = [d["Time"] for d in r["Decisions"] if d["Pick"] is not None
                  and d["Offered"][d["Pick"]].startswith("Evolution/")]
    elites = r.get("Elites", [])
    return dict(
        Seconds=r["Seconds"], Survival=100 * survived, Win=100 * high_risk_win(r),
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
        Evolutions=len(evolutions), FirstEvolution=min(evolutions, default=None),
        Bosses=len(r.get("BossCracks", [])) if "BossCracks" in r else int(r["BossCrackedAt"] is not None),
        Elites=len(elites), EliteKills=sum(e["Defeated"] is not None for e in elites),
        ShieldRecoveries=sum(e["Regenerations"] for e in elites), EnemyShots=r.get("EnemyShots", 0),
        GunHits=sum(i["Cause"] in ("boss-gun", "elite-gun") for i in r["Impacts"]),
        LargeDeaths=sum(i.get("Size") == "Large" and i["Lost"] == "life" for i in r["Impacts"]),
        EnemyRockKills=r.get("EnemyRockKills", 0),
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
    if r["Start"] != 0:
        return
    for cutoff in range(60, int(r["Limit"]), 60):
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
                bucket["Won"] += high_risk_win(r)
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


def item(offer):
    # Branches compete as distinct picks. An evolution is logged against its base weapon.
    kind, key, path, _ = offer.split("/")
    if kind == "WeaponBranch":
        return key + "/" + path
    if kind == "Evolution":
        return path
    if "Passive" in kind:
        return "passive/" + key
    if "Mod" in kind:
        return "mod/" + key
    return "fallback/" + key if kind == "Fallback" else key


def decision_rows(r):
    """One record per card actually shown. Never infer a pass from the final loadout."""
    for hand, d in enumerate(r["Decisions"], 1):
        offers, pick = d["Offered"], d["Pick"]
        if not offers or (pick is not None and (type(pick) is not int or not 0 <= pick < len(offers))):
            raise ValueError(f"Invalid decision in hand {hand}")
        for i, offer in enumerate(offers):
            kind = offer.split("/")[0]
            action = ("Rerolled" if pick is None else "Only" if len(offers) == 1
                      else "Picked" if i == pick else "Passed")
            stage = ("Cache" if d["Cache"] else "New" if kind.startswith("New")
                     else "Upgrade" if kind.endswith("Upgrade") else "Path" if kind == "WeaponBranch" else kind)
            yield dict(Hand=hand, Time=d["Time"], Level=d["Level"], Stage=stage, Item=item(offer),
                       Offer=offer, Action=action, Elite=d.get("Elite", False), Selected=offers[pick] if pick is not None else "",
                       Before=" ".join(d["Before"]))


def choice_rows(choices):
    for (group, minute, build, offer), v in sorted(choices.items()):
        decided = v["Picked"] + v["Passed"]
        yield dict(zip(FIELDS, group), Minute=minute, Before=build, Offer=offer,
                   Offered=decided + v["Rerolled"] + v["Only"], Decided=decided,
                   PickPct=round(100 * v["Picked"] / decided, 1) if decided else None,
                   Sparse=min(v["Picked"], v["Passed"]) < 20, **{f: v[f] for f in (
                       "Picked", "Passed", "Rerolled", "Only", "PickedSurvived", "PassedSurvived", "PickedWon", "PassedWon")})


def exploration(hands):
    """Collapse repeated offers within a run, retaining acquisition vs investment and competing picks."""
    counts = defaultdict(Counter)
    winners = defaultdict(Counter)
    for event in hands:
        key = (event["Run"], event["Stage"], event["Item"])
        counts[key][event["Action"]] += 1
        if event["Action"] in ("Picked", "Passed") and event["Time"] < 60:
            counts[key]["FirstMinute"] += 1
        if event["Action"] == "Passed":
            winners[key][event["Selected"]] += 1
            kind = event["Selected"].split("/")[0]
            if kind.endswith("Upgrade") or kind in ("WeaponBranch", "Evolution"):
                counts[key]["LostToUpgrade"] += 1
    for (run, stage, target), c in counts.items():
        alternatives = winners[run, stage, target]
        yield dict(Run=run, Stage=stage, Item=target, Picked=c["Picked"], Passed=c["Passed"],
                   Rerolled=c["Rerolled"], Only=c["Only"], FirstMinute=c["FirstMinute"],
                   LostToUpgrade=c["LostToUpgrade"],
                   ChosenInstead=" | ".join(f"{k} ({v})" for k, v in alternatives.most_common()))


def read(paths, source, only_seed=None, rounds=None, hands=None, encounters=None):
    run_index = 0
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
                detailed = source != "simulation" or group[0] == "match"
                if detailed:
                    run_index += 1
                if encounters is not None and detailed:
                    for elite in r.get("Elites", []):
                        end = elite["Defeated"]
                        encounters.append(dict(Run=run_index, Seed=round_seed, Policy=group[4], **elite,
                                               TimeToKill=None if end is None else round(end - elite["Start"], 3)))
                if rounds is not None and detailed:
                    rounds.append(dict(Run=run_index, Source=source, Seed=round_seed, Selected=r.get("SeedSelected"),
                                       Ship=r["Ship"], Sector=r["Sector"], Policy=group[4], Controls=r["Controls"],
                                       AutoFire=r["AutoFire"], Width=r["Width"], Height=r["Height"],
                                       Build=" ".join(r["Build"]), Outcome=r["Outcome"],
                                       OreDelivered=r.get("OreDelivered"), HaulerProgress=hauler_progress(r),
                                       BonusOre=sum(r["BonusOre"]) if "BonusOre" in r else None,
                                       HaulerTrial=" ".join(hauler_trial(r)), **result))
                if group[0] in ("player", "draft", "demo", "match"):
                    observe_builds(builds, group, r)
                for minute, data in r["Minutes"].items():
                    minutes[group, int(minute)].update(data)
                for event in decision_rows(r):
                    if hands is not None and detailed:
                        hands.append(dict(Run=run_index, Seed=round_seed, Policy=group[4],
                                          Ship=r["Ship"], Sector=r["Sector"], AutoFire=r["AutoFire"], **event))
                    when = int(event["Time"] // 60)
                    build = "" if source == "simulation" else " ".join(sorted(event["Before"].split()))
                    counts = choices[group, when, build, event["Offer"]]
                    action = event["Action"]
                    counts[action] += 1
                    if action in ("Picked", "Passed"):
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
    rounds, hands, encounters = [], [], []
    version, groups, choices, minutes, builds = read(args.logs, args.source, args.seed, rounds, hands, encounters)
    args.out.mkdir(parents=True, exist_ok=True)
    rows = [summary(k, runs) for k, runs in sorted(groups.items())]
    pairs = list(contrasts(groups))
    write(args.out / "outcomes.csv", rows)
    if rounds:
        write(args.out / "rounds.csv", rounds)
        write(args.out / "hands.csv", hands)
        write(args.out / "elites.csv", encounters)
        write(args.out / "exploration.csv", exploration(hands))
    write(args.out / "effects.csv", pairs)
    write(args.out / "builds.csv", build_rows(builds))
    write(args.out / "minutes.csv", (dict(zip(FIELDS, k), Minute=m, **{f: round(v[f] / len(groups[k]), 3)
        for f in ("Damage", "Kills", "Ore", "Xp")}) for (k, m), v in sorted(minutes.items())))
    write(args.out / "choices.csv", choice_rows(choices))
    total = sum(r["N"] for r in rows)
    print(f"{version} · {args.source} · {total:,} rounds · {len(rows)} groups")
    if args.source == "simulation":
        page = Path(__file__).with_name("report.html").read_text(encoding="utf-8")
        data = json.dumps([version, rows, pairs], separators=(",", ":")).replace("<", "\\u003c")
        (args.out / "index.html").write_text(page.replace("/*RESULTS*/null", data), encoding="utf-8")


if __name__ == "__main__":
    main()
