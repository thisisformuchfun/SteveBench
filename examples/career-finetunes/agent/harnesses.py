"""Run the installed, unmodified Pi and OpenCode CLIs with a persistent private session."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import threading
import time

from workspace import HERE, schemas


def write_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2), encoding="utf-8")


def installed(kind):
    npm = Path(os.environ.get("APPDATA", ".")) / "npm/node_modules"
    direct = shutil.which(kind + ".exe") or (shutil.which(kind) if os.name != "nt" else None)
    if direct:
        return [direct]
    if kind == "opencode":
        for variant in ("opencode-windows-x64", "opencode-windows-x64-baseline"):
            exe = npm / "opencode-ai/node_modules" / variant / "bin/opencode.exe"
            if exe.is_file():
                return [str(exe)]
    elif kind == "pi" and shutil.which("node"):
        for package in ("@earendil-works/pi-coding-agent","@mariozechner/pi-coding-agent",
                        "openclaw/node_modules/@mariozechner/pi-coding-agent"):
            entry = npm / package / "dist/cli.js"
            if entry.is_file():
                return [shutil.which("node"), str(entry)]
    raise FileNotFoundError(f"Could not locate the {kind} CLI on this machine")


class Harness:
    def __init__(self, kind, state, workspace, model, url, context, output_limit, thinking):
        self.kind, self.state, self.work, self.model = kind, state, workspace, model
        self.exe = installed(kind)
        self.session = None
        self.cwd = state / "client"
        self.cwd.mkdir(parents=True)
        self.audit = state / "tool-calls.jsonl"
        # Only the workspace tools can open the checkout. The CLI's project and profiles live outside it.
        self.env = {k:v for k,v in os.environ.items() if k.upper() in {
            "SYSTEMROOT","WINDIR","SYSTEMDRIVE","PATH","PATHEXT","COMSPEC","NUMBER_OF_PROCESSORS","PROCESSOR_ARCHITECTURE",
            "USERPROFILE","LOCALAPPDATA","APPDATA","TEMP","TMP","LANG","TERM","PROGRAMFILES","PROGRAMFILES(X86)"}}
        self.env.update(NO_COLOR="1",NO_PROXY="localhost,127.0.0.1",PYTHONIOENCODING="utf-8")
        self.version = subprocess.check_output([*self.exe,"--version"], env=self.env, text=True, encoding="utf-8",
                                               errors="replace", timeout=35).strip()
        worker = str(HERE / "workspace.py")
        if kind == "pi":
            agent_dir = state / "pi"
            self.env.update(PI_CODING_AGENT_DIR=str(agent_dir), PI_OFFLINE="1", STEVEBENCH_PI_TOOLS=str(state/"tools.json"))
            write_json(state/"tools.json", dict(python=sys.executable, worker=worker, workspace=str(workspace),
                                               audit=str(self.audit), tools=schemas()))
            write_json(agent_dir/"models.json", {"providers":{"steve":{"baseUrl":url,"api":"openai-completions",
                "apiKey":"local","models":[{"id":model,"name":model,"reasoning":thinking!="off","input":["text"],
                "contextWindow":context,"maxTokens":output_limit,
                "compat":{"supportsDeveloperRole":False,"supportsStore":False,"maxTokensField":"max_tokens"}}]}}})
            self.base = [*self.exe,"--offline","-p","--mode","json","--provider","steve","--model",model,
                "--no-tools","--no-extensions","--no-skills","--no-themes","--no-prompt-templates",
                "-e",str(HERE/"pi-extension.mjs"),"--session",str(state/"pi-session.jsonl")]
            if thinking == "off":
                self.base += ["--thinking","off"]
        else:
            cfg = state / "opencode.json"
            for variable, subpath in (("XDG_CONFIG_HOME","config"),("XDG_DATA_HOME","data"),
                                      ("XDG_STATE_HOME","state"),("XDG_CACHE_HOME","cache")):
                self.env[variable] = str(state/subpath)
            self.env.update(OPENCODE_CONFIG=str(cfg),OPENCODE_CONFIG_DIR=str(state/"config"),
                OPENCODE_DISABLE_MODELS_FETCH="1", OPENCODE_DISABLE_AUTOUPDATE="1",OPENCODE_DISABLE_DEFAULT_PLUGINS="1",
                OPENCODE_DISABLE_PROJECT_CONFIG="1",OPENCODE_DISABLE_CLAUDE_CODE="1",OPENCODE_DISABLE_EXTERNAL_SKILLS="1")
            permissions = {"*":"deny","work_*":"allow"}
            ident = "steve/" + model
            write_json(cfg, {"model":ident,"small_model":ident,"enabled_providers":["steve"],"share":"disabled",
                "snapshot":False,"autoupdate":False,"permission":permissions,"provider":{"steve":{
                "npm":"@ai-sdk/openai-compatible","name":"SteveBench Unsloth","options":{"baseURL":url,"apiKey":"local"},
                "models":{model:{"name":model,"tool_call":True,"limit":{"context":context,"output":output_limit}}}}},
                "agent":{"build":{"permission":permissions},"title":{"disable":True},"summary":{"disable":True}},
                "mcp":{"work":{"type":"local","enabled":True,"timeout":90000,
                    "command":[sys.executable,"-I","-B",worker,"mcp",str(workspace),str(self.audit)]}}})
            self.base = [*self.exe,"run","--pure","--format","json","--model",ident,"--agent","build"]

    def turn(self, stage_dir, prompt, timeout, cancel_file=None):
        args = self.base.copy()
        if self.kind == "opencode" and self.session:
            args += ["--session",self.session]
        stage_dir.mkdir(parents=True)
        audit_at = self.audit.stat().st_size if self.audit.exists() else 0
        errors = []
        session_ids = set()
        started = time.monotonic()
        with (stage_dir/"stderr.log").open("wb") as stderr, (stage_dir/"events.jsonl").open("w",encoding="utf-8") as events:
            p = subprocess.Popen(args, cwd=self.cwd, env=self.env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                 stderr=stderr, creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
            def read_events():
                for raw in p.stdout:
                    try:
                        ev = json.loads(raw)
                    except (ValueError,UnicodeError):
                        errors.append(raw.decode("utf-8","replace")[:350])
                        continue
                    kind = ev.get("type")
                    if ev.get("sessionID"):
                        session_ids.add(ev["sessionID"])
                    if kind=="session" and ev.get("id"):
                        session_ids.add(ev["id"])
                    if kind=="error":
                        errors.append(json.dumps(ev.get("error",ev))[:800])
                    if kind=="message_end" and ev.get("message",{}).get("role")=="assistant":
                        if message := ev["message"].get("errorMessage"):
                            errors.append(str(message)[:800])
                    elif kind not in ("error","step_start","step_finish","text","tool_use","session","tool_execution_start","tool_execution_end"):
                        continue
                    events.write(json.dumps(ev,ensure_ascii=True)+"\n")
                    events.flush()
            reader = threading.Thread(target=read_events,daemon=True)
            reader.start()
            failure = None
            try:
                try:
                    p.stdin.write(prompt.encode("utf-8"))
                except BrokenPipeError:
                    pass
                finally:
                    p.stdin.close()
                while p.poll() is None:
                    if cancel_file and cancel_file.exists():
                        failure = "cancelled"
                        break
                    if time.monotonic()-started > timeout:
                        failure = "wall-time limit"
                        break
                    time.sleep(.2)
            finally:
                if p.poll() is None:
                    if os.name=="nt":
                        subprocess.run(["taskkill.exe","/PID",str(p.pid),"/T","/F"],capture_output=True,timeout=12)
                    if p.poll() is None:
                        p.kill()
                p.wait(timeout=15)
                reader.join(timeout=10)
                p.stdout.close()
        if self.session and session_ids and session_ids != {self.session}:
            failure = "harness changed session identity"
        if len(session_ids)==1:
            self.session = next(iter(session_ids))
        elif len(session_ids)>1:
            failure = "ambiguous harness session identity"
        if self.audit.exists():
            with self.audit.open("rb") as stream:
                stream.seek(audit_at)
                calls = [json.loads(line) for line in stream if line.strip()]
        else:
            calls = []
        return {"exit_code":p.returncode, "session":self.session, "failure":failure,
                "errors":errors[-4:], "seconds":round(time.monotonic()-started,2), "tools":calls}
