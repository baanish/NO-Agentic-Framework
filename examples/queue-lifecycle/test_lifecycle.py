import json
from pathlib import Path
import subprocess
import unittest
from unittest.mock import patch

from lifecycle import execute


class Lifecycle(unittest.TestCase):
    def setUp(self):
        self.queue = Path("ready now.queue").absolute()
        self.source = '# prepared\n\n"a b" --speed 2\n"a b"\n'
        self.runs = [dict(line=3, text="a b", folder="first", verdict="PASS"),
                     dict(line=4, text="a b", folder="second", verdict="MEASURED")]
        self.calls = []
        self.failure = None
        self.status = {}
        self.output = b""
        self.used = False

    def command(self, args, **kwargs):
        cli, name, *rest = args
        self.assertEqual(cli, "tool")
        self.calls.append((name, *rest))
        if name == self.failure and kwargs.get("check", True):
            raise subprocess.CalledProcessError(2, args, output=b"")
        if name == "status":
            data = dict(run=rest[0] if rest else None, live=False,
                        restore_pending=False, restore_completed=bool(rest))
            if rest == ["first"]:
                data.update(self.status)
            return json.dumps(data)
        return self.output

    def run_queue(self):
        state = json.dumps(dict(file=str(self.queue), runs=self.runs))
        with patch.object(Path, "exists", return_value=self.used), \
             patch.object(Path, "read_text", side_effect=[
                 self.source, self.source, state, self.source, "summary"]), \
             patch.object(subprocess, "run", self.command), \
             patch.object(subprocess, "check_output", self.command):
            return execute("tool", self.queue)

    def test_repeated_path_and_measurement(self):
        self.assertEqual(self.run_queue(), "summary")
        self.assertEqual(self.calls, [
            ("doctor",), ("status",), ("lint", self.queue), ("queue", self.queue),
            ("status", "first"), ("status", "second")])

    def test_stop_at_failed_command(self):
        for self.failure in ("doctor", "status", "lint", "queue"):
            with self.subTest(command=self.failure):
                with self.assertRaises(subprocess.CalledProcessError):
                    self.run_queue()
                self.assertEqual(self.calls[-1][0], self.failure)

    def test_zero_exit_without_restoration(self):
        for self.status in (dict(live=True), dict(restore_pending=True),
                            dict(restore_completed=False), dict(restore_completed=None),
                            dict(run="elsewhere"), dict(other_session={})):
            with self.subTest(status=self.status):
                with self.assertRaises(ValueError):
                    self.run_queue()
                self.assertEqual(self.calls[-1], ("status", "first"))

    def test_previous_state(self):
        self.used = True
        with self.assertRaises(ValueError):
            self.run_queue()
        self.assertFalse(self.calls)

    def test_skipped_during_start(self):
        self.output = b"1 line(s) already ran and are skipped"
        with self.assertRaises(ValueError):
            self.run_queue()

    def test_incomplete_or_failed(self):
        first, second = self.runs
        for self.runs in ([], [first], [first, dict(second, folder="")],
                          [first, dict(second, folder="first")],
                          [first, dict(second, verdict="FAIL")]):
            with self.subTest(runs=self.runs), self.assertRaises(ValueError):
                self.run_queue()
