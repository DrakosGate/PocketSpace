"""Read complete, local player logs for the tracker. A run is kept separate even on a repeated seed."""
import json
import sys
from collections import Counter, defaultdict
from pathlib import Path

from report import decision_rows, exploration, hauler_progress, hauler_trial, item


def playtests(files):
    seen = set()
    runs = []
    for path in files:
        previous = seen.copy()
        notes = path.with_suffix(".guidance.json")
        guidance = json.loads(notes.read_text(encoding="utf-8")) if notes.exists() else {}
        lines = path.read_text(encoding="utf-8").splitlines()
        for number, line in enumerate(filter(str.strip, lines), 1):
            record = json.loads(line)
            if record["Source"] != "player" or record["Round"]["Schema"] != 1:
                raise ValueError(f"{path.name} needs schema 1 player logs")
            if line in previous:
                raise ValueError(f"{path.name} overlaps an earlier export. Supply one complete file per build.")
            seen.add(line)
            r = record["Round"]
            run = "R" + str(len(runs) + 1)
            events = [dict(Run=run, **e) for e in decision_rows(r)]
            actions = Counter(e["Action"] for e in events)
            # Seed alone cannot tell us whether the pilot was following a route.
            note = guidance.pop(str(number), None)
            route = note.get("opening", []) if note else []
            if note and (r.get("Seed") != note["seed"] or not r.get("SeedSelected") or
                         route != [e["Item"] for e in events if e["Hand"] <= len(route)
                                   and e["Action"] in ("Picked", "Only")]):
                raise ValueError(f"{path.name} run {number} does not match the guidance note")
            context = f"First {len(route)} hands" if route else "Comparison" if note else "Unmarked"
            decisions = []
            for guided, label in ((True, "Suggested"), (False, "Later" if route else context)):
                subset = [e for e in events if (e["Hand"] <= len(route)) == guided]
                rivals = defaultdict(Counter)
                for e in subset:
                    if e["Action"] == "Passed":
                        chosen = e["Selected"]
                        rivals[e["Item"], e["Stage"]][item(chosen), chosen.split("/")[0]] += 1
                for entry in exploration(subset):
                    counts = rivals[entry["Item"], entry["Stage"]]
                    decisions.append(dict(Context=label, **entry,
                                          Rivals=[(k, kind, n) for (k, kind), n in counts.most_common()]))
            runs.append(dict(id=run, build=record.get("AppBuild") or r["Version"], ship=r["Ship"],
                             risk=r["Sector"], seed=r.get("Seed"), selected=r.get("SeedSelected"),
                             auto=r["AutoFire"], controls=r["Controls"], outcome=r["Outcome"],
                             elapsed=r["Seconds"], bank=sum(r["Banked"]), lives=sum(i["Lost"] == "life" for i in r["Impacts"]),
                             hands=len(r["Decisions"]), rerolls=sum(d["Pick"] is None for d in r["Decisions"]),
                             context=context, choices=decisions, cards=len(events), actions=actions,
                             regen=r.get("HullRegenerated"), stolen=r.get("LifeStolen"),
                             feat=r.get("FeatHull"), completed=r.get("FeatCompleted"),
                             eligible=r.get("FeatEligible"), bonus=r.get("CompletionBonus"),
                             hauler=hauler_trial(r), boss=r.get("BossCrackedAt"),
                             delivered=r.get("OreDelivered"), freight=hauler_progress(r),
                             stow=r.get("Collected", []), bonuses=r.get("BonusOre", []), banked=r["Banked"],
                             market="ModuleDrops" in r, visitor=r.get("Trader"), opened=r.get("TraderOpened"),
                             offered=r.get("ModuleOffer"), bought=r.get("ModuleBought"),
                             paid=r.get("OrePaid", []), received=r.get("OreTradedIn", []),
                             fitted={k: v for k, v in r.get("Permanent", {}).items() if k.startswith("module/")},
                             drops=r.get("ModuleDrops", []),
                             hunters=sum(e.get("Beacon", False) for e in r.get("Elites", [])),
                             chest=r.get("ChestResource"), chestAmount=r.get("ChestAmount"),
                             pulls=r.get("Sources", {}).get("magnet", {}).get("Activations"),
                             firstEvolution=next((e["Time"] for e in events if e["Stage"] == "Evolution"
                                                  and e["Action"] in ("Picked", "Only")), None),
                             limit=r.get("Limit"), cracks=len(r["BossCracks"]) if "BossCracks" in r
                             else int(r.get("BossCrackedAt") is not None),
                             kills=sum(e["Defeated"] is not None for e in r["Elites"]) if "Elites" in r else None,
                             elites=len(r["Elites"]) if "Elites" in r else None,
                             gunHits=sum(i["Cause"].endswith("-gun") for i in r["Impacts"]) if "EnemyShots" in r else None))
        if guidance:
            raise ValueError(f"{path.name} has guidance notes for missing runs")
    return runs


if __name__ == "__main__":
    json.dump(playtests(map(Path, sys.argv[1:])), sys.stdout)
