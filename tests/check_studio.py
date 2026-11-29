"""Exercise Studio pack authoring, independent solutions, grading, exports and resume against the compiled app."""
import copy
import hashlib
import json
import os
import subprocess
import sys
from pathlib import Path
import tempfile
import threading
from http.server import ThreadingHTTPServer
from unittest.mock import patch

import check_pilot as pilot
from studio_reference import solve_studio


def stage_matches(state, stage):
    def normalize(obj):
        return {f["Key"]: sorted(obj[f["Key"]]) if f.get("Set") else obj[f["Key"]] for f in stage["Fields"]}
    return any(normalize(option) == normalize(state) for option in stage["Accepted"])


def generation(root):
    decisions, seen, ties, stages = set(), set(), 0, 0
    for seed in (1, 7, 17, 31, 44, 105, 176, 290):
        path = root / f"draw-{seed}.json"
        pilot.invoke("--studio-template", path, "--orders", 8, "--seed", seed)
        book = pilot.read(path)
        for order in book["Orders"]:
            for job in order["Jobs"]:
                prompts, state = [], {}
                for stage in job["Stages"]:
                    prompt = f"Studio work order | {order['Name']} | {job['Family']}\n{stage['Brief']}\n"
                    prompt += ("Return a top-level patch" if stage.get("Patch") else "Return a complete handoff")
                    prompts.append(prompt + "\n" + json.dumps(stage["Materials"]))
                    reply = solve_studio(prompts)
                    state = dict(state, **reply) if stage.get("Patch") else reply
                    assert stage_matches(state, stage), (seed, order["Name"], job["Family"], state)
                    stages += 1
                    decisions.update(state[k] for k in ("status", "claim", "decision") if k in state)
                    ties += len(stage["Accepted"]) > 1
        manifest = json.loads(pilot.invoke("--studio-check", path).stdout)
        assert manifest["Version"] == "studio/1" and len(manifest["Jobs"]) == 24
        assert manifest["Hash"] == hashlib.sha256(path.read_bytes()).hexdigest()
        seen.add(manifest["Hash"])
    repeat = root / "repeat.json"
    pilot.invoke("--studio-template", repeat, "--orders", 8, "--seed", 17)
    assert repeat.read_bytes() == (root / "draw-17.json").read_bytes()
    pilot.invoke("--studio-template", repeat, "--orders", 1, "--seed", 1, expected=1)
    assert repeat.read_bytes() == (root / "draw-17.json").read_bytes()
    assert len(seen) == 8 and ties > 0
    assert decisions == {"draft", "review", "release", "hold", "no_bid", "tested_pilot", "prototype_only",
                         "stop", "advance", "experiment", "park"}, decisions
    print(f"Independent reference matched {stages} handoffs across {len(seen)} seeds and all 11 decision outcomes. {ties} stages allowed tied solutions.")


def check_cut(path, drawing):
    lines = path.read_text().splitlines()
    entities = []
    for key, value in zip(lines[::2], lines[1::2]):
        if key == "0":
            entities.append({"kind": value})
        else:
            entities[-1][int(key)] = value
    segments = [row for row in entities if row["kind"] == "LINE"]
    assert len(segments) == 8
    for group, size, center in [(segments[:4], drawing["plate_mm"][:2], [0, 0]),
                                (segments[4:], drawing["window_mm"], drawing["center_mm"])]:
        corners = {(center[0] + x * size[0] / 2, center[1] + y * size[1] / 2) for x in (-1, 1) for y in (-1, 1)}
        starts = [(float(line[10]), float(line[20])) for line in group]
        ends = [(float(line[11]), float(line[21])) for line in group]
        assert set(starts) == corners and ends == starts[1:] + starts[:1]
    holes = sorted([float(row[10]), float(row[20]), 2 * float(row[40])] for row in entities if row["kind"] == "CIRCLE")
    assert holes == sorted(drawing["holes_mm"])


def paired_run(root, endpoint):
    book = root / "three-orders.json"
    pilot.invoke("--studio-template", book, "--orders", 3, "--seed", 17)
    pack = pilot.read(book)
    private_label = "host-only audit mark"
    pack["Orders"][0]["Jobs"][0]["Stages"][0]["Fields"][0]["Check"] = private_label
    pilot.write(book, pack)
    cfg, run = root / "queue-config.json", root / "paired"
    pilot.write(cfg, {"Endpoint": endpoint, "Network": "offline", "VariantSeed": 17, "StudioFile": book.name,
                      "Models": ["variant:Q4", "answer-sheet", "weak", "interrupted"]})
    pilot.invoke("--run", cfg, run, expected=2)
    rows = pilot.read(run / "comparison.json")
    assert [r["StudioSolved"] for r in rows[:2]] == [9, 0] and [r["CoreSolved"] for r in rows[:2]] == [6, 4]
    assert [(f["Solved"], f["Graded"], f["Total"]) for f in rows[0]["StudioFamilies"]] == [(3, 3, 3)] * 3
    assert rows[2]["StudioSolved"] == 0 and rows[2]["FlagCount"] >= 9
    assert rows[3]["StudioDone"] == rows[3]["StudioSolved"] == 1 and rows[3]["CorePercent"] is None
    plan = pilot.read(run / "queue.json")
    private_part = run / "studio-pack.json"
    assert plan["Config"]["StudioFile"] is None and private_part.read_bytes() == book.read_bytes()
    assert plan["Studio"]["Source"] == "imported" and plan["Studio"]["Hash"] == hashlib.sha256(book.read_bytes()).hexdigest()
    assert len(plan["Studio"]["Jobs"]) == 9
    report = pilot.read(run / "studio-report.json")
    assert report["promptHash"] == (run / "casepack.sha256").read_text()
    pairs = report["pairedAgainstFirst"]
    assert len(pairs) == 3 and pairs[0]["against"] == "variant:Q4" and all(f["losses"] == 3 for f in pairs[0]["families"])
    assert sum(f["paired"] for f in pairs[2]["families"]) == 1 and sum(f["unpaired"] for f in pairs[2]["families"]) == 8
    assert not any(f["reviewForHarderOrders"] for f in report["coverage"])
    export = Path(__file__).resolve().parents[1] / "tools" / "studio_results.py"
    public = subprocess.check_output([sys.executable, "-B", str(export), str(run)], text=True)
    assert private_label not in public and str(root) not in public and '"Prompt"' not in public and '"Accepted"' not in public
    card = json.loads(public)
    assert card["pairedAgainstFirst"] == report["pairedAgainstFirst"]
    assert sum(f["jsonTurns"] for f in card["models"][0]["families"]) == 21
    assert sum(f["interruptedJobs"] for f in card["models"][3]["families"]) == 1
    for entry in plan["Studio"]["Jobs"]:
        name = entry["Id"]
        records = [pilot.read(run / f"model-{m:02}-{name}.json") for m in (1, 2, 3)]
        prompts = [[t["Prompt"] for t in rec["Turns"]] for rec in records]
        assert prompts[0] == prompts[1] == prompts[2]
        assert all(private_label not in p and '"Accepted"' not in p and '"FlagValue"' not in p for p in prompts[0])
        if entry["Family"] == "forgequote" and entry["Order"] == plan["Studio"]["Jobs"][0]["Order"]:
            assert f"R1 {private_label}" in records[0]["Grade"]["Checks"]
        handoffs = run / "handoffs" / "model-01"
        artifact = pilot.read(handoffs / f"{name}.json")
        assert artifact["Accepted"] and artifact["Artifact"]
        if entry["Family"] == "meatbag-labs":
            check_cut(handoffs / f"{name}.dxf", artifact["Artifact"]["panel"])
            assert "panel" not in json.loads(records[0]["Turns"][-1]["Content"])
    book.unlink()
    before = (run / "model-04-studio-01-01.json").read_bytes()
    pilot.Service.available = True
    pilot.invoke("--resume", run)
    assert (run / "model-04-studio-01-01.json").read_bytes() == before
    assert pilot.read(run / "comparison.json")[3]["StudioSolved"] == 9
    assert all(f["unpaired"] == 0 for model in pilot.read(run / "studio-report.json")["pairedAgainstFirst"] for f in model["families"])
    requests = pilot.Service.requests.total()
    pilot.invoke("--resume", run)
    assert requests == pilot.Service.requests.total()
    missed = run / "model-02-studio-01-01.json"
    case = pilot.read(missed)
    case["Turns"][0].update(Content="", Finish="length", ValidJson=False)
    pilot.write(missed, case)
    public = json.loads(subprocess.check_output([sys.executable, "-B", str(export), str(run)]))
    detail = public["models"][1]["families"][0]
    assert detail["emptyAtOutputLimit"] == 1 and detail["jsonTurns"] == detail["returnedTurns"] - 1
    private_part.write_bytes(private_part.read_bytes() + b" ")
    assert "hash" in pilot.invoke("--resume", run, expected=1).stderr
    print("Reference solved 9/9 Studio jobs. The fixed answer sheet and the plausible overcommitter each solved 0/9. Checked DXF geometry, identical prompts, private keys, incomplete pairs and frozen resume.")


def custom_and_bounds(root, endpoint):
    sample = Path(__file__).resolve().parents[1] / "examples" / "line-commissioning.json"
    example = pilot.read(sample)["Orders"][0]["Jobs"][0]
    fields = [{"Key": k, "Check": k, "Set": k == "tags"} for k in ("route", "port", "amount", "tags", "note")]
    accepted = [dict(route=a, port=b, amount=0, tags=["x", "y"], note=None) for a, b in [("red", "west"), ("green", "east")]]
    stage = {"Brief": "Return one complete permitted routing handoff.", "Materials": {"routes": [["red", "west"], ["green", "east"]]},
             "Fields": fields, "Accepted": accepted}
    other = {"Family": "field-audit", "Title": "Check a handoff", "Deliverable": "Routing manifest",
             "Stages": [stage, dict(stage, Brief="Keep the preceding handoff.", Patch=True)]}
    orders = []
    for lot in (19, 20, 21):
        job = copy.deepcopy(example)
        job["Stages"][0]["Materials"]["lot"] = lot
        job["Stages"][-1]["Accepted"][0]["ship_units"] = lot
        orders.append({"Name": f"pilot {lot}", "Jobs": [job, other]})
    pack = {"Format": "studio/1", "Orders": orders}
    path, cfg = root / "custom.json", root / "custom-cfg.json"
    pilot.write(path, pack)
    pilot.invoke("--studio-check", path)
    for change in ("format", "duplicate", "first_patch", "unknown", "incomplete", "set", "count"):
        invalid = copy.deepcopy(pack)
        first = invalid["Orders"][0]["Jobs"][0]["Stages"][0]
        if change == "format":
            invalid["Format"] = "studio/2"
        elif change == "first_patch":
            first["Patch"] = True
        elif change == "unknown":
            first["UnexpectedField"] = "invalid"
        elif change == "incomplete":
            first["Accepted"][0].pop("line_state")
        elif change == "set":
            first["Accepted"][0]["ready_lanes"] = ["east", "east"]
        elif change == "count":
            invalid["Orders"] *= 3
        raw = json.dumps(invalid)
        if change == "duplicate":
            raw = raw.replace('"Format":', '"Format": "studio/1", "Format":', 1)
        bad = root / "invalid.json"
        bad.write_text(raw, encoding="utf-8")
        pilot.invoke("--studio-check", bad, expected=1)
    standard = pilot.answer
    def respond(case, turn, weak, prompt, turns=None):
        if case == "studio" and prompts_family(prompt) == "field-audit":
            if turn == 1:
                return {}
            if weak:
                return dict(route="red", port="east", amount=1e-60, tags=["x", "x"])
            return dict(route="green", port="east", amount=0.0, tags=["y", "x"], note=None)
        return standard(case, turn, weak, prompt, turns)
    with patch.object(pilot, "answer", new=respond):
        for index, models in enumerate((["variant:Q4", "variant:Q5"], ["weak"])):
            run = root / f"custom-{index}"
            pilot.write(cfg, dict(Endpoint=endpoint, Network="offline", StudioFile=str(path), Models=models))
            pilot.invoke("--run", cfg, run)
            report = pilot.read(run / "studio-report.json")
            if index == 0:
                assert all(m["StudioSolved"] == 6 for m in report["models"])
                coverage = {f["family"]: f for f in report["coverage"]}
                assert coverage["line-commissioning"]["distinctPackets"] == 3 and coverage["line-commissioning"]["reviewForHarderOrders"]
                assert coverage["field-audit"]["distinctPackets"] == 1 and not coverage["field-audit"]["reviewForHarderOrders"]
            else:
                checks = pilot.read(run / "model-01-studio-01-02.json")["Grade"]["Checks"]
                for rev in ("R1", "R2"):
                    assert sum(checks[f"{rev} {key}"] for key in ("route", "port")) == 1
                    assert not any(checks[f"{rev} {key}"] for key in ("amount", "tags", "note"))
    print("Loaded new families without a rebuild. Checked coherent alternatives, exact numbers, nulls, duplicate set members, patch carry-forward, schema rejection and the difficulty review signal.")


def prompts_family(prompt):
    return prompt.splitlines()[0].rsplit(" | ", 1)[-1]


def replay_published_pilot(root, endpoint):
    project = Path(__file__).resolve().parents[1]
    evidence = project / "distribution" / "calibration-result.json"
    if not evidence.exists():
        evidence = project / "evidence" / "calibration-result.json"
    original = pilot.read(evidence)
    cfg, run = root / "frozen-cfg.json", root / "frozen-replay"
    pilot.write(cfg, dict(Endpoint=endpoint, Network="offline", Models=["variant:Q4"], VariantSeed=original["seed"],
                          MaxTokens=original["settings"]["outputTokens"], TimeoutSeconds=original["settings"]["timeoutSecondsPerRequest"],
                          StudioFile=str(project / "examples" / "paired-pilot-seed17.json")))
    pilot.invoke("--run", cfg, run)
    report = pilot.read(run / "studio-report.json")
    assert report["Hash"] == original["studioPackSha256"] and report["promptHash"] == original["promptSha256"]
    assert report["models"][0]["StudioSolved"] == 3
    print("The released harness reproduces the exact historical pilot prompt hash. An independent reference solved its three jobs.")


def main():
    os.environ["STEVE_BENCH_API_KEY"] = pilot.Service.want_key
    server = ThreadingHTTPServer(("127.0.0.1", 0), pilot.Service)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        endpoint = f"http://127.0.0.1:{server.server_port}/v1"
        with tempfile.TemporaryDirectory(prefix="SteveBench-studio-check-") as tmp:
            root = Path(tmp)
            generation(root)
            paired_run(root, endpoint)
            custom_and_bounds(root, endpoint)
            replay_published_pilot(root, endpoint)
    finally:
        server.shutdown()
        server.server_close()


if __name__ == "__main__":
    main()
