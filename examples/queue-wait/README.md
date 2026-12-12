# Wait for a queue

`wait_queue.py` runs one queue, waits for it to finish and prints one JSON line with the result. It suits a script or tool that needs a single blocking call and a real exit code. A time limit or Ctrl+C asks the queue to stop after its current run, rather than cutting that run short.

Use Python 3.9 or later and the runner that `tools/Install-Local.ps1` installs in this checkout. From the repository root:

```sh
.cache/tools/no-agentic lint "my checks.queue"
python examples/queue-wait/wait_queue.py --timeout 1800 "my checks.queue"
```

After lint passes, the Python command runs `.cache/tools/no-agentic.exe queue <file> --digest` once. It requests UTF-8 output the same way the MCP server does (`NO_AGENTIC_MCP=1`) and keeps both output streams in a temporary file. When the queue exits, it prints:

- `exit_code`: the queue's exit code, which is also the script's own. On Linux and macOS a process killed by a signal reads as a negative number here and as 128 plus the signal number in the shell.
- `output`: the last 4096 bytes of output, decoded as UTF-8. `truncated` is true when there was more.
- `stop_request`: `timeout`, `cancel` or null, and `stop_error` if the stop file couldn't be written.

If `no-agentic` can't start, it prints `exit_code` null with `error` and exits 127.

## Stopping

When `--timeout` seconds pass, or on Ctrl+C (also SIGTERM on Unix), the script writes the queue's stop file, `.agentic/queues/<queue file name>/stop` under the current folder. The queue finishes the run in progress, restores the game, writes its summary and exits with code 2 if another line remains. Ctrl+C goes to the script rather than interrupting the current run.

- The script waits for the queue to exit however long cleanup takes. If the stop file can't be written, it warns on stderr and retries while the queue runs. More runs can start until the write succeeds.
- Use MCP `queue` and `result` instead if the shell can cut the call short. MCP can't retrieve a queue started by this script.
- A stop can arrive as the last run ends, and the queue then exits normally.
- The queue refuses to start while a stop file is there. Check the queue's state and delete the file before running it again.
- The stop file is named after the queue file, so give each queue a distinct file name and run each from one caller at a time.

## Tests

From this folder, `python -B -m unittest -v test_wait_queue` runs the tests against a stand-in CLI. They need no game.
