import json
import tempfile
import unittest
from collections import Counter, defaultdict
from pathlib import Path

from report import build_rows, contrasts, observe_builds, read


class ReportTests(unittest.TestCase):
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
