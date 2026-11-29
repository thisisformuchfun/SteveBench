"""Verify R&D receipts and export their reproducible, public subset."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tempfile

BENCH = Path(__file__).resolve().parents[1]/"benchmark"
sys.path.insert(0,str(BENCH))
import run
import judge

MODELS = json.loads((BENCH/"models.json").read_text(encoding="utf-8"))


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def verified(folder,model,regrade=False):
    receipt=load(folder/"receipt.json")
    flags=receipt["inference"].get("settings",[])
    for flag,required in [("--ctx-size",run.PROTOCOL["context"]),("--reasoning-budget",run.PROTOCOL["reasoning_tokens"]),("--temp",run.PROTOCOL["temperature"])]:
        if flag not in flags or flags.index(flag)+1>=len(flags) or flags[flags.index(flag)+1]!=str(required):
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
        not model.get("weight") or model["weight"]==receipt["inference"].get("weight_sha256"),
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
    target.parent.mkdir(exist_ok=True,parents=True)
    if target.exists():
        if verified(target,model)==receipt: return
        raise ValueError("A different run already occupies this label.")
    with tempfile.TemporaryDirectory(dir=target.parent) as tmp:
        staging=Path(tmp)/"export"
        staging.mkdir()
        run.save(staging/"receipt.json",receipt)
        for spec,case in zip(run.CASES,receipt["cases"],strict=True):
            if "artifact_sha256" in case:
                dest=staging/spec["id"]/"submission"/spec["artifact"]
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
