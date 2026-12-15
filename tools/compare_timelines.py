"""Compare the game event timelines of two run folders, each from its seed event, and print where they first differ.

Usage: python tools/compare_timelines.py <run folder> <run folder>

Each run's game events (the ones the game raises, not the framework's own such as time_scale or mark) are listed with
the physics steps since the run's first seed event, one a frame under --seed, and their fields. Exit 0 when both lists match, 1 at the first
difference, 2 when a run has no trace, a malformed trace line or no seed event.
"""

import gzip
import json
import sys
from pathlib import Path

GAME_EVENTS = {"warning_on", "warning_off", "own_launch", "missile_end", "damage", "destroyed", "eject", "returned",
               "touchdown", "gear", "part_detached", "ai_launch", "respawned", "respawn_failed"}
SKIP_FIELDS = {"k", "t", "rt", "f"}


def records(folder):
    plain = Path(folder, "trace.jsonl")
    packed = Path(folder, "trace.jsonl.gz")
    if plain.exists():
        lines = plain.read_text(encoding="utf-8").splitlines()
    elif packed.exists():
        with gzip.open(packed, "rt", encoding="utf-8") as f:
            lines = f.read().splitlines()
    else:
        print(f"{folder}: no trace.jsonl or trace.jsonl.gz")
        sys.exit(2)
    for number, line in enumerate(lines, 1):
        try:
            yield json.loads(line)
        except json.JSONDecodeError:
            print(f"{folder}: trace line {number} is not a whole record; compare finished runs only")
            sys.exit(2)


def timeline(folder):
    events = [r for r in records(folder) if r.get("k") == "e"]
    pin = next((r for r in events if r.get("name") == "seed"), None)
    if pin is None:
        print(f"{folder}: no seed event; was it run with --seed?")
        sys.exit(2)
    return pin.get("seed"), [
        f"step {r['f'] - pin['f']} {r['name']} " + " ".join(f"{k}={v}" for k, v in sorted(r.items()) if k not in SKIP_FIELDS | {"name"})
        for r in events if r.get("name") in GAME_EVENTS and r["t"] >= pin["t"]]


def main():
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    (seed_a, a), (seed_b, b) = timeline(sys.argv[1]), timeline(sys.argv[2])
    print(f"seeds {seed_a} and {seed_b}, {len(a)} and {len(b)} game events")
    for i, (x, y) in enumerate(zip(a, b)):
        if x != y:
            print(f"first difference at event {i + 1}:\n  {x}\n  {y}")
            return 1
        print("  " + x)
    if len(a) != len(b):
        longer = a if len(a) > len(b) else b
        print(f"one run has {abs(len(a) - len(b))} more, from: {longer[min(len(a), len(b))]}")
        return 1
    print("same timeline")
    return 0


if __name__ == "__main__":
    sys.exit(main())
