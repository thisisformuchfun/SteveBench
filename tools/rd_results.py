"""Verify R&D receipts and export their reproducible, public subset."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
from statistics import median
import sys
import tempfile

BENCH = Path(__file__).resolve().parents[1]/"benchmark"
sys.path.insert(0,str(BENCH))
import run
import judge

MODELS = json.loads((BENCH/"models.json").read_text(encoding="utf-8"))


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def activity(cell,spec,case):
    """Publish tool outcomes and token counts without exporting the local client profile."""
    actions=[]
    log=cell/"client/tool-calls.jsonl"
    if log.exists():
        for line in log.read_text(encoding="utf-8").splitlines():
            item=json.loads(line)
            if item["tool"] not in {"read","write","edit","bash"}: raise ValueError("Unexpected workspace tool")
            action={"tool":item["tool"],"ok":bool(item["ok"]),"seconds":item["seconds"]}
            path=(item.get("path") or "").replace("\\","/").removeprefix("/work/").removeprefix("./")
            if path in ("README.md",spec["artifact"]): action["file"]=path
            actions.append(action)
    if len(actions)!=case["tools"]: raise ValueError("Tool count differs from the receipt")
    replies=[]
    for line in (cell/"turn/events.jsonl").read_text(encoding="utf-8").splitlines():
        event=json.loads(line)
        msg=event.get("message",{})
        if event.get("type")=="message_end" and msg.get("role")=="assistant":
            usage=msg.get("usage") or {}
            replies.append({"stop":msg.get("stopReason"),"input_tokens":usage.get("input"),"output_tokens":usage.get("output")})
        elif event.get("type")=="step_finish":
            part=event.get("part",{})
            usage=part.get("tokens") or {}
            replies.append({"stop":part.get("reason"),"input_tokens":usage.get("input"),"output_tokens":usage.get("output")})
    return {"case":spec["id"],"tools":actions,"completed_harness_replies":replies}


def decode_timing(folder,cases):
    log=folder/"server.log"
    if not log.is_file(): return None
    # Each log sample is cumulative within one request. Use its latest sample
    # so a long generation doesn't count more often simply because it logged more.
    sample=re.compile(r"\| task (\d+) \| n_gen\s*=\s*(\d+), tg\s*=\s*([\d.]+) t/s")
    prompt=re.compile(r"\| task (\d+) \| init sampler,.*tokens: text = \d+, total = (\d+)")
    final=re.compile(r"\| task (\d+) \|\s+eval time\s*=[^/]+/\s*(\d+) tokens")
    latest={}
    prompts={}
    decoded={}
    with log.open(encoding="utf-8",errors="replace") as stream:
        for line in stream:
            if hit:=prompt.search(line):
                prompts[hit[1]]=int(hit[2])
            elif hit:=sample.search(line):
                decoded[hit[1]]=max(decoded.get(hit[1],0),int(hit[2]))
                if int(hit[2])>=64: latest[hit[1]]=float(hit[3])
            elif hit:=final.search(line):
                decoded[hit[1]]=max(decoded.get(hit[1],0),int(hit[2]))
    rates=list(latest.values())
    if not rates: return None
    timing={"source":"Unsloth slot timing","minimum_generated_tokens":64,"sampled_requests":len(rates),
            "median_tokens_per_second":round(median(rates),2),"minimum_tokens_per_second":min(rates),
            "maximum_tokens_per_second":max(rates)}
    # A request can time out after decoding starts, before the API sends token usage.
    # The dedicated single-slot server handles exactly these requests in order.
    if len(prompts)==sum(c["requests"] for c in cases) and decoded.keys()<=prompts.keys():
        ordered=list(prompts)
        offset=0
        per_case={}
        for case in cases:
            tasks=ordered[offset:offset+case["requests"]]
            offset+=len(tasks)
            peak=max(prompts[t] for t in tasks)
            if peak<case["peak_input"]: break
            per_case[case["id"]]={"peak_input":peak,"generated_at_least":sum(decoded.get(t,0) for t in tasks)}
        else:
            timing["case_tokens"]=per_case
    return timing


def verified(folder,model,regrade=False):
    receipt=load(folder/"receipt.json")
    flags=receipt["inference"].get("settings",[])
    required_flags={"--ctx-size":run.PROTOCOL["context"],"--reasoning-budget":run.PROTOCOL["reasoning_tokens"],
                    "--temp":run.PROTOCOL["temperature"],"--parallel":1,"--flash-attn":"on",
                    "--cache-type-k":"q8_0","--cache-type-v":"q8_0"}
    for flag,required in required_flags.items():
        if flags.count(flag)!=1 or flags.index(flag)+1>=len(flags) or flags[flags.index(flag)+1]!=str(required):
            raise ValueError(f"{folder.name}: cannot verify {flag} for the ranked run")
    checks=[
        receipt["schema"]=="stevebench-rd-run/1", receipt["suite"]==run.SUITE["id"],
        receipt["suite_sha256"]==run.fingerprint(), receipt["protocol"]==run.PROTOCOL,
        receipt["model"]==model["model"], receipt["status"]=="complete",
        receipt["harness"] in ("pi","opencode"), bool(receipt["harness_version"]),
        [c["id"] for c in receipt["cases"]]==[c["id"] for c in run.CASES],
        any("RTX 4090" in gpu for gpu in receipt["hardware"]),
        receipt["inference"].get("server_context")==run.PROTOCOL["context"],
        (receipt["inference"].get("gpu_layers",[0,0])[0]>0 or (receipt["inference"].get("dedicated_gpu_bytes") or 0)>512*1024**2),
        receipt["inference"].get("backend")=="Unsloth llama.cpp b12776",
        model["weight"]==receipt["inference"].get("weight_sha256"),
        model.get("components",{})==receipt["inference"].get("components",{}),
    ]
    if not all(checks): raise ValueError(f"{folder.name}: receipt does not qualify for the 4090 board")
    for spec,case in zip(run.CASES,receipt["cases"],strict=True):
        bits=case.get("checks",{})
        if (list(bits)!=spec["checks"] or any(type(v) is not bool for v in bits.values())
                or case["status"]!=("resolved" if all(bits.values()) else "failed")
                or not (1<=case["requests"]<=run.PROTOCOL["requests"])):
            raise ValueError("Incomplete or inconsistent case: "+spec["id"])
        brief=BENCH/"cases"/spec["id"]/"README.md"
        expected=hashlib.sha256((run.INSTRUCTION+brief.read_text(encoding="utf-8")).encode()).hexdigest()
        if expected!=case["prompt_sha256"]: raise ValueError("Case prompt differs: "+spec["id"])
        sub=folder/spec["id"]/"submission"
        artifact=sub/spec["artifact"]
        if case.get("artifact_sha256")!=(run.digest(artifact) if judge.regular(artifact,262144) else None):
            raise ValueError("Submission hash differs: "+spec["id"])
        if regrade and judge.grade(spec,sub)!=bits: raise ValueError("Replay disagrees: "+spec["id"])
    return receipt


def export(source,target,model):
    receipt=verified(source,model,regrade=True)
    timing=decode_timing(source,receipt["cases"])
    target.parent.mkdir(exist_ok=True,parents=True)
    if target.exists():
        if verified(target,model)==receipt:
            output=target/"timing.json"
            if timing:
                prior=load(output) if output.exists() else {}
                if any(timing.get(k)!=v for k,v in prior.items()):
                    raise ValueError("Timing samples differ for an existing run.")
                if prior!=timing: run.save(output,timing)
            return
        raise ValueError("A different run already occupies this label.")
    with tempfile.TemporaryDirectory(dir=target.parent) as tmp:
        staging=Path(tmp)/"export"
        staging.mkdir()
        run.save(staging/"receipt.json",receipt)
        if timing: run.save(staging/"timing.json",timing)
        for spec,case in zip(run.CASES,receipt["cases"],strict=True):
            directory=staging/spec["id"]
            directory.mkdir()
            run.save(directory/"activity.json",activity(source/spec["id"],spec,case))
            if "artifact_sha256" in case:
                dest=directory/"submission"/spec["artifact"]
                dest.parent.mkdir(parents=True)
                shutil.copyfile(source/spec["id"]/"submission"/spec["artifact"],dest)
        verified(staging,model)
        staging.rename(target)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source",type=Path)
    parser.add_argument("model",choices=[m["id"] for m in MODELS])
    args=parser.parse_args()
    model=next(m for m in MODELS if m["id"]==args.model)
    harness=load(args.source/"receipt.json")["harness"]
    destination=BENCH/"results"/(model["id"]+"-"+harness)
    export(args.source,destination,model)
    print(destination)
