import io
import json
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

import sync_iphone
from report import read
from tracker import playtests


def export(run_id, *, partial=False, seconds=60):
    record = dict(Source="partial" if partial else "player", AppBuild="iOS 0.71 (123)",
                  Round=dict(RunId=run_id, Schema=1, Outcome="Partial" if partial else "ReturnedEarly",
                             Seed=42, Sector="calm", Ship="pocket", Level=2, Seconds=seconds,
                             Build=["blaster//1"], Decisions=[]))
    return (json.dumps(record) + "\n").encode()


class SyncTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.files = {}
        self.copied = []
        self.date = "2026-12-18T20:30:07.123Z"
        self.final = "player-123.jsonl"
        self.first = "a" * 32
        self.second = "b" * 32
        self.partial = "partial-123-" + self.first + ".json"
        self.local = self.root / "logs" / self.final

    def call(self, device, *args):
        if args[:2] == ("info", "files"):
            self.assertEqual(args[args.index("--subdirectory") + 1], "Documents/Playtests")
            self.assertIn("--no-recurse", args)
            files = [dict(relativePath=name, metadata=dict(lastModDate=self.date, size=len(contents)),
                          resources=dict(isSymbolicLink=False, isDirectory=False))
                     for name, contents in self.files.items()]
            return json.dumps(dict(info=dict(outcome="success"), result=dict(files=files)))
        self.assertEqual(args[:3], ("copy", "from", "--source"))
        name = args[3].removeprefix("Documents/Playtests/")
        self.copied.append(name)
        Path(args[5]).write_bytes(self.files[name])

    def sync(self):
        output = io.StringIO()
        with patch.object(sync_iphone, "device_call", self.call), redirect_stdout(output):
            latest = sync_iphone.sync("Duo", self.root)
            sync_iphone.show(latest, True)
        return output.getvalue()

    def test_incremental_append_ignores_unrelated_files_and_preserves_guidance(self):
        self.files = {self.final: export(self.first), "demo-123.jsonl": b"x", "save.json": b"x",
                      "../player-123.jsonl": b"x", self.partial + ".tmp": b"x"}
        self.assertIn("Finished 1 (+1)", self.sync())
        self.assertEqual([self.final], self.copied)
        notes = self.local.with_suffix(".guidance.json")
        notes.write_text("{}")
        self.assertIn("0 files (0 bytes)", self.sync())
        self.assertEqual([self.final], self.copied)
        self.files[self.final] += export(self.second)
        self.assertIn("Finished 2 (+1)", self.sync())
        self.assertEqual(self.files[self.final], self.local.read_bytes())
        self.assertEqual("{}", notes.read_text())
        self.assertEqual([self.final, self.final], self.copied)

    def test_checkpoints_replace_by_id_and_finish_wins_even_if_partial_remains(self):
        self.files[self.partial] = export(self.first, partial=True, seconds=10)
        self.assertIn("Partial 10.0s", self.sync())
        self.files[self.partial] = export(self.first, partial=True, seconds=15)
        self.date = "2026-12-18T20:30:12.123Z"
        self.assertIn("Partial 15.0s", self.sync())
        self.assertFalse(self.local.exists())
        path = self.root / "partials" / self.partial
        with self.assertRaises(ValueError):
            playtests([path])
        hands, rounds = [], []
        with self.assertRaisesRegex(ValueError, "No rounds"):
            read([path], "player", hands=hands, rounds=rounds)
        self.assertEqual([], rounds)
        self.files[self.final] = export(self.second)
        self.assertIn("Partial 1 (0 updated)", self.sync())
        self.files[self.final] += export(self.first)
        self.assertIn("Partial 0 (0 updated)", self.sync())
        self.assertEqual([self.partial, self.partial, self.final, self.final], self.copied)

    def test_incomplete_divergent_or_mismatched_export_never_replaces_local_history(self):
        original = self.files[self.final] = export(self.first)
        self.sync()
        self.date = "2026-12-18T20:30:08.000Z"
        for invalid in (original + b"{", export(self.second), export(self.first, partial=True),
                        original.replace(b"(123)", b"(456)")):
            self.files[self.final] = invalid
            with self.assertRaises(ValueError):
                self.sync()
            self.assertEqual(original, self.local.read_bytes())
        self.files.clear()
        self.assertIn("Finished 0", self.sync())
        self.assertEqual(original, self.local.read_bytes())

    def test_failed_device_query_never_returns_cached_results(self):
        self.files[self.final] = export(self.first)
        self.sync()
        with patch.object(sync_iphone, "device_call", side_effect=RuntimeError("unavailable")):
            with self.assertRaisesRegex(RuntimeError, "unavailable"):
                sync_iphone.sync("Duo", self.root)
