"""Run one fresh, prepared queue from the project root."""
import argparse
import json
from pathlib import Path
import re
import subprocess
import sys


def check_status(cli, *folder):
    output = subprocess.check_output([cli, "status", *folder])
    status = json.loads(output)
    run = status["run"]
    if (status["live"] is not False or status["restore_pending"] is not False
            or "other_session" in status or (folder and run != folder[0])
            or (run is not None and status["restore_completed"] is not True)):
        raise ValueError(f"Cannot confirm an idle, restored session for {run}")


def execute(cli, queue):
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

    def invoke(*args):
        subprocess.run([cli, *args], stdout=sys.stderr, check=True)

    invoke("doctor")
    check_status(cli)
    invoke("lint", queue)
    if state.exists() or queue.read_text(encoding="utf-8-sig") != original:
        raise ValueError("Queue changed during readiness checks")
    try:
        output = subprocess.check_output([cli, "queue", queue])
    except subprocess.CalledProcessError as error:
        sys.stderr.buffer.write(error.output)
        raise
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
    parser.add_argument("--cli", default=".cache/tools/no-agentic")
    args = parser.parse_args()
    try:
        print(execute(args.cli, args.queue))
    except subprocess.CalledProcessError as error:
        sys.exit(error.returncode)
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        sys.exit(f"Queue lifecycle failed: {error}")
