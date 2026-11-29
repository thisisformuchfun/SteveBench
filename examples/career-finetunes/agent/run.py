"""SteveBench agent work orders, driven by the actual Pi and OpenCode coding harnesses."""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
from itertools import product
import json
import os
from pathlib import Path
import shutil
import sys
import tempfile

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
import pilot
from harnesses import Harness, installed
from inference import Inference, check_served_model
from jobs import KitJob, from_pack
from work_order import VERSION, begin_checkout, save_diff
from workspace import bash


def save(path, obj):
    temp = path.with_suffix(path.suffix + ".tmp")
    temp.write_text(json.dumps(obj, indent=2) + "\n", encoding="utf-8")
    os.replace(temp, path)


def summary(run, plan):
    lines = ["# SteveBench agent results", "",
        f"Work order `{plan['work_order']}` · seed {plan['seed']} · "
        f"{plan['context']:,} harness context · {plan['briefing']} evidence · thinking {plan['thinking']}.",
        "The existing endpoint owns its inference settings." if plan.get("endpoint") else "The workbench starts the local Unsloth model with the saved preset.", "",
        "| Model | Harness | Work order | Status | Whole job | Accepted / graded updates | First failed update | Unsupported commitments | Output-limit stops | Tool calls | Largest measured input |",
        "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |"]
    if plan["work_order"] == VERSION:
        lines.insert(3, f"The project contains {plan['records']:,} archived records.")
    if plan.get("operator_note"):
        lines[2:2]=[plan["operator_note"], ""]
    for cell in plan["cells"]:
        stages = cell["stages"]
        graded = [s for s in stages if s.get("grade") is not None]
        total = cell.get("job_updates", 4 if plan["work_order"] == VERSION else None)
        failed = next((s["stage"] for s in graded if not s["grade"]["accepted"]), None)
        whole = ("failed" if failed else "passed") if len(graded)==total else "incomplete"
        usage = [r["input_tokens"] for s in stages for r in s["requests"] if r["input_tokens"] is not None]
        lines.append(f"| {cell['model']} | {cell['harness']} {cell.get('version','')} | {cell.get('job','kit-release')} | {cell['status']} | "
                     f"{whole} | {sum(s['grade']['accepted'] for s in graded)}/{len(graded)} | {failed or '—'} | "
                     f"{sum(len(s['grade'].get('flags',[]))+int(s['grade'].get('premature_shipment',False)) for s in graded)} | "
                     f"{sum(r.get('finish') in ('length','max_tokens') for s in stages for r in s['requests'])} | "
                     f"{sum(len(s['tools']) for s in stages)} | {format(max(usage),',') if usage else 'unreported'} |")
    lines += ["", "Kit releases are graded on six handoff fields and 12 executable test vectors in a clean checkout. "
              "Imported work orders use the desktop Studio grader. Unavailable or interrupted updates are ungraded.", "",
              "| Model and harness | Update | Handoff fields | Code tests | Successful / attempted tools | Seconds |",
              "| --- | --- | --- | --- | --- | --- |"]
    for cell in plan["cells"]:
        for s in cell["stages"]:
            g = s.get("grade")
            fields=(f"{sum(g['handoff'].values())}/{len(g['handoff'])}" if g else "ungraded")
            code=(f"{sum(g['code_checks'])}/{len(g['code_checks'])}" if g and g['code_checks'] else "—")
            lines.append(f"| {cell['model']} / {cell['harness']} | {s['stage']} {s['title']} | "
                         f"{fields} | {code} | "
                         f"{sum(t['ok'] for t in s['tools'])}/{len(s['tools'])} | {s['seconds']:.1f} |")
    lines += ["", "The saved run.json includes per-request token usage, model identity, session IDs, tool events, "
              "budget terminations and hashes for the submitted artifacts. Each case directory has the checkout, events and frozen submissions.", ""]
    tmp = run/"RESULTS.tmp"
    tmp.write_text("\n".join(lines), encoding="utf-8")
    os.replace(tmp,run/"RESULTS.md")


@contextmanager
def model_endpoint(args, selected, temp, plan, run):
    if args.endpoint:
        check_served_model(args.endpoint, args.server_model)
        yield args.endpoint
        return
    pilot.verify(selected)
    try:
        with pilot.router(args,selected,temp) as (endpoint,_,ini):
            plan["unsloth_preset"] = ini.read_text()
            plan["unsloth_build"] = (args.qfn/"runtime/unsloth-b12776/BUILD_INFO.txt").read_text()
            yield endpoint
    finally:
        if (temp/"router.log").is_file():
            shutil.copyfile(temp/"router.log",run/"unsloth.log")


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--models", nargs="+", help="Local profile keys. Defaults to qfn.")
    p.add_argument("--endpoint", help="Use a running loopback model server at this base URL")
    p.add_argument("--server-model", help="Exact model ID advertised by --endpoint")
    p.add_argument("--harness", nargs="+", choices=["opencode","pi"], default=["opencode","pi"])
    p.add_argument("--context", type=int, choices=[32768,65536,131072,262144,1000000], default=131072)
    p.add_argument("--thinking", choices=["model","on","off"], default="model")
    p.add_argument("--briefing", choices=["archive","files"], default="files")
    p.add_argument("--records", type=int, default=1536)
    p.add_argument("--seed", type=int, default=1701)
    p.add_argument("--output-tokens", type=int, default=4096)
    p.add_argument("--steps", type=int, default=16, help="Maximum model requests per update")
    p.add_argument("--timeout", type=int, help="Maximum wall seconds per update (1200 for files, 5400 for full archive)")
    p.add_argument("--stages", type=int, choices=range(1,7), help="Optional update limit per work order")
    p.add_argument("--pack", type=Path, help="Run an existing native SteveBench studio/1 pack with tools")
    p.add_argument("--job", help="Run one job ID from the Studio pack's --studio-check manifest")
    p.add_argument("--port", type=int, default=8906)
    p.add_argument("--qfn", type=Path, default=pilot.default_model_home())
    p.add_argument("--list", action="store_true")
    p.add_argument("--out", type=Path, help="New results directory")
    p.add_argument("--cancel-file",type=Path)
    args=p.parse_args()
    if args.timeout is None:
        args.timeout=5400 if args.briefing=="archive" else 1200
    args.agent_profile=True
    args.qfn=args.qfn.resolve()
    if bool(args.endpoint) != bool(args.server_model):
        p.error("Supply --endpoint and --server-model together")
    if args.endpoint and (args.models or args.thinking!="model"):
        p.error("The existing endpoint selects its model and reasoning settings. Use --server-model and --thinking model.")
    roster={} if args.endpoint and not args.list else pilot.profiles(args.qfn)
    if args.list:
        print(json.dumps([{"key":k,"name":v["name"],"ready":not pilot.missing(v)} for k,v in roster.items() if k!="laya"]))
        return 0
    args.models=["local"] if args.endpoint else args.models or ["qfn"]
    if (not 32<=args.records<=35000 or not 1<=args.steps<=100 or not 128<=args.output_tokens<=16384
            or not 1<=args.port<=65535 or not 10<=args.timeout<=10800 or args.seed<0):
        p.error("Check the record, generation, time and port budgets")
    if args.context==1000000 and not args.endpoint and set(args.models)!={"qfn"}:
        p.error("The local one-million-token extended profile is defined for qfn only")
    if args.pack and args.briefing=="archive":
        p.error("Imported Studio jobs supply their own evidence files. Use --briefing files.")
    if args.job and not args.pack:
        p.error("--job requires --pack")
    if len(set(args.models))!=len(args.models) or len(set(args.harness))!=len(args.harness):
        p.error("Choose distinct models and harnesses")
    selected={}
    aliases={"local":args.server_model} if args.endpoint else pilot.ALIASES
    for key in args.models:
        if args.endpoint:
            selected[key]={"name":args.server_model,"endpoint":args.endpoint}
            continue
        if key=="laya" or key not in roster or key not in pilot.ALIASES:
            p.error(f"A generative profile is required: {key}")
        if missing:=pilot.missing(roster[key]):
            p.error(f"{key} awaits {', '.join(missing)}")
        selected[key]=roster[key]
    for kind in args.harness:
        installed(kind)
    run=(args.out or Path(os.environ["LOCALAPPDATA"])/"SteveBench/agent-runs"/datetime.now().strftime("%Y%m%d-%H%M%S-%f")).resolve()
    run.mkdir(parents=True,exist_ok=False)
    args.cancel_file=args.cancel_file or run/"cancel"
    plan={"schema":"stevebench-agent/1","work_order":VERSION,"created":datetime.now(timezone.utc).isoformat(),
          **{k:getattr(args,k) for k in ("context","records","seed","steps","output_tokens","timeout","briefing","thinking")},
          "requested_updates":args.stages,"profiles":selected,"requested_harnesses":args.harness,"status":"preparing","cells":[]}
    components=("run.py","harnesses.py","inference.py","jobs.py","work_order.py","workspace.py","pi-extension.mjs","shell.sh")
    plan["runner_sha256"]={name:hashlib.sha256((HERE/name).read_bytes()).hexdigest() for name in components}
    if args.endpoint:
        plan["endpoint"]=args.endpoint
    def checkpoint():
        save(run/"run.json",plan)
        summary(run,plan)
    checkpoint()
    print(f"Run folder: {run}",flush=True)
    try:
        if args.pack:
            jobs, receipt=from_pack(args.pack.resolve(),run)
            plan.update(work_order="studio/1",studio=receipt)
            if args.job:
                jobs=[job for job in jobs if job.id==args.job]
                if not jobs:
                    raise ValueError(f"Unknown job ID in this Studio pack: {args.job}")
                plan["selected_job"]=args.job
        else:
            jobs=[KitJob(args)]
        with tempfile.TemporaryDirectory(dir=run,prefix="runtime-",ignore_cleanup_errors=True) as raw_temp:
            temp=Path(raw_temp)
            rc,out=bash(temp,"python3 -c 'print(3*7)' && test ! -e /mnt/c")
            if rc or out.strip()!="21":
                raise RuntimeError("Ubuntu workspace preflight failed: "+out[-600:])
            with model_endpoint(args,selected,temp,plan,run) as endpoint:
                plan["status"]="running"
                for key in args.models:
                    for kind,job in product(args.harness,jobs):
                        alias=aliases[key]
                        home=run/(key+"-"+kind)
                        if args.pack:
                            home=home/job.id
                        work=home/"checkout"
                        archive=job.checkout(work)
                        previous=home/"issued"
                        begin_checkout(work,previous)
                        cell={"model":alias,"harness":kind,"job":job.id,"job_updates":len(job.titles),"archive_sha256":hashlib.sha256(archive.encode()).hexdigest(),
                              "status":"running","stages":[]}
                        plan["cells"].append(cell)
                        checkpoint()
                        with Inference(endpoint,alias,args.output_tokens,args.steps,args.timeout) as meter:
                            h=Harness(kind,home/"client-state",work,alias,meter.url,args.context,args.output_tokens,args.thinking)
                            cell["version"]=h.version
                            titles=job.titles[:args.stages]
                            for i,title in enumerate(titles):
                                if args.cancel_file and args.cancel_file.exists():
                                    raise KeyboardInterrupt
                                expected,request=job.update(work,i)
                                if i==0 and args.briefing=="archive":
                                    request += "\n\nThe issued project archive follows. A searchable copy is in records/tickets.csv.\n" + archive
                                folder=home/f"{i+1:02}"
                                meter.stage=i+1
                                print(f"{kind} / {key} / {job.id} / update {i+1} of {len(titles)}: {title}",flush=True)
                                data=h.turn(folder,request,args.timeout,args.cancel_file)
                                reqs=meter.snapshot(i+1)
                                data.update(stage=i+1,title=title,requests=reqs,prompt_sha256=hashlib.sha256(request.encode()).hexdigest())
                                cell["stages"].append(data)
                                valid=bool(reqs) and any(r["tools"] for r in reqs) and all(
                                    r["returned_model"]==alias and not r["error"] for r in reqs)
                                budget=len(reqs)>=args.steps and bool(data["errors"])
                                data["request_budget_reached"]=budget
                                if data["failure"]=="cancelled":
                                    raise KeyboardInterrupt
                                if not valid or not h.session or (data["errors"] and not budget) or data["failure"] or (data["exit_code"] and not budget):
                                    cell["status"]=data["failure"] or "harness error"
                                    cell["detail"]="; ".join(data["errors"]) or next((r["error"] for r in reqs if r["error"]),None) or "Review the stage events and stderr"
                                    print(f"{kind}: {cell['status']}. {cell['detail']}",flush=True)
                                    checkpoint()
                                    break
                                data["grade"]=job.grade(work,folder/"submission",expected,i)
                                save_diff(previous,folder/"submission")
                                previous=folder/"submission"
                                g=data["grade"]
                                peak=max((r["input_tokens"] or 0 for r in reqs),default=0)
                                print(f"  Handoff {sum(g['handoff'].values())}/{len(g['handoff'])}, "
                                      f"code {sum(g['code_checks'])}/{len(g['code_checks'])}, "
                                      f"{len(data['tools'])} tools, largest input {peak:,} tokens.",flush=True)
                                checkpoint()
                            else:
                                cell["status"]="complete"
                                checkpoint()
                plan["status"]="complete" if all(c["status"]=="complete" for c in plan["cells"]) else "partial"
    except KeyboardInterrupt:
        plan["status"]="cancelled"
        for cell in plan["cells"]:
            if cell["status"]=="running": cell["status"]="cancelled"
    except Exception as exc:
        plan.update(status="error",error=str(exc))
        for cell in plan["cells"]:
            if cell["status"]=="running": cell["status"]="error"
        print(str(exc),file=sys.stderr,flush=True)
    finally:
        checkpoint()
    return 0 if plan["status"]=="complete" else 2


if __name__=="__main__":
    try:
        sys.exit(main())
    except (ValueError,OSError,RuntimeError) as exc:
        sys.exit(str(exc))
