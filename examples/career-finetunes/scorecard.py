"""Combine native SteveBench 0.5 work orders and Laya's fixed-choice triage on one frozen pack."""
import argparse
import hashlib
import json
from pathlib import Path


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def partition(answer, tickets):
    if not isinstance(answer, dict) or set(answer) != {"review_ids", "routine_ids"}:
        return {}
    assigned = {}
    for name in ("review", "routine"):
        group = answer[name + "_ids"]
        if not isinstance(group, list):
            return {}
        for ticket in group:
            if not isinstance(ticket, str) or ticket not in tickets or ticket in assigned:
                return {}
            assigned[ticket] = name
    return assigned


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--run", type=Path, action="append", default=[], help="Native run folder, repeatable")
    cli.add_argument("--laya", type=Path, action="append", default=[], help="Laya result JSON, repeatable")
    cli.add_argument("--pack", type=Path, default=Path(__file__).with_name("work-orders.json"))
    cli.add_argument("--output", type=Path, help="New Markdown scorecard, otherwise print")
    args = cli.parse_args()
    if not (args.run or args.laya):
        cli.error("Supply at least one native run or Laya result.")
    if args.output and args.output.exists():
        cli.error("Choose a new scorecard filename.")
    pack_hash = hashlib.sha256(args.pack.read_bytes()).hexdigest()
    pack = load(args.pack)
    jobs = {f"studio-{oi:02}-{ji:02}": j for oi, o in enumerate(pack["Orders"], 1)
            for ji, j in enumerate(o["Jobs"], 1)}
    triage_id, = [key for key, job in jobs.items() if job["Family"] == "support-triage"]
    triage = jobs[triage_id]["Stages"]
    answers = {ticket: label for stage in triage for label in ("review", "routine")
               for ticket in stage["Accepted"][0][label + "_ids"]}
    positives = sum(v == "review" for v in answers.values())
    natives, decisions, flags, families, histories = [], [], [], [], []
    used_names = set()

    def record_tickets(name, predicted, brier=None):
        hits = sum(predicted.get(t) == label for t, label in answers.items())
        caught = sum(predicted.get(t) == "review" and label == "review" for t, label in answers.items())
        false = sum(predicted.get(t) == "review" and label == "routine" for t, label in answers.items())
        unrouted = len(answers.keys() - predicted.keys())
        decisions.append([name, f"{hits}/{len(answers)}", f"{caught}/{positives}", str(false), str(unrouted),
                          "—" if brier is None else f"{brier:.3f}"])

    for folder in args.run:
        report = load(folder / "studio-report.json")
        if report["Hash"] != pack_hash or hashlib.sha256((folder / "studio-pack.json").read_bytes()).hexdigest() != pack_hash:
            cli.error(f"Different frozen work orders in {folder}")
        config = load(folder / "queue.json")["Config"]
        receipt = folder / "local-models.json"
        preset = load(receipt)["preset"] if receipt.exists() else ""
        context = next((line.split("=", 1)[1].strip() for line in preset.splitlines() if line.startswith("ctx-size = ")), "")
        for index, model in enumerate(report["models"], 1):
            name = model["Model"]
            if context.isdecimal():
                name += f" ({int(context):,} context)"
            if name in used_names:
                name += f" [{folder.name}]"
            used_names.add(name)
            count_flags = turn_count = limited = tokens = 0
            seconds = 0.0
            predicted = {}
            triage_graded = False
            for key, job in jobs.items():
                path = folder / f"model-{index:02}-{key}.json"
                if not path.exists():
                    continue
                rec = load(path)
                if rec.get("Status") != "graded":
                    continue
                turns = rec["Turns"]
                turn_count += len(turns)
                seconds += sum(t["Seconds"] for t in turns)
                tokens += sum(t["OutputTokens"] or 0 for t in turns)
                limited += sum(t["Finish"] in ("length", "max_tokens") for t in turns)
                found = rec["Grade"]["Flags"]
                count_flags += len(found)
                flags.extend(f"{name} · {job['Family']} · {item}" for item in found)
                if key == triage_id:
                    triage_graded = True
                    for stage, turn in zip(triage, turns):
                        if turn["ValidJson"]:
                            content = turn["Content"].strip()
                            first_line, newline, body = content.partition("\n")
                            fence = chr(96) * 3
                            if newline and first_line.strip().lower() in (fence, fence + "json") and body.endswith(fence):
                                content = body[:-3].strip()
                            predicted.update(partition(json.loads(content), stage["Materials"]["tickets"]))
            solved = model["StudioSolved"]
            natives.append([name, f"{solved}/{model['StudioDone']}", str(model["StudioTotal"] - model["StudioDone"]),
                            str(count_flags), f"{seconds:.1f}", str(tokens), f"{limited}/{turn_count}"])
            for family in model["StudioFamilies"]:
                families.append([name, family["Family"], f"{family['Solved']}/{family['Graded']}",
                                 str(family["Total"] - family["Graded"])])
            if triage_graded:
                record_tickets(name, predicted)
            else:
                decisions.append([name, "Pending", "—", "—", "—", "—"])
            history_count = config.get("HistoryTickets", 0)
            if history_count:
                path = folder / f"model-{index:02}-history.json"
                record = load(path) if path.exists() else {}
                if record.get("Status") == "graded":
                    checks = record["Grade"]["Checks"]
                    citations = [passed for key, passed in checks.items() if key.endswith("controlling tickets")]
                    input_tokens = [turn["InputTokens"] for turn in record["Turns"] if turn["InputTokens"] is not None]
                    histories.append([name, str(history_count), f"{sum(checks.values())}/{len(checks)}",
                                      f"{sum(citations)}/{len(citations)}",
                                      f"{max(input_tokens):,}" if input_tokens else "Unavailable"])
                else:
                    histories.append([name, str(history_count), "Pending", "—", "—"])
    for file in args.laya:
        result = load(file)
        if result["format"] != "stevebench-laya-triage/1" or result["pack_sha256"] != pack_hash:
            cli.error(f"Different fixed-choice task or pack in {file}")
        rows = result["rows"]
        if len(rows) != len(answers) or {r["id"]: r["expected"] for r in rows} != answers:
            cli.error(f"Ticket labels differ in {file}")
        brier = sum((row["p_review"] - (row["expected"] == "review")) ** 2 for row in rows) / len(rows)
        record_tickets(result["model"], {r["id"]: r["choice"] for r in rows}, brier)
    record_tickets("Always ordinary support", dict.fromkeys(answers, "routine"), positives / len(answers))

    def table(header, rows):
        def line(values):
            return "| " + " | ".join(v.replace("|", "\\|") for v in values) + " |"
        return [line(header), line(["---"] * len(header)), *[line(row) for row in rows]]

    lines = ["# SteveBench career pilot results", "", f"Frozen pack SHA-256 `{pack_hash}`.", ""]
    if natives:
        lines += ["## Work orders", "", *table(
            ["Model", "Solved / graded jobs", "Pending jobs", "Unsupported releases", "Reply seconds",
             "Reported output tokens", "Output-limited / graded turns"], natives), "",
            "A solved job passes every revision. Time sums native reply times for graded Studio turns. "
            "It excludes model loading and the separate six core jobs.", "",
            *table(["Model", "Work family", "Solved / graded", "Pending"], families), ""]
    lines += ["## Support tickets", "", *table(
        ["Model or baseline", "Correct", "Required reviews caught", "False escalations", "Unrouted", "Brier"], decisions),
        "", "All rows use the same support policy and 12 ticket texts. The chat models return two batches of six. "
        "Laya returns one decision per ticket. An unrouted ticket counts as incorrect. Brier uses the probability of review. "
        "A constant 50% prediction scores 0.250 on this set.", ""]
    if flags:
        lines += ["## Flagged commitments", "", *["- " + f for f in flags], ""]
    if histories:
        lines += ["## Project-history commissioning", "", *table(
            ["Model", "Archive tickets", "Checks passed", "Revisions citing the controlling tickets", "Largest prompt in tokens"],
            histories), "", "The archive contains approved, draft and retired records. The station handoff must cite the current "
            "evidence and recalculate gearing, movement, kit purchases and landed cost through three revisions.", ""]
    text = "\n".join(lines)
    if args.output:
        with args.output.open("x", encoding="utf-8") as f:
            f.write(text + "\n")
    else:
        print(text)


if __name__ == "__main__":
    main()
