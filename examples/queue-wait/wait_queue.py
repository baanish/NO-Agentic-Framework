"""Run one queue and print one JSON response after the CLI exits."""

import argparse
from contextlib import suppress
import json
import os
from pathlib import Path
import signal
import subprocess
import tempfile
import time


def main(cli=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--timeout", required=True, type=int, help="seconds until stop request")
    parser.add_argument("queue", type=Path)
    args = parser.parse_args()
    if args.timeout <= 0:
        parser.error("provide a positive timeout")

    if cli is None:
        cli = (Path(__file__).resolve().parents[2] / ".cache/tools/no-agentic.exe",)
    stop = Path(".agentic", "queues", args.queue.name, "stop")
    cancelled = False

    def cancel(*_):
        nonlocal cancelled
        cancelled = True

    signal.signal(signal.SIGINT, cancel)
    signal.signal(signal.SIGTERM, cancel)
    # Keep terminal interrupts away from the CLI during a run and restoration.
    group = (dict(creationflags=subprocess.CREATE_NEW_PROCESS_GROUP) if os.name == "nt"
             else dict(start_new_session=True))
    reason = error = None
    with tempfile.TemporaryFile() as log:
        try:
            child = subprocess.Popen([*cli, "queue", args.queue.absolute(), "--digest"],
                                     env=dict(os.environ, NO_AGENTIC_MCP="1"),
                                     stdout=log, stderr=subprocess.STDOUT, **group)
        except OSError as exc:
            print(json.dumps(dict(exit_code=None, error=str(exc))))
            return 127

        deadline = time.monotonic() + args.timeout
        while child.poll() is None:
            if cancelled or time.monotonic() >= deadline:
                reason = reason or ("cancel" if cancelled else "timeout")
                try:
                    stop.parent.mkdir(parents=True, exist_ok=True)
                    stop.touch(exist_ok=False)
                except OSError as exc:
                    if isinstance(exc, FileExistsError) and stop.is_file():
                        error = None
                        break
                    if error is None:
                        with suppress(OSError):
                            os.write(2, f"Cannot stop queue, retrying: {exc}\n".encode())
                    error = str(exc)
                else:
                    error = None
                    break
            time.sleep(0.1)

        code = child.wait()
        size = log.seek(0, os.SEEK_END)
        log.seek(max(0, size - 4096))
        print(json.dumps(dict(exit_code=code, stop_request=reason, stop_error=error,
                              truncated=size > 4096, output=log.read().decode(errors="replace"))))
        return code if code >= 0 else 128 - code


if __name__ == "__main__":
    raise SystemExit(main())
