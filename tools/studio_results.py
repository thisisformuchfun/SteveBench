"""Export a compact Studio scorecard without prompts, answers, grading keys or local file paths."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def scorecard(run):
    plan = read(run / "queue.json")
    manifest = plan.get("Studio")
    if not manifest or manifest["Version"] != "studio/1":
        raise ValueError("Choose a run containing a studio/1 work-order pack.")
    if hashlib.sha256((run / "studio-pack.json").read_bytes()).hexdigest() != manifest["Hash"]:
        raise ValueError("The saved work orders differ from the queue manifest.")
    report = read(run / "studio-report.json")
    prompt_hash = (run / "casepack.sha256").read_text(encoding="ascii").strip()
    if report["Hash"] != manifest["Hash"] or report["promptHash"] != prompt_hash:
        raise ValueError("The report, prompt digest and frozen pack must belong to the same queue.")
    entries = manifest["Jobs"]
    ids = [e["Id"] for e in entries]
    if len(set(ids)) != len(ids) or any(not re.fullmatch(r"studio-0[1-8]-0[1-6]", key) for key in ids):
        raise ValueError("Unexpected saved Studio job ID.")
    rows = read(run / "comparison.json")
    public = []
    for index, name in enumerate(plan["Config"]["Models"]):
        families = {}
        outcomes = {}
        for e in entries:
            family = families.setdefault(e["Family"], Counter())
            family["plannedJobs"] += 1
            family["plannedTurns"] += e["Turns"]
            path = run / f"model-{index + 1:02}-{e['Id']}.json"
            if not path.exists():
                continue
            case = read(path)
            if case["CaseId"] != e["Id"] or case["Model"] != name:
                raise ValueError("A saved case belongs to a different job or model.")
            for turn in case["Turns"]:
                empty = not (turn.get("Content") or "").strip()
                limited = turn.get("Finish") in ("length", "max_tokens")
                family["returnedTurns"] += 1
                family["jsonTurns"] += bool(turn["ValidJson"])
                family["emptyReplies"] += empty
                family["outputLimitTurns"] += limited
                family["emptyAtOutputLimit"] += empty and limited
            if case["Status"] == "graded":
                grade = case["Grade"]
                checks = list(grade["Checks"].values())
                solved = bool(checks) and all(checks) and not grade["Flags"]
                outcomes[e["Id"]] = solved
                family["gradedJobs"] += 1
                family["solvedJobs"] += solved
                family["passedChecks"] += sum(checks)
                family["totalChecks"] += len(checks)
                family["flags"] += len(grade["Flags"])
            else:
                family["interruptedJobs"] += 1
                family["timedOutJobs"] += case.get("Error") == "Model request timed out."
        if rows[index]["Model"] != name or rows[index]["StudioOutcomes"] != outcomes:
            raise ValueError("The comparison and saved grades differ. Retry after the queue checkpoints.")
        keys = ("plannedJobs","gradedJobs","solvedJobs","interruptedJobs","timedOutJobs","plannedTurns","returnedTurns",
                "jsonTurns","emptyReplies","outputLimitTurns","emptyAtOutputLimit","passedChecks","totalChecks","flags")
        public.append({"model": name, "families": [{"family": k, **{key: v[key] for key in keys}} for k, v in families.items()]})
    if any(r["StudioSolved"] != m["StudioSolved"] or r["StudioDone"] != m["StudioDone"] or r["Model"] != m["Model"]
           for r, m in zip(rows, report["models"])) or len(rows) != len(report["models"]):
        raise ValueError("The paired report is still being updated. Retry after the queue checkpoints.")
    pairs = [{"model": p["model"], "against": p["against"], "families": [
        {k: f[k] for k in ("family","wins","losses","ties","paired","unpaired")} for f in p["families"]]}
        for p in report["pairedAgainstFirst"]]
    return {"format":"studio-results/1","coreSuite":plan["Suite"],"studioFormat":manifest["Version"],"source":manifest["Source"],
            "packSha256":manifest["Hash"],"promptSha256":prompt_hash,"seed":plan["Config"]["VariantSeed"],
            "maxTokens":plan["Config"]["MaxTokens"],"timeoutSeconds":plan["Config"]["TimeoutSeconds"],"models":public,"pairedAgainstFirst":pairs}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("--out", type=Path, help="Write a new JSON file. The default writes to the console.")
    args = parser.parse_args()
    text = json.dumps(scorecard(args.run), ensure_ascii=False, indent=2)
    if args.out:
        with args.out.open("x", encoding="utf-8") as stream:
            stream.write(text + "\n")
    else:
        print(text)


if __name__ == "__main__":
    main()
