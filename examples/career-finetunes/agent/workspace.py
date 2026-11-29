"""Workspace tools shared by OpenCode (MCP) and Pi, and an isolated real Ubuntu shell."""
import argparse
import json
import os
from pathlib import Path, PureWindowsPath
import subprocess
import sys
import tempfile
import time


HERE = Path(__file__).resolve().parent
TOOLS = {
    "read": ("Read a UTF-8 workspace file with line numbers. Paths start at /work.", {"path": str, "line": int, "count": int}, ["path"]),
    "write": ("Create or replace a workspace file with the supplied text.", {"path": str, "content": str}, ["path", "content"]),
    "edit": ("Replace one unique occurrence of old_text in a workspace file.", {"path": str, "old_text": str, "new_text": str}, ["path", "old_text", "new_text"]),
    "bash": ("Run Ubuntu Bash in the project at /work. Use ls, grep, git diff, python3 and project tests. The workspace persists.", {"command": str}, ["command"]),
}


def linux_path(path):
    path = Path(path).resolve()
    if os.name == "nt":
        if len(path.drive) != 2 or path.drive[1] != ":":
            raise ValueError("The local Ubuntu runner requires a drive-letter workspace")
        return "/mnt/" + path.drive[0].lower() + path.as_posix()[2:]
    return str(path)


def bash(root, command):
    args = ["/bin/bash", linux_path(HERE / "shell.sh"), linux_path(root)]
    if os.name == "nt":
        args = ["wsl.exe", "-d", "Ubuntu", "--exec", *args]
    with tempfile.TemporaryFile() as log:
        proc = subprocess.run(args, input=(command + "\n").encode(), stdout=log, stderr=subprocess.STDOUT, timeout=85)
        log.seek(0)
        output = log.read(32769)
    return proc.returncode, output[:32768].decode("utf-8", "replace") + ("\n[output truncated]" if len(output) > 32768 else "")


def file_path(root, name):
    name = name.replace("\\", "/").removeprefix("/work/")
    p = PureWindowsPath(name)
    if not name or p.is_absolute() or p.drive or p.root or any(
            part in (".", "..") or part.endswith((" ", ".")) or ":" in part or PureWindowsPath(part).is_reserved()
            for part in name.split("/")):
        raise ValueError("Use a relative workspace path or /work/file")
    path = root.joinpath(*p.parts).resolve()
    if not path.is_relative_to(root) or path == root:
        raise ValueError("Path is outside this workspace")
    return path


def tool(root, name, args):
    if name == "bash":
        rc, output = bash(root, args["command"])
        return rc != 0, f"Exit {rc}\n{output}"
    path = file_path(root, args["path"])
    if name == "read":
        if path.stat().st_size > 8_000_000:
            raise ValueError("Use grep or a partial shell read for this file")
        start = max(1, args.get("line", 1))
        count = max(1, min(250, args.get("count", 120)))
        lines = path.read_text(encoding="utf-8-sig").splitlines()
        return False, "\n".join(f"{i + 1}: {lines[i]}" for i in range(start - 1, min(len(lines), start - 1 + count)))[:24000]
    if name == "write":
        content = args["content"]
    else:
        old = args["old_text"]
        content = path.read_text(encoding="utf-8")
        if not old or content.count(old) != 1:
            raise ValueError("old_text must match exactly once")
        content = content.replace(old, args["new_text"], 1)
    if len(content) > 2_000_000:
        raise ValueError("File exceeds the work order's 2 MB limit")
    path.parent.mkdir(exist_ok=True, parents=True)
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", newline="\n", delete=False, dir=path.parent) as tmp:
        tmp.write(content)
    try:
        os.replace(tmp.name, path)
    finally:
        Path(tmp.name).unlink(missing_ok=True)
    return False, f"Saved {path.relative_to(root).as_posix()}"


def invoke(root, audit, name, args):
    start = time.monotonic()
    try:
        _, fields, required = TOOLS[name]
        if set(args) - fields.keys() or not set(required).issubset(args) or any(type(v) is not fields[k] for k, v in args.items()):
            raise ValueError("Arguments do not match this tool's schema")
        failed, result = tool(root, name, args)
    except (OSError, subprocess.SubprocessError, ValueError, TypeError, KeyError) as exc:
        failed, result = True, str(exc)
    event = {"tool": name, "ok": not failed, "seconds": round(time.monotonic() - start, 3),
             "path": args.get("path"), "command": args.get("command"), "result": result[:1500]}
    with audit.open("a", encoding="utf-8") as f:
        f.write(json.dumps(event, ensure_ascii=True) + "\n")
    return {"content": [{"type": "text", "text": result}], "isError": failed}


def schemas():
    return [{"name": k, "description": d, "inputSchema": {"type": "object", "additionalProperties": False,
            "properties": {key: {"type": "string" if t is str else "integer"} for key, t in fields.items()},
            "required": required}} for k, (d, fields, required) in TOOLS.items()]


def main():
    sys.stdin.reconfigure(encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8")
    p = argparse.ArgumentParser()
    p.add_argument("mode", choices=["mcp", "one"])
    p.add_argument("root", type=Path)
    p.add_argument("audit", type=Path)
    p.add_argument("tool", nargs="?")
    a = p.parse_args()
    root, audit = a.root.resolve(), a.audit.resolve()
    if a.mode == "one":
        print(json.dumps(invoke(root, audit, a.tool, json.load(sys.stdin))))
        return
    for line in sys.stdin:
        message = json.loads(line)
        if "id" not in message:
            continue
        reply = {"jsonrpc": "2.0", "id": message["id"]}
        method, params = message["method"], message.get("params", {})
        if method == "initialize":
            reply["result"] = {"protocolVersion": params.get("protocolVersion", "2025-03-26"),
                               "serverInfo": {"name": "SteveBench workspace", "version": "1.0"},
                               "capabilities": {"tools": {}}}
        elif method == "tools/list":
            reply["result"] = {"tools": schemas()}
        elif method == "tools/call":
            reply["result"] = invoke(root, audit, params["name"], params.get("arguments", {}))
        elif method == "ping":
            reply["result"] = {}
        else:
            reply["error"] = {"code": -32601, "message": "Unknown MCP method"}
        print(json.dumps(reply), flush=True)


if __name__ == "__main__":
    main()
