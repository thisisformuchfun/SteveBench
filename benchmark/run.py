"""Run the same six one-shot designs with an installed Pi or OpenCode harness."""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
import http.client
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from urllib.request import urlopen

import judge
from harnesses import Harness, installed
from inference import Inference, check_served_model, local_address
from workspace import bash

HERE = Path(__file__).resolve().parent
AGENT = HERE.parent / "examples/career-finetunes/agent"
sys.path.insert(0,str(AGENT.parent))
import pilot

SUITE = json.loads((HERE/"suite.json").read_text())
PROTOCOL = SUITE["protocol"]
CASES = SUITE["cases"]
INSTRUCTION = "One prototype, one brief. Use the workspace tools to build and check the requested file. Your saved artifact is the submission.\n\n"


def digest(path):
    with path.open("rb") as data:
        return hashlib.file_digest(data,"sha256").hexdigest()


def fingerprint():
    inputs = [HERE/"suite.json", HERE/"judge.py", *(HERE/"cases"/c["id"]/"README.md" for c in CASES)]
    pieces = [INSTRUCTION, *(p.relative_to(HERE).as_posix()+" "+digest(p) for p in inputs)]
    return hashlib.sha256("\n".join(pieces).encode()).hexdigest()


def save(path,data):
    tmp=path.with_suffix(".tmp")
    tmp.write_text(json.dumps(data,indent=2,allow_nan=False)+"\n",encoding="utf-8")
    os.replace(tmp,path)


def utc():
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


def gpu_info():
    try:
        result=subprocess.check_output(["nvidia-smi","--query-gpu=name,memory.total","--format=csv,noheader,nounits"],text=True,timeout=8)
        return result.strip().splitlines()
    except (OSError,subprocess.SubprocessError): return []


def process_vram(pid):
    """WDDM reports per-process dedicated allocations even when nvidia-smi prints N/A."""
    if os.name!="nt": return None
    query=("Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory | "
           f"Where-Object Name -like 'pid_{int(pid)}_*' | Measure-Object DedicatedUsage -Maximum | "
           "Select-Object -ExpandProperty Maximum")
    try:
        raw=subprocess.check_output(["powershell.exe","-NoProfile","-NonInteractive","-Command",query],
                                    stderr=subprocess.DEVNULL,text=True,timeout=12).strip()
        return int(raw) if raw else None
    except (OSError,ValueError,subprocess.SubprocessError): return None


@contextmanager
def server(root,weights,alias,components,out,meta):
    runtime=root/"runtime/unsloth-b12776"
    binary=runtime/"llama-server.exe"
    if not binary.is_file(): raise FileNotFoundError("Set --model-home to the library containing runtime/unsloth-b12776/llama-server.exe.")
    with socket.socket() as sock:
        sock.bind(("127.0.0.1",0))
        port=sock.getsockname()[1]
    url=f"http://127.0.0.1:{port}/v1"
    torch=Path.home()/".unsloth/studio/unsloth_studio/Lib/site-packages/torch/lib"
    env=dict(os.environ,PATH=str(torch)+os.pathsep+os.environ["PATH"])
    for key in ("LLAMA_API_KEY","LLAMA_ARG_API_KEY_FILE"): env.pop(key,None)
    flags=["--ctx-size",str(PROTOCOL["context"]),"--parallel","1","--jinja","--flash-attn","on",
           "--cache-type-k","q8_0","--cache-type-v","q8_0","--fit","on","--fit-target","1536",
           "--fit-ctx",str(PROTOCOL["context"]),"--no-context-shift","--no-warmup","--temp","0",
           "--reasoning-budget",str(PROTOCOL["reasoning_tokens"]),
           "--batch-size","512","--ubatch-size","128","--threads","8","--no-webui","--no-agent","-lv","4"]
    meta.update(backend="Unsloth llama.cpp b12776",settings=flags,weight_sha256=digest(weights),
                weight_bytes=weights.stat().st_size,components={k:digest(v) for k,v in components.items()})
    args=[str(binary),"-m",str(weights),"--alias",alias,"--host","127.0.0.1","--port",str(port),*flags]
    for role,path in components.items(): args.extend(["--"+role,str(path)])
    log=out/"server.log"
    with log.open("wb") as stream:
        proc=subprocess.Popen(args,env=env,stdout=stream,stderr=subprocess.STDOUT,creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
        try:
            deadline=time.monotonic()+240
            while time.monotonic()<deadline:
                if proc.poll() is not None: raise RuntimeError("Unsloth exited during loading. See "+str(log))
                try:
                    with urlopen(url[:-3]+"/health",timeout=2) as resp:
                        if resp.status==200: break
                except OSError: pass
                time.sleep(1)
            else: raise TimeoutError("Model load timed out. See "+str(log))
            with urlopen(url[:-3]+"/props",timeout=10) as response: props=json.load(response)
            effective=props.get("default_generation_settings",{}).get("n_ctx")
            if effective!=PROTOCOL["context"]: raise ValueError(f"Server context {effective} does not match the frozen protocol.")
            meta["server_context"]=effective
            meta["dedicated_gpu_bytes"]=process_vram(proc.pid)
            text=log.read_text(encoding="utf-8",errors="replace")
            layer=re.findall(r"offloaded (\d+)/(\d+) layers to GPU",text)
            if layer: meta["gpu_layers"]=[int(n) for n in layer[-1]]
            yield url
        finally:
            proc.terminate()
            try: proc.wait(timeout=30)
            except subprocess.TimeoutExpired: proc.kill();proc.wait()


def run_cases(endpoint,alias,harness,out,meta,cancel):
    check_served_model(endpoint,alias)
    receipt={"schema":"stevebench-rd-run/1","suite":SUITE["id"],"suite_sha256":fingerprint(),"started":utc(),
             "model":alias,"harness":harness,"protocol":PROTOCOL,"hardware":gpu_info(),"inference":meta,
             "runner_sha256":{p.name:digest(p) for p in [HERE/"run.py",*(AGENT/n for n in ("harnesses.py","inference.py","workspace.py","shell.sh","pi-extension.mjs"))]},
             "status":"running","cases":[]}
    path=out/"receipt.json"
    save(path,receipt)
    try:
        for case in CASES:
            if cancel and cancel.exists(): raise KeyboardInterrupt
            cell=out/case["id"]
            work=cell/"workspace"
            work.mkdir(parents=True)
            brief=HERE/"cases"/case["id"]/"README.md"
            shutil.copyfile(brief,work/"README.md")
            prompt=INSTRUCTION+brief.read_text(encoding="utf-8")
            print(f"{alias} / {harness} / {case['id']} — {case['title']}",flush=True)
            with Inference(endpoint,alias,PROTOCOL["output_tokens"],PROTOCOL["requests"],PROTOCOL["seconds"]) as meter:
                client=Harness(harness,cell/"client",work,alias,meter.url,PROTOCOL["context"],PROTOCOL["output_tokens"],"model")
                receipt["harness_version"]=client.version
                turn=client.turn(cell/"turn",prompt,PROTOCOL["seconds"],cancel)
                reqs=meter.snapshot(0)
            if turn["failure"]=="cancelled": raise KeyboardInterrupt
            valid=bool(reqs) and all(r["tools"] and r["returned_model"]==alias and not r["error"] for r in reqs)
            time_limit=turn["failure"]=="wall-time limit"
            # A timed-out final stream may be cancelled by the client. At least one verified
            # response must establish that the intended model actually received this instance.
            if time_limit and reqs:
                valid=any(r["returned_model"]==alias and r["tools"] for r in reqs) and all(r["returned_model"] in (None,alias) for r in reqs)
            at_limit=len(reqs)>=PROTOCOL["requests"] and valid
            infrastructure=(not valid or (turn["failure"] and not time_limit) or ((turn["exit_code"] or turn["errors"]) and not (time_limit or at_limit)))
            record={"id":case["id"],"prompt_sha256":hashlib.sha256(prompt.encode()).hexdigest(),
                    "seconds":turn["seconds"],"requests":len(reqs),"tools":len(turn["tools"]),
                    "peak_input":max((r["input_tokens"] or 0 for r in reqs),default=0),
                    "output_tokens":sum(r["output_tokens"] or 0 for r in reqs),
                    "stop":"time limit" if time_limit else "request limit" if at_limit else "output limit" if reqs and reqs[-1]["finish"]=="length" else "finished"}
            submission=cell/"submission"
            submission.mkdir()
            artifact=work/case["artifact"]
            if judge.regular(artifact,262144):
                saved=submission/case["artifact"]
                shutil.copyfile(artifact,saved)
                record["artifact_sha256"]=digest(saved)
            if infrastructure:
                record.update(status="infrastructure",stop="infrastructure")
                print(f"  Infrastructure error. {turn['failure'] or turn['errors'] or [r['error'] for r in reqs]}",flush=True)
            else:
                checks=judge.grade(case,submission)
                record.update(status="resolved" if all(checks.values()) else "failed",checks=checks)
                print(f"  {record['status']} · {sum(checks.values())}/5 checks · {record['requests']} requests",flush=True)
            receipt["cases"].append(record)
            save(path,receipt)
        receipt["status"]="complete" if all(c["status"]!="infrastructure" for c in receipt["cases"]) else "incomplete"
    except KeyboardInterrupt:
        receipt["status"]="cancelled"
    except Exception:
        receipt["status"]="incomplete"
        raise
    finally:
        receipt["ended"]=utc()
        save(path,receipt)
    return receipt["status"]=="complete"


def main():
    p=argparse.ArgumentParser(description=__doc__)
    group=p.add_mutually_exclusive_group()
    group.add_argument("--endpoint",help="Existing loopback OpenAI-compatible server, configured for 131072 tokens")
    group.add_argument("--weights",type=Path,help="GGUF to serve with the pinned Unsloth runtime")
    group.add_argument("--models",nargs="+",help="Installed Unsloth profile keys")
    p.add_argument("--server-model",help="Exact endpoint model ID or alias for --weights")
    p.add_argument("--harness",choices=["pi","opencode"],default="pi")
    p.add_argument("--model-home",type=Path,default=pilot.default_model_home())
    p.add_argument("--out",type=Path)
    p.add_argument("--cancel-file",type=Path)
    p.add_argument("--list",action="store_true")
    a=p.parse_args()
    if a.endpoint and not a.server_model: p.error("--endpoint needs --server-model")
    if a.server_model and not (a.weights or a.endpoint): p.error("--server-model requires --weights or --endpoint")
    roster=pilot.profiles(a.model_home) if a.list or not (a.weights or a.endpoint) else {}
    if a.list:
        print(json.dumps([{"key":k,"name":v["name"],"ready":not pilot.missing(v)} for k,v in roster.items() if k in pilot.ALIASES and k!="laya"]))
        return 0
    installed(a.harness)
    out=(a.out or Path(os.environ.get("LOCALAPPDATA",Path.home()))/"SteveBench/rd-runs"/datetime.now().strftime("%Y%m%d-%H%M%S-%f")).resolve()
    out.mkdir(parents=True,exist_ok=False)
    cancel=a.cancel_file or out/"cancel"
    rc,check=bash(out,"command -v python3 && echo 'int main(void){return 0;}' | cc -x c -o /tmp/cc-check - && /tmp/cc-check && test ! -e /mnt/c")
    if rc: p.error("The isolated Ubuntu workspace requires cc and python3. "+check[-350:])
    print(f"Run folder: {out}",flush=True)
    keys=a.models or (["external"] if a.endpoint or a.weights else ["qfn"])
    success=True
    for key in keys:
        if cancel.exists(): return 2
        target=out if len(keys)==1 else out/key
        target.mkdir(exist_ok=True)
        meta={}
        if a.endpoint:
            host,port,path=local_address(a.endpoint)
            conn=http.client.HTTPConnection(host,port,timeout=8)
            try:
                conn.request("GET",path.removesuffix("/v1")+"/props")
                reply=conn.getresponse()
                payload=reply.read(800000)
                ctx=json.loads(payload).get("default_generation_settings",{}).get("n_ctx") if reply.status==200 else None
            except (ValueError,OSError): ctx=None
            finally: conn.close()
            if ctx is not None and ctx!=PROTOCOL["context"]: p.error(f"Server reports {ctx} context tokens. Protocol requires 131072.")
            meta.update(backend="External loopback server",server_context=ctx)
            success=run_cases(a.endpoint,a.server_model,a.harness,target,meta,cancel) and success
        else:
            components={}
            if a.weights: weight,alias=a.weights,a.server_model or a.weights.stem
            else:
                if key not in roster or key not in pilot.ALIASES or key=="laya": p.error("Unknown generative profile: "+key)
                pilot.verify({key:roster[key]})
                files=roster[key]["files"]
                weight,alias=Path(files["model"]["local"]),pilot.ALIASES[key]
                components={role:Path(item["local"]) for role,item in files.items() if role in ("lora","ple")}
            with server(a.model_home,weight,alias,components,target,meta) as endpoint:
                success=run_cases(endpoint,alias,a.harness,target,meta,cancel) and success
    return 0 if success else 2


if __name__=="__main__":
    sys.exit(main())
