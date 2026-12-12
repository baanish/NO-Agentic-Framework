"""Run one fresh, prepared queue from the project root."""
import argparse
import json
from pathlib import Path
import re
import signal
import subprocess
import sys

CHECK_ERRORS = (OSError, ValueError, KeyError, TypeError, AttributeError)


def check_status(cli, *folder):
    output = subprocess.check_output([cli, "status", *folder])
    status = json.loads(output)
    run = status["run"]
    if (status["live"] is not False or status["restore_pending"] is not False
            or "other_session" in status or (folder and run != folder[0])
            or (run is not None and status["restore_completed"] is not True)):
        raise ValueError(f"Cannot confirm an idle, restored session for {run}")


def execute(cli, queue, stop_if_running=None):
    queue = queue.resolve()
    if queue.suffix.lower() != ".queue":
        raise ValueError("Expected a .queue file")
    state = Path(".agentic", "queues", queue.name, "queue.json")
    original = queue.read_text(encoding="utf-8-sig")
    expected = []
    for number, raw in enumerate(original.split("\n"), 1):
        line = raw.strip()
        if line and not line.startswith("#"):
            # Only identify the path. The CLI validates all flags.
            match = re.match(r'(?:"[^"]*"|[^\s"])+', line)
            if not match:
                raise ValueError(f"Invalid path on line {number}")
            path = match[0].replace('"', '')
            expected.append((number, path))
    if not expected or state.exists():
        raise ValueError("Use a nonempty queue with a fresh filename")

    subprocess.check_output([cli, "doctor"])
    check_status(cli)
    subprocess.check_output([cli, "lint", queue])
    if state.exists() or queue.read_text(encoding="utf-8-sig") != original:
        raise ValueError("Queue changed during readiness checks")
    command = [cli, "queue", queue, "--stop-on-failure"]
    if stop_if_running:
        command.extend(["--stop-if-running", stop_if_running])
    # The console sends Ctrl+C to both processes. Let the runner finish restoring.
    previous = signal.signal(signal.SIGINT, lambda *_: None)
    try:
        output = subprocess.check_output(command)
    except subprocess.CalledProcessError:
        try:
            check_status(cli)
        except (*CHECK_ERRORS, subprocess.CalledProcessError) as error:
            print(f"Cannot confirm restoration after queue failure: {error}", file=sys.stderr)
        raise
    finally:
        signal.signal(signal.SIGINT, previous)
    if b"line(s) already ran and are skipped" in output:
        raise ValueError("Queue skipped earlier runs")

    result = json.loads(state.read_text(encoding="utf-8-sig"))
    runs = result["runs"]
    if (queue.read_text(encoding="utf-8-sig") != original or result["file"] != str(queue)
            or [(r["line"], r["text"]) for r in runs] != expected):
        raise ValueError(f"Changed or incomplete queue in {state}")
    seen = set()
    for run in runs:
        folder = run["folder"]
        if (not folder.strip() or Path(folder) in seen
                or run["verdict"] not in ("PASS", "MEASURED")):
            raise ValueError(f"Invalid run on line {run['line']} in {state}")
        seen.add(Path(folder))
        check_status(cli, folder)
    return state.with_name("summary.md").read_text(encoding="utf-8-sig")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("queue", type=Path)
    parser.add_argument("--cli", default=".cache/tools/no-agentic.exe")
    parser.add_argument("--stop-if-running", help="Comma-separated process names to check before each run")
    args = parser.parse_args()
    try:
        sys.stdout.buffer.write(execute(args.cli, args.queue, args.stop_if_running).encode("utf-8"))
    except subprocess.CalledProcessError as error:
        sys.stderr.buffer.write(error.output)
        sys.exit(error.returncode)
    except CHECK_ERRORS as error:
        sys.exit(f"Queue lifecycle failed: {error}")
