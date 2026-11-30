"""Borrow Codex's computer-use MCP server (cua_repl) for one js call. Unofficial; see docs/WRITING-SCENARIOS.md.
  python tools/codex_cu_probe.py <code.js> --allow <app> [--allow <app> ...] [--out <prefix>]
Reads the newest unified-computer-use .mcp.json entry Codex installed, enables the computer surface, runs the code,
prints text output and saves images. The app's consent prompt is accepted only for an app named by --allow (the
prompt's whole app id or display name, any case, never part of one); every other prompt is declined."""
import argparse, base64, glob, json, os, subprocess, sys, threading

ap = argparse.ArgumentParser()
ap.add_argument("code")
ap.add_argument("--allow", action="append", default=[])
ap.add_argument("--out", default=os.path.join(os.getcwd(), ".cache", "cua_out"))
args = ap.parse_args()

entry_files = sorted(glob.glob(os.path.expandvars(r"%USERPROFILE%\.codex\plugins\cache\openai-bundled\unified-computer-use\*\.mcp.json")))
if not entry_files:
    sys.exit("Codex's unified-computer-use plugin is not installed")
spec = json.load(open(entry_files[-1], encoding="utf-8"))["mcpServers"]["cua_repl"]
env = dict(os.environ)
env.update(spec.get("env", {}))
env["CUA_REPL_ENABLED_SURFACES"] = "computer"
env.pop("NODE_REPL_TRUSTED_SERVICES", None)  # the launcher builds the computer surface's own service map
env.pop("CODEX_WINDOWS_REGISTERED_CORE", None)  # set, it makes the kernel demand the installed app's own launch
code = open(args.code, encoding="utf-8").read()

p = subprocess.Popen([spec["command"], *spec["args"]], env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
threading.Thread(target=lambda: [sys.stderr.write("[server] " + l.decode("utf-8", "replace")) for l in p.stderr], daemon=True).start()

def send(msg):
    p.stdin.write((json.dumps(msg) + "\n").encode()); p.stdin.flush()

def allowed(params):
    meta = params.get("_meta", {})
    names = [str(meta.get("tool_params", {}).get("app", ""))] + [str(d.get("value", "")) for d in meta.get("tool_params_display", [])]
    return any(a.casefold() == n.casefold() for a in args.allow for n in names if n)

def wait(i):
    for line in p.stdout:
        try:
            m = json.loads(line)
        except ValueError:
            continue
        if m.get("method") == "elicitation/create":
            params = m.get("params", {})
            ok = allowed(params)
            print(("accepted: " if ok else "declined: ") + params.get("message", ""))
            send({"jsonrpc": "2.0", "id": m["id"], "result": {"action": "accept", "content": {}} if ok else {"action": "decline"}})
            continue
        if m.get("id") == i:
            return m

send({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "capabilities": {"elicitation": {}}, "clientInfo": {"name": "codex-cu-probe", "version": "0"}}})
wait(1)
send({"jsonrpc": "2.0", "method": "notifications/initialized"})
send({"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "js", "arguments": {"code": code}}})
r = wait(2)
if "error" in r:
    print("error:", json.dumps(r["error"]))
n = 0
for c in r.get("result", {}).get("content", []):
    if c.get("type") == "text":
        t = c["text"]
        print(t if len(t) < 1500 else "[first-use docs trimmed]\n" + t[-1500:])
    elif c.get("type") == "image":
        n += 1
        path = f"{args.out}_{n}.png"
        open(path, "wb").write(base64.b64decode(c["data"]))
        print("image:", path)
p.terminate()
