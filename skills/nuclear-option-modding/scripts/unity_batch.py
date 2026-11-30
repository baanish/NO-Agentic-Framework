"""Call one static editor method in a Unity project without its window, and print only what matters from the log.

  python unity_batch.py <project> <Class.Method> [--marker "[mymod]"] [--timeout 900] [-- <more Unity arguments>]

Runs the project's own editor version in batch mode through the Unity CLI (`unity run`, installed by Unity Hub), or
through Unity.exe from the Hub's default folder when the CLI is absent. One editor at a time per project: it refuses
while another editor holds the project, and clears a lock a crashed run left behind. Prints one verdict line, then the
log's compile errors, exceptions and every line containing --marker (your own Debug.Log tag). Exit 0 when the method
returned, 1 when it threw or Unity failed, 2 when the run could not start. Python standard library only.
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

TROUBLE = re.compile(r"error CS\d+|Exception\b|Aborting batchmode|executeMethod (class|method)|will not be loaded|"
                     r"Unable to resolve reference|Scripts have compiler errors|License.*(invalid|failed)", re.I)


def stop(message):
    print(message)
    sys.exit(2)


def editor_version(project):
    path = os.path.join(project, "ProjectSettings", "ProjectVersion.txt")
    if not os.path.isfile(path):
        stop(f"unity_batch: {project} is not a Unity project (no ProjectSettings/ProjectVersion.txt)")
    for line in open(path, encoding="utf-8"):
        if line.startswith("m_EditorVersion:"):
            return line.split(":", 1)[1].strip()
    stop(f"unity_batch: {path} names no m_EditorVersion")


def clear_lock(project):
    lock = os.path.join(project, "Temp", "UnityLockfile")
    if not os.path.exists(lock):
        return
    try:
        os.remove(lock)
    except OSError:
        stop(f"unity_batch: an editor has {project} open (it holds Temp/UnityLockfile); wait for it or close it")
    print("cleared a Temp/UnityLockfile left by a run that did not exit cleanly")


def command(project, method, log, timeout, extra):
    forwarded = ["-executeMethod", method, "-logFile", log] + extra
    cli = shutil.which("unity")
    if cli:
        return [cli, "run", project, "--timeout", str(timeout), "--no-banner", "--"] + forwarded
    version = editor_version(project)
    exe = os.path.join(os.environ.get("ProgramFiles", r"C:\Program Files"), "Unity", "Hub", "Editor", version, "Editor", "Unity.exe")
    if not os.path.isfile(exe):
        stop(f"unity_batch: no `unity` CLI on PATH and no editor at {exe}; install Unity {version} through Unity Hub")
    return [exe, "-batchmode", "-quit", "-projectPath", project] + forwarded


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("project")
    parser.add_argument("method", help="a static method, Namespace.Class.Method")
    parser.add_argument("--marker", action="append", default=[], help="print log lines containing this text (repeatable)")
    parser.add_argument("--timeout", type=int, default=900, help="seconds before the editor is stopped (default 900)")
    parser.add_argument("--max-lines", type=int, default=60)
    own, extra = sys.argv[1:], []
    if "--" in own:
        own, extra = own[:own.index("--")], own[own.index("--") + 1:]
    args = parser.parse_args(own)

    project = os.path.abspath(args.project)
    version = editor_version(project)
    clear_lock(project)
    logs = os.path.join(project, "Logs")
    os.makedirs(logs, exist_ok=True)
    log = os.path.join(logs, f"batch-{args.method.split('.')[-1]}-{time.strftime('%Y%m%d-%H%M%S')}.log")
    run = command(project, args.method, log, args.timeout, extra)

    started = time.monotonic()
    try:
        done = subprocess.run(run, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=args.timeout + 60)
        code, said = done.returncode, (done.stdout + done.stderr).strip()
    except subprocess.TimeoutExpired:
        code, said = 124, f"no exit within {args.timeout + 60} s"
    seconds = int(time.monotonic() - started)

    lines = open(log, encoding="utf-8", errors="replace").read().splitlines() if os.path.isfile(log) else []
    trouble = list(dict.fromkeys(line.strip() for line in lines if TROUBLE.search(line)))
    marked = [line.strip() for line in lines if any(m in line for m in args.marker)]
    verdict = "OK" if code == 0 else "FAILED"
    print(f"{verdict} {args.method} on Unity {version} in {seconds} s (exit {code}), {len(trouble)} error lines; log {log}")
    if code != 0 and said:
        print(said.splitlines()[-1][:400])
    shown = list(dict.fromkeys(trouble + marked))
    for line in shown[:args.max_lines]:
        print(line[:400])
    if len(shown) > args.max_lines:
        print(f"... {len(shown) - args.max_lines} more lines in the log")
    if not lines:
        print("Unity wrote no log: it did not start (check the licence and the editor install)")
    sys.exit(0 if code == 0 else 1)


if __name__ == "__main__":
    main()
