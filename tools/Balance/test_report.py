import json
import tempfile
import unittest
from collections import Counter, defaultdict
from pathlib import Path

from report import build_rows, choice_rows, contrasts, decision_rows, describe, exploration, hauler_trial, observe_builds, read
from tracker import playtests


class ReportTests(unittest.TestCase):
    def test_only_real_alternatives_count_as_passes(self):
        path = "WeaponBranch/seeker/torpedo/4"
        swarm = "WeaponBranch/seeker/swarm/4"
        magnet = "NewPassive/magnet//1"
        def hand(pick, *offers):
            return dict(Cache=False, Time=27, Level=4, Before=["seeker//3"], Offered=offers, Pick=pick)
        events = [dict(Run=1, **e) for e in decision_rows(dict(Decisions=[
            hand(None, magnet, swarm, path), hand(2, magnet, swarm, path), hand(0, magnet),
            hand(0, "PassiveUpgrade/magnet//2", "Evolution/seeker/siege/1")
        ]))]
        self.assertEqual(["Rerolled"] * 3 + ["Passed", "Passed", "Picked", "Only", "Picked", "Passed"],
                         [row["Action"] for row in events])
        by_item = {(r["Stage"], r["Item"]): r for r in exploration(events)}
        m = by_item["New", "passive/magnet"]
        self.assertEqual((0, 1, 1, 1, path + " (1)"), tuple(m[k] for k in (
            "Picked", "Passed", "Rerolled", "Only", "ChosenInstead")))
        self.assertEqual(1, by_item["Upgrade", "passive/magnet"]["Picked"])
        self.assertEqual(1, by_item["Evolution", "siege"]["Passed"])
        self.assertEqual(1, by_item["Path", "seeker/torpedo"]["Picked"])
        self.assertEqual((1, 1), (m["FirstMinute"], m["LostToUpgrade"]))
        with self.assertRaisesRegex(ValueError, "Invalid decision"):
            list(decision_rows(dict(Decisions=[hand(-1, magnet)])))

    def test_live_feat_mask_requires_safe_return_and_correct_target(self):
        r = dict(FeatHull="hauler", FeatEligible=5, Outcome="ReturnedEarly")
        self.assertEqual(["magnet", "hooks"], hauler_trial(r))
        self.assertEqual([], hauler_trial(dict(r, Outcome="Died")))
        self.assertEqual([], hauler_trial(dict(r, FeatHull="turret")))

    def test_hauler_trial_excludes_late_passed_and_rerolled_cards(self):
        def hand(time, pick):
            return dict(Time=time, Pick=pick, Offered=["NewPassive/hooks//1", "NewPassive/magnet//1"])
        r = dict(Start=0, Seconds=120, Banked=[70, 30], Decisions=[hand(30, None), hand(75, 1), hand(76, 0)])
        self.assertEqual(["magnet"], hauler_trial(r))
        self.assertEqual([], hauler_trial(dict(r, Banked=[99])))
        self.assertEqual([], hauler_trial(dict(r, Start=30)))

    def test_tracker_separates_bonus_ore_and_old_freight_methods(self):
        r = dict(Schema=1, Version="dev", Controls="Classic", AutoFire=True, Ship="pocket", Sector="calm",
                 Start=0, Outcome="Survived", Seconds=300, Collected=[99, 0], Banked=[109, 3],
                 BonusOre=[10, 3], ChestAmount=3, ChestResource=1, Decisions=[], Impacts=[],
                 FeatHull="hauler", FeatProgress=[199], OreDelivered=99)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "log.jsonl"
            path.write_text(json.dumps(dict(Source="player", Round=r)))
            run, = playtests([path])
            self.assertEqual((99, 199, []), (run["delivered"], run["freight"], run["hauler"]))
            self.assertEqual((99, 10, 109), (run["stow"][0], run["bonuses"][0], run["banked"][0]))
            self.assertEqual(3, run["chestAmount"])

    def test_tracker_distinguishes_unseen_from_declined_and_preserves_module_cargo(self):
        old = dict(Schema=1, Version="dev", Controls="Classic", AutoFire=True, Ship="pocket", Sector="calm",
                   Start=0, Outcome="Died", Seconds=288, Banked=[0], Decisions=[], Impacts=[])
        visit = dict(old, Trader="Vesper", TraderOpened=False, ModuleOffer="distress", ModuleBought=False,
                     ModuleDrops=["shell"], Permanent={"module/bulkhead": 2, "gyroStabilisers": 1})
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "log.jsonl"
            path.write_text("\n".join(json.dumps(dict(Source="player", Round=r)) for r in
                                      [old, visit, dict(visit, TraderOpened=True, OrePaid=[2], OreTradedIn=[0, 1])]))
            legacy, unseen, declined = playtests([path])
            self.assertFalse(legacy["market"])
            self.assertFalse(unseen["opened"])
            self.assertTrue(declined["opened"])
            self.assertFalse(declined["bought"])
            self.assertEqual("distress", declined["offered"])
            self.assertEqual({"module/bulkhead": 2}, declined["fitted"])
            self.assertEqual((["shell"], [2], [0, 1]), (declined["drops"], declined["paid"], declined["received"]))

    def test_tracker_keeps_retries_but_rejects_overlapping_exports_and_bot_data(self):
        r = dict(Schema=1, Version="dev", Controls="Classic", AutoFire=True, Ship="pocket", Sector="hard",
                 Start=0, Outcome="Died", Seconds=30, Banked=[2], Decisions=[], Impacts=[])
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "log.jsonl"
            path.write_text((json.dumps(dict(Source="player", Round=r)) + "\n") * 2)
            self.assertEqual(["R1", "R2"], [run["id"] for run in playtests([path])])
            with self.assertRaisesRegex(ValueError, "overlaps"):
                playtests([path, path])
            path.write_text(json.dumps(dict(Source="simulation", Round=r)))
            with self.assertRaisesRegex(ValueError, "player logs"):
                playtests([path])

    def test_choice_rate_excludes_rerolls_and_uncontested_offers(self):
        counts = {(("player",), 0, "", "a"): Counter(Picked=1, Passed=1, Rerolled=3, Only=1),
                  (("player",), 0, "", "b"): Counter(Rerolled=2)}
        a, b = choice_rows(counts)
        self.assertEqual((6, 2, 50), (a["Offered"], a["Decided"], a["PickPct"]))
        self.assertIsNone(b["PickPct"])

    def test_guidance_only_marks_the_confirmed_opening_of_one_run(self):
        def hand(pick):
            return dict(Cache=False, Time=11, Level=2, Before=[], Pick=pick,
                        Offered=["PassiveUpgrade/heavy//2", "NewPassive/magnet//1"])
        r = dict(Schema=1, Version="dev", Controls="Classic", AutoFire=True, Ship="pocket", Sector="hard",
                 Start=0, Outcome="Died", Seconds=30, Banked=[2], Impacts=[], Seed=42, SeedSelected=True,
                 Decisions=[hand(0), hand(1)])
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "log.jsonl"
            path.write_text((json.dumps(dict(Source="player", Round=r)) + "\n") * 2)
            path.with_suffix(".guidance.json").write_text(json.dumps({"1": {"seed": 42, "opening": ["passive/heavy"]}}))
            first, second = playtests([path])
            offers = [c for c in first["choices"] if c["Item"] == "passive/magnet"]
            self.assertEqual([("Suggested", 0, 1), ("Later", 1, 0)],
                             [(c["Context"], c["Picked"], c["Passed"]) for c in offers])
            self.assertEqual([], offers[1]["Rivals"])
            self.assertEqual("Unmarked", second["context"])
            r["Decisions"][0] = hand(None)
            path.write_text(json.dumps(dict(Source="player", Round=r)))
            with self.assertRaisesRegex(ValueError, "guidance note"):
                playtests([path])

    def test_bonus_damage_is_counted_once_and_old_records_default_to_zero(self):
        base = dict(Outcome="ReturnedEarly", Seconds=10, BossCrackedAt=None, Level=1,
                    Broken=0, Collected=[], Banked=[], Minutes={}, Impacts=[], Decisions=[], Sources={})
        self.assertEqual(0, describe(base)["EchoDamage"])
        def source(damage):
            return dict(Damage=damage, BossDamage=0, Overkill=0, Projectiles=0, Connected=0, ExpiredUnhit=0)
        result = describe(dict(base, Sources={"siege//1": source(14), "magnet": dict(source(9), Activations=2),
                                               "aftershock": source(3), "volatile": source(7)}))
        self.assertEqual((2.6, 2, 9, 3), tuple(result[k] for k in ("DPS", "Pulls", "PulledDamage", "AftershockDamage")))

    def test_later_pick_cannot_explain_earlier_survival(self):
        groups = defaultdict(Counter)
        group = ("player", "pocket", "standard")
        before = ["blaster//2", "seeker/torpedo/4"]
        after = before + ["passive/magnet/1"]
        record = dict(Start=0, Limit=300, Seconds=300, Outcome="Survived", BossCrackedAt=None,
                      Decisions=[dict(Time=135, Before=before)], Build=after, Banked=[10])
        observe_builds(groups, group, record)
        observe_builds(groups, group, dict(record, Outcome="Died", Build=before, Seconds=190, Decisions=[]))
        rows = [r for r in build_rows(groups) if r["Owned"] == "seeker/torpedo" and r["Alongside"] == "passive/magnet"]
        self.assertEqual([180, 240], [r["At"] for r in rows])
        self.assertEqual((1, 1, 100, 0), tuple(rows[0][k] for k in ("N", "Without", "Survival", "SurvivalWithout")))
        self.assertEqual(0, rows[1]["Without"])

    def test_long_runs_keep_late_builds_and_distinguish_a_despawn_from_a_kill(self):
        r = dict(Start=0, Limit=900, Seconds=900, Outcome="Survived", BossCrackedAt=250, BossCracks=[250, 549, 856],
                 Level=37, Broken=100, Impacts=[dict(Cause="elite-gun", Lost="shield")], Sources={}, Minutes={},
                 Banked=[150], Collected=[150], Build=["siege//1", "passive/heavy/5"], Elites=[
                     dict(Defeated=80, Regenerations=0), dict(Defeated=None, Regenerations=2)],
                 Decisions=[dict(Time=130, Before=["seeker/torpedo/5"], Pick=0, Offered=["Evolution/seeker/siege/1"])])
        result = describe(dict(r, Sector="hard"))
        self.assertEqual(100, result["Win"])
        self.assertEqual(0, describe(dict(r, Sector="standard"))["Win"])
        self.assertEqual((3, 2, 1, 2, 1, 130), tuple(result[k] for k in (
            "Bosses", "Elites", "EliteKills", "ShieldRecoveries", "GunHits", "FirstEvolution")))
        groups = defaultdict(Counter)
        observe_builds(groups, ("player", "pocket", "hard"), r)
        self.assertEqual(840, max(row["At"] for row in build_rows(groups)))

    def test_interaction_uses_only_matching_seeds(self):
        def case(suite, support):
            return suite, "pocket", "standard", "balanced", "", "fresh", "seeker", "swarm", 5, support
        groups = {}
        for key, value in [("", 10), ("a", 14), ("b", 11), ("a+b", 18)]:
            groups[case("support" if key else "arsenal", key)] = {1: defaultdict(int, DPS=value)}
        groups[case("arsenal", "")][5] = defaultdict(int, DPS=1000)
        interaction = next(r for r in contrasts(groups) if r["Contrast"] == "interaction")
        self.assertEqual((1, 3), (interaction["N"], interaction["DPS"]))

    def test_a_simulation_cannot_be_read_as_a_player_round(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "log.jsonl"
            path.write_text(json.dumps({"Source": "simulation"}))
            with self.assertRaisesRegex(ValueError, "No rounds"):
                read([path], "player")

    def test_selected_seeds_keep_retries_separate_from_random_and_unseeded_logs(self):
        base = dict(Schema=1, Version="dev", Controls="Directional", AutoFire=False, Width=286, Height=407,
                    Permanent={}, Ship="pocket", Sector="hard", Sources={}, Minutes={}, Start=0, Limit=300,
                    Outcome="ReturnedEarly", Seconds=15, BossCrackedAt=None, Broken=1, Level=1,
                    Collected=[3], Banked=[3], Decisions=[], Impacts=[], Build=["blaster//1"])
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "rounds.jsonl"
            rounds = [base, dict(base, Seed=0, SeedSelected=False), dict(base, Seed=7, SeedSelected=True)]
            rounds += [dict(base, Seed=0, SeedSelected=True)] * 2
            path.write_text("".join(json.dumps(dict(Source="player", Round=r)) + "\n" for r in rounds))
            _, all_groups, *_ = read([path], "player")
            self.assertEqual({"": 2, "seed 0": 2, "seed 7": 1}, {k[4]: len(v) for k, v in all_groups.items()})
            details = []
            _, groups, *_ = read([path], "player", 0, details)
            self.assertEqual([False, True, True], [d["Selected"] for d in details])
            self.assertTrue(all(d["Build"] == "blaster//1" and d["Seed"] == 0 for d in details))
            self.assertEqual({"": 1, "seed 0": 2}, {k[4]: len(v) for k, v in groups.items()})
            path.write_text(json.dumps(dict(Source="simulation", Seed=1, Trial={}, Round=rounds[-1])))
            with self.assertRaisesRegex(ValueError, "seeds disagree"):
                read([path], "simulation")

    def test_distinct_ios_builds_stay_separate_even_with_same_assembly_version(self):
        round_data = dict(Schema=1, Version="dev", Controls="Classic", AutoFire=False, Width=480, Height=270,
                          Permanent={}, Ship="pocket", Sector="standard", Sources={}, Minutes={}, Start=0, Limit=300,
                          Outcome="ReturnedEarly", Seconds=15, BossCrackedAt=None, Broken=1, Level=1,
                          Collected=[3], Banked=[3], Decisions=[], Impacts=[], Build=["blaster//1"])
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "player.jsonl"
            line = dict(Source="player", Round=round_data, AppBuild="iOS 0.71 (123)")
            path.write_text(json.dumps(line) + "\n")
            version, groups, *_ = read([path], "player")
            self.assertIn("iOS 0.71 (123)", version)
            self.assertEqual(1, len(groups))
            with path.open("a") as file:
                file.write(json.dumps(dict(line, AppBuild="iOS 0.71 (124)")) + "\n")
            with self.assertRaisesRegex(ValueError, "Separate logs"):
                read([path], "player")


if __name__ == "__main__":
    unittest.main()
