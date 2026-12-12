# Run a prepared queue end to end

`lifecycle.py` runs one new queue and prints its summary only when every line ran, passed or measured, and left the game restored. A script can treat the summary on stdout as proof that the whole queue ran cleanly, and any other outcome as a failure.

It needs Python 3.10 or later and the CLI installed in the repository (`.cache/tools/no-agentic`, or another one given with `--cli PATH`). From the repository root:

```sh
python examples/queue-lifecycle/lifecycle.py "checks/ready.queue"
```

## The queue file

- Use a new `.queue` file name in UTF-8. The script refuses a queue that already has state in `.agentic/queues/<file name>/`, so results from an earlier run never count as new ones.
- Put only checks that are ready together in it. Don't edit or start the same queue elsewhere while it runs. The script compares the file before and after the queue runs, not between lines.
- To stop before a run if another program is open, add `--stop-if-running <name>[,<name>...]`. The queue always checks for Nuclear Option and a running Steam game.

## What it does

1. Runs `doctor`, then `status`, and stops unless no game is running and any earlier run was restored.
2. Lints the queue.
3. Runs `queue --stop-on-failure`. The first FAIL or INCONCLUSIVE ends the queue. On a nonzero exit, the script checks the latest `status` and reports the failure instead of printing a receipt. Ctrl+C lets the runner finish restoring.
4. On exit 0, checks `queue.json`: every line in the file ran, each in its own run folder, each PASS or MEASURED, and `status` reports each run restored.
5. Prints the queue's `summary.md` to stdout.

If the previous session has no complete restore record, the script refuses to start. This includes a batch interrupted before it wrote `batch.json`, even after recovery. Check the recovery output before running a scenario separately. A later run with verified restoration gives the script a new record to check.

Successful checks stay quiet. A failed command prints its output to stderr and keeps its exit code. A failed check in the script itself exits 1. The script sets `NO_AGENTIC_UTF8=1` for its child commands to capture stdout as UTF-8 without changing the console code page.

## Tests

From this folder, `python -m unittest -v` runs the tests against a stand-in CLI. They need no game.
