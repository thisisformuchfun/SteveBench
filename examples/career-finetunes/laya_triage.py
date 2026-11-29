"""Score the pinned Laya English checkpoint on the Studio pack's support tickets."""
import argparse
import hashlib
import json
import os
import sys
import time
from datetime import datetime, timezone
from pathlib import Path
from pilot import default_model_home, profile_manifest


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def scores(rows):
    tp = sum(r["expected"] == r["choice"] == "review" for r in rows)
    fp = sum(r["expected"] == "routine" and r["choice"] == "review" for r in rows)
    fn = sum(r["expected"] == "review" and r["choice"] == "routine" for r in rows)
    tn = len(rows) - tp - fp - fn
    return {
        "correct": tp + tn, "total": len(rows), "review_caught": tp,
        "review_missed": fn, "routine_escalated": fp, "routine_cleared": tn,
        "review_recall": tp / (tp + fn) if tp + fn else None,
        "review_precision": tp / (tp + fp) if tp + fp else None,
        "brier": sum((r["p_review"] - (r["expected"] == "review")) ** 2 for r in rows) / len(rows),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--qfn", type=Path, default=default_model_home())
    parser.add_argument("--pack", type=Path, default=Path(__file__).with_name("work-orders.json"))
    parser.add_argument("--output", type=Path, required=True, help="New JSON file for per-ticket probabilities and scores")
    args = parser.parse_args()
    if args.output.exists():
        parser.error("Choose a new output file to preserve prior measurements.")
    manifest_path = profile_manifest(args.qfn)
    manifest = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    model = next(m for m in manifest["models"] if m["id"] == "laya")
    files = {f["path"]: f for f in manifest["files"]}
    weights_root = args.qfn / "models/overnight"
    inputs = [files[name] for name in [model["weights"], *model["support"]]]
    for f in inputs:
        path = weights_root / f["path"]
        if not path.is_file() or path.stat().st_size != f["bytes"] or digest(path) != f["sha256"]:
            parser.error(f"Missing or unverified input: {path}")
    pack = json.loads(args.pack.read_text(encoding="utf-8-sig"))
    job, = [j for o in pack["Orders"] for j in o["Jobs"] if j["Family"] == "support-triage"]

    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", TOKENIZERS_PARALLELISM="false")
    sys.dont_write_bytecode = True
    import torch
    import transformers
    torch.set_num_threads(min(4, os.cpu_count() or 1))
    torch.manual_seed(0)
    model_dir = (weights_root / model["weights"]).parent
    sys.path.insert(0, str(model_dir))
    from rl_agent_api import RLAgent

    start = time.perf_counter()
    agent = RLAgent(str(model_dir), device="cpu")
    load_seconds = time.perf_counter() - start
    rows = []
    for stage in job["Stages"]:
        public = stage["Materials"]
        key = stage["Accepted"][0]
        review, routine = set(key["review_ids"]), set(key["routine_ids"])
        if review & routine or review | routine != set(public["tickets"]):
            raise ValueError("Incomplete or ambiguous support triage key")
        question = {"route": {"type": "choice", "instructions": public["policy"],
                              "criteria": {"routine": "Route to ordinary support.",
                                           "review": "Escalate to the human reviewer."}}}
        for ticket_id, message in public["tickets"].items():
            start = time.perf_counter()
            response = agent.system_one(message, question)
            answer = response["answers"]["route"]
            rows.append({"id": ticket_id, "expected": "review" if ticket_id in review else "routine",
                         "choice": answer["choice"], "p_review": answer["probabilities"]["review"],
                         "input_tokens": response["usage"]["input_tokens"],
                         "inference_seconds": round(time.perf_counter() - start, 4)})
    baseline = [dict(r, choice="routine", p_review=0.0) for r in rows]
    result = {"format": "stevebench-laya-triage/1", "utc": datetime.now(timezone.utc).isoformat(),
              "model": model["name"], "files": inputs, "pack_sha256": digest(args.pack),
              "family": job["Family"], "device": "cpu", "python": sys.version.split()[0],
              "torch": torch.__version__, "transformers": transformers.__version__,
              "load_seconds": round(load_seconds, 3), "scores": scores(rows),
              "always_routine_baseline": scores(baseline), "constant_half_probability_brier": 0.25,
              "rows": rows}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("x", encoding="utf-8") as f:
        json.dump(result, f, indent=2)
        f.write("\n")
    print(json.dumps(result["scores"], indent=2))
    print(args.output.resolve())


if __name__ == "__main__":
    main()
