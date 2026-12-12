import json
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
import time
import unittest

import wait_queue


QUEUE = Path(__file__).resolve().parents[2] / "tests/NoAgenticFramework.Tests/Fixtures/queue/my checks.queue"


def fake_cli(mode, command, queue, flag):
    if mode == "missing" and not Path(queue).exists():
        return 2
    assert (command, Path(queue), flag) == ("queue", QUEUE, "--digest")
    assert os.environ.get("NO_AGENTIC_MCP") == "1"
    print("x" * 100000, flush=True)
    if mode.isdecimal():
        return int(mode)
    if mode == "blocked":
        time.sleep(1.5)
        return 17
    Path("ready").touch()
    deadline = time.monotonic() + 5
    while not Path(".agentic/queues/my checks.queue/stop").is_file():
        if time.monotonic() >= deadline:
            return 99
        time.sleep(0.05)
    time.sleep(0.2)
    print("restored", file=sys.stderr)
    return 2


class WaitTests(unittest.TestCase):
    def run_client(self, mode):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            if mode == "blocked":
                (root / ".agentic").touch()
            timeout = "1" if mode in ("timeout", "blocked") else "30"
            cmd = [sys.executable, "-B", __file__, mode, "--timeout", timeout, QUEUE]
            with subprocess.Popen(cmd, cwd=root, stdout=subprocess.PIPE,
                                  start_new_session=os.name != "nt") as client:
                if mode == "cancel":
                    deadline = time.monotonic() + 5
                    while not (root / "ready").exists() and time.monotonic() < deadline:
                        time.sleep(0.05)
                    os.killpg(client.pid, signal.SIGINT)
                try:
                    output, _ = client.communicate(timeout=10)
                except subprocess.TimeoutExpired:
                    client.kill()
                    client.communicate()
                    raise
                reply = json.loads(output)
                self.assertEqual(reply["exit_code"], client.returncode)
                return reply

    def test_large_output_and_exit_codes(self):
        for code in (0, 1, 2, 17):
            with self.subTest(code=code):
                reply = self.run_client(str(code))
                self.assertEqual(reply["exit_code"], code)
                self.assertIsNone(reply["stop_request"])
                self.assertTrue(reply["truncated"])
                self.assertEqual(len(reply["output"]), 4096)

    def check_stop(self, reason):
        reply = self.run_client(reason)
        self.assertEqual(reply["exit_code"], 2)
        self.assertEqual(reply["stop_request"], reason)
        self.assertIsNone(reply["stop_error"])
        self.assertTrue(reply["output"].rstrip().endswith("restored"))

    def test_stop_write_failure_keeps_exit_code(self):
        reply = self.run_client("blocked")
        self.assertTrue(reply["stop_error"])
        self.assertEqual(reply["exit_code"], 17)

    def test_missing_queue_returns_receipt(self):
        cmd = [sys.executable, "-B", __file__, "missing", "--timeout", "1", QUEUE.with_suffix(".absent")]
        result = subprocess.run(cmd, capture_output=True, timeout=10)
        self.assertEqual(result.returncode, 2)
        self.assertEqual(json.loads(result.stdout)["exit_code"], 2)

    def test_timeout_waits_for_cleanup(self):
        self.check_stop("timeout")

    @unittest.skipIf(os.name == "nt", "requires POSIX process groups")
    def test_terminal_interrupt_waits_for_cleanup(self):
        self.check_stop("cancel")


if __name__ == "__main__":
    if len(sys.argv) == 1:
        unittest.main()
    if sys.argv[2] == "queue":
        raise SystemExit(fake_cli(*sys.argv[1:]))
    mode = sys.argv.pop(1)
    raise SystemExit(wait_queue.main((sys.executable, "-B", __file__, mode)))
