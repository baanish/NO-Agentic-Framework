# Run a prepared queue end to end

`lifecycle.py` runs one new queue and prints its summary only when every line ran, passed or measured, and left the game restored. A script can treat the summary on stdout as proof that the whole queue ran cleanly, and any other outcome as a failure.

It needs Python 3.10 or later and the CLI installed in the repository (`.cache/tools/no-agentic`, or another one given with `--cli PATH`). From the repository root:

```sh
python examples/queue-lifecycle/lifecycle.py "checks/ready.queue"
```

## The queue file

- Use a new `.queue` file name in UTF-8. The script refuses a queue that already has state in `.agentic/queues/<file name>/`, so results from an earlier run never count as new ones.
- Put only lines you expect to pass together in it. Don't edit the file while the script runs, and don't run the queue from anywhere else at the same time. The script stops if the file changes.

## What it does

1. Runs `doctor`, then `status`, and stops unless no game is running and any earlier run was restored.
2. Lints the queue.
3. Runs the queue and waits for it. If the queue exits nonzero, the script exits with the same code without checking further. The queue may still have run lines after a failed one. Check `status` yourself after a failed queue.
4. On exit 0, checks `queue.json`: every line in the file ran, each in its own run folder, each PASS or MEASURED, and `status` reports each run restored.
5. Prints the queue's `summary.md` to stdout.

Command output and errors go to stderr. A failed check in the script itself exits 1.

## Tests

From this folder, `python -m unittest -v` runs the tests against a stand-in CLI. They need no game.
