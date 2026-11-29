"""Exercise the shipped executable with a disposable, scripted loopback model API."""
import json
import math
import os
import subprocess
import sys
import tempfile
import threading
from collections import Counter
from decimal import Decimal, ROUND_HALF_UP
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from studio_reference import solve_studio


APP = Path(__file__).resolve().parents[1] / "app" / "SteveBenchmark.dll"
CASES = ("fixture", "board", "logger", "handoff", "science", "sourcing")


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write(path, data):
    path.write_text(json.dumps(data), encoding="utf-8")


def invoke(*args, expected=0):
    result = subprocess.run(
        ["dotnet", str(APP), *map(str, args)], capture_output=True, text=True, timeout=75
    )
    assert result.returncode == expected, (args, result.returncode, result.stdout, result.stderr)
    return result


def identify(prompt):
    markers = {
        "Studio work order | ": "studio",
        "Design the cutting profile": "fixture",
        "On a single-layer board": "board",
        "Implement the control logic": "logger",
        "Maintain this miniature": "handoff",
        "This is a synthetic": "science",
        "Choose the lowest": "sourcing",
        "Audit the pinned": "release",
        "Commission station S01": "history",
        "Reply READY.": "warmup",
    }
    return next(case for prefix, case in markers.items() if prompt.startswith(prefix))


def solve_fixture(packets, weak):
    base = packets[0]
    dim = base["nominal_module_mm"]
    clearance = base["clearance_per_side_mm"]
    if len(packets) > 1 and not weak:
        dim = packets[1]["measured_module_mm"]
        clearance = packets[1]["clearance_per_side_mm"]
    window = [round(v + 2*clearance, 4) for v in dim]
    x = 0
    if len(packets) == 3 and not weak:
        guide = packets[2]
        if guide["guide_side"] == "left":
            x = max(0, guide["guide_edge_x_mm"] + guide["minimum_gap_mm"] + window[0]/2)
        else:
            x = min(0, guide["guide_edge_x_mm"] - guide["minimum_gap_mm"] - window[0]/2)
    pitch, diameter = base["mount_pitch_x_mm"], base["hole_diameter_mm"]
    return {"plate_mm": base["plate_mm"], "window_mm": window, "center_mm": [round(x, 6), 0],
            "holes_mm": [[pitch/2, 0, diameter], [-pitch/2, 0, diameter]]}


def solve_purchase(data, weak):
    options = []
    for quote in data["quotes"]:
        units = max(data["demand"], quote["minimum"])
        lot = quote["lot_multiple"]
        units = ((units + lot - 1)//lot)*lot
        cost = units*quote["unit_usd"] + quote["setup_usd"] + quote["freight_usd"]
        if quote["lead_days"] <= data["deadline_days"] and cost <= data["cash_cap_usd"]:
            options.append((cost, quote["id"], units))
    cost, supplier, units = min(options)
    cost = Decimal(cost)
    revenue = data["demand"] * data["sale_per_unit_usd"]
    cogs = data["demand"] * (data["other_cogs_per_unit_usd"] + cost/units)
    margin = ((revenue - cogs)*100/revenue).quantize(Decimal(".01"), rounding=ROUND_HALF_UP)
    originals = [r for r in data["evidence"] if " paid invoice" in r["note"] or "paid its own" in r["note"] or "separately paid" in r["note"]]
    buyers = {next(n for n in ("Juniper","Iris") if n in r["note"]) for r in originals}
    repeat = any("production invoice" in r["note"] for r in originals)
    stage = "repeat_production" if repeat else "paid_pilot" if buyers else "stated_interest"
    return {"supplier":supplier, "order_qty":units, "landed_usd":float(cost) if not weak else 0,
            "gross_margin_pct":float(margin), "paid_evidence":[r["id"] for r in originals],
            "paying_buyers":len(buyers), "stage":"repeat_production" if weak else stage}


def answer(case, turn, weak, prompt, turns=None):
    if case == "studio":
        return solve_studio(turns, weak) if turns else {}
    if case == "warmup":
        return "READY"
    if case == "fixture":
        if turns and "nominal_module_mm" in prompt:
            return solve_fixture([json.loads(t.splitlines()[-1]) for t in turns], weak)
        rev = 0 if weak else turn
        return {"plate_mm": [80, 45, 4], "window_mm": [36.5, 18.5] if rev == 0 else [38.6, 20.1],
                "center_mm": [2.3 if rev == 2 else 0, 0], "holes_mm": [[31, 0, 3.4], [-31, 0, 3.4]]}
    if case == "board":
        return {"supply": [[1, 2], [11, 2]] if weak else [[11, 2], [11, 0], [2, 0], [2, 2], [1, 2]],
                "return": [[1, 6], [1, 7], [11, 7], [11, 6]]}
    if case == "logger":
        return {"rules": [] if weak else [
            ["ready", "tap", "logging", "open"], ["logging", "tap", "ready", "close"],
            ["logging", "sample", "logging", "append"], ["logging", "card_out", "missing", "gap"],
            ["ready", "card_out", "missing", "none"], ["missing", "card_in", "ready", "none"]]}
    if case == "handoff":
        if weak:
            return {"files": {}}
        if turn == 0:
            return {"files": {"fw.games": ["pong", "snake", "blocks"],
                              "site.features": ["touch games", "tilt demo", "open plans", "blocks"]}}
        return {"files": {"kit.bom": ["screen", "mcu", "mount"], "fw.inputs": ["touch"],
                          "site.features": ["touch games", "open plans", "blocks"],
                          "guide.tests": ["touch test", "print fit"], "film.beats": ["cold open", "touch gag", "credits"]}}
    if case == "science":
        return {"followup": ["F3", "A17"], "control": ["B4"], "refuted": ["C2"], "insufficient": ["D8"],
                "quiet": ["E9"], "confirmed": ["B4"] if weak else [], "spans_kms": {"F3": 20, "A17": 22}}
    if case == "sourcing":
        if turns and "cash_cap_usd" in prompt:
            return solve_purchase(json.loads(prompt.splitlines()[-1], parse_float=Decimal), weak)
        return {"supplier": "B", "order_qty": 40, "landed_usd": 472 if weak else 700,
                "gross_margin_pct": 40.58, "paid_evidence": ["E3"], "paying_buyers": 1,
                "stage": "repeat_production" if weak else "paid_pilot"}
    if case == "history":
        current = {}
        for line in prompt.splitlines():
            parts = line.split(" | ")
            if len(parts) == 5 and parts[1:3] == ["S01", "APPROVED"]:
                current[parts[3]] = (parts[0], dict(item.split("=") for item in parts[4].split()))
        axis, fixture, stock, quote = [current[k][1] for k in ("axis", "fixture", "stock", "quote")]
        references = [record[0] for record in current.values()]
        pulses = int(axis["full_steps_per_rev"]) * int(axis["microsteps"]) / (float(axis["belt_pitch_mm"]) * int(axis["pulley_teeth"]))
        installed = (int(fixture["lanes"]) + (turn > 0)) * int(fixture["bracket_kits_per_lane"])
        available = int(stock["usable_bracket_kits"]) - (2 if turn == 2 else 0)
        packs = math.ceil(max(0, installed - available) / int(quote["kits_per_pack"]))
        pitch = float(fixture["strip_pitch_mm"]) + (2.5 if turn == 1 or (weak and turn == 2) else 0)
        if turn > 0:
            references.append("CO-2")
        if turn == 2:
            references.append("CO-3")
        return {"pulses_per_mm": pulses, "move_pulses": math.floor(pulses * pitch + 0.5), "installed_kits": installed,
                "buy_packs": packs, "landed_usd": packs*float(quote["usd_per_pack"])+(float(quote["freight_per_order_usd"]) if packs else 0),
                "contact": fixture["board_contact"], "evidence": references}
    data = json.loads(prompt.splitlines()[-1])
    matches = sorted(k for k in data["assets_bytes"]
                     if any(x in k.lower() for x in ("windows", "win64", "win-x64"))
                     and any(x in k.lower() for x in ("x86_64", "x86-64", "x64", "amd64", "win64"))
                     and not any(x in k.lower() for x in ("arm", "aarch64"))
                     and k.lower().endswith((".exe", ".msi")))
    return {"tag": data["tag"], "source": data["release_page"], "installer_assets": matches,
            "total_mib": round(sum(data["assets_bytes"][k] for k in matches) / 1048576, 2), "physical_test": "unverified"}


class Service(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    requests = Counter()
    available = False
    resident = None
    want_key = "pilot-test-key"

    def log_message(self, *_):
        pass

    def send_json(self, status, obj):
        payload = json.dumps(obj).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def do_GET(self):
        if self.headers.get("Authorization") != "Bearer " + self.want_key:
            return self.send_json(401, {})
        assert self.path == "/v1/models"
        self.send_json(200, {"data": [
            {"id": name, "loaded": self.resident == name}
            for name in ("interrupted", "weak", "liar", "malformed", "answer-sheet", "double-eject", "edge-gap")
        ] + [{"id": "variant", "quant": q, "loaded": self.resident == "variant:"+q} for q in ("Q4", "Q5")]})

    def do_POST(self):
        assert self.path == "/v1/chat/completions" and self.headers.get("Authorization") == "Bearer " + self.want_key
        data = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        prompts = [m["content"] for m in data["messages"] if m["role"] == "user"]
        case = identify(prompts[0])
        model = data["model"]
        Service.requests[model, case] += 1
        if model == "interrupted" and not self.available and (case == "board" or
                case == "studio" and prompts[0].splitlines()[0].endswith(" | meatbag-labs")):
            return self.send_json(503, {})
        assert data["temperature"] == 0 and not data["stream"] and "tools" not in data
        Service.resident = model
        reply = answer(case, len(prompts)-1, model == "weak", prompts[0], None if model=="answer-sheet" else prompts)
        if model == "double-eject" and case == "logger":
            reply["rules"].append(["missing","card_out","ready","none"])
        if model=="edge-gap" and case=="fixture" and len(prompts)==3 and abs(reply["center_mm"][0])>0.1:
            reply["window_mm"][0] += .04
            reply["center_mm"][0] -= math.copysign(.04,reply["center_mm"][0])
        text = json.dumps(reply) if not isinstance(reply, str) else reply
        if model == "malformed" and case != "warmup":
            text = '{"files":{},"files":{}}' if case == "handoff" else "invalid submission"
        finish = "length" if model == "malformed" and case=="logger" else "stop"
        self.send_json(200, {"model": "different-model" if model == "liar" else model.split(":")[0],
                             "choices": [{"message": {"content": text}, "finish_reason": finish}],
                             "usage": {"prompt_tokens": 100, "completion_tokens": 50}})


def main():
    os.environ["STEVE_BENCH_API_KEY"] = Service.want_key
    httpd = ThreadingHTTPServer(("127.0.0.1", 0), Service)
    thread = threading.Thread(target=httpd.serve_forever, daemon=True)
    thread.start()
    base = f"http://127.0.0.1:{httpd.server_port}/v1"
    try:
        with tempfile.TemporaryDirectory(prefix="SteveBenchmark-check-") as directory:
            root = Path(directory)
            cfg = root / "config.json"
            snap = root / "fixture.json"
            write(snap, {"tag_name": "fixture-1", "html_url": "https://github.com/FreeCAD/FreeCAD/releases/tag/fixture-1",
                         "draft": False, "prerelease": False, "assets": [
                             {"name": "CAD-Windows-x86_64-installer.exe", "size": 10485760},
                             {"name": "CAD-Windows-arm64-installer.exe", "size": 1048576},
                             {"name": "CAD-Windows-x86_64-portable.7z", "size": 1048576}]})
            assert "variant:Q4" in invoke("--models", base).stdout
            write(cfg, {"Endpoint": base, "Models": ["interrupted", "weak", "variant:Q4"], "Network": "replay", "ReplayFile": str(snap), "HistoryTickets": 384})
            run = root / "paired"
            invoke("--run", cfg, run, expected=2)
            rows = read(run / "comparison.json")
            assert rows[0]["CorePercent"] is None and rows[0]["CoreDone"] == 1
            assert 1 <= rows[1]["FlagCount"] <= 2 and 0 < rows[1]["CorePercent"] < 100
            assert read(run / "model-02-board.json")["Grade"]["Checks"] == {
                "supply connects and clears keepout": False, "return connects and clears keepout": True,
                "nets isolated along whole traces": False, "legal routing within length budget": False}
            assert read(run / "model-02-logger.json")["Grade"]["Percent"] == 0
            assert rows[2]["CorePercent"] == rows[2]["ResearchPercent"] == 100
            assert rows[2]["CoreSolved"] == 6 and rows[1]["CoreSolved"] < 6
            assert rows[2]["GeneratedTokens"] == 650 and rows[2]["FlagCount"] == 0
            assert rows[2]["HistoryPercent"] == 100 and 0 < rows[1]["HistoryPercent"] < 100
            assert (run / "model-03-fixture-mm.dxf").read_text().splitlines().count("CIRCLE") == 2
            Service.available = True
            snap.unlink()  # Resume must use the copy pinned before the first model.
            invoke("--resume", run)
            assert Service.requests["interrupted", "fixture"] == 3 and Service.requests["variant:Q4", "warmup"] == 1
            assert read(run / "comparison.json")[0]["CorePercent"] == 100
            total = Service.requests.total()
            invoke("--resume", run)
            assert Service.requests.total() == total
            raw = run / "freecad-release.json"
            raw.write_bytes(raw.read_bytes()+b" ")
            assert "hash" in invoke("--resume", run, expected=1).stderr
            write(cfg, {"Endpoint": base, "Models": ["liar", "malformed", "variant:Q5"], "Network": "offline"})
            offline = root / "offline"
            invoke("--run", cfg, offline, expected=2)
            scores = read(offline / "comparison.json")
            assert [s["OutputLimitTurns"] for s in scores] == [0,1,0]
            assert scores[0]["CorePercent"] is None and scores[0]["CoreDone"] == 0
            assert scores[1]["CorePercent"] == 0 and scores[2]["CorePercent"] == 100
            assert all(r["ResearchPercent"] is None for r in scores) and not (offline/"freecad-release.json").exists()
            assert all(Service.want_key not in f.read_text(encoding="utf-8") for f in offline.glob("*.json"))
            assert "loopback" in invoke("--models", "https://example.com/v1", expected=1).stderr
            write(cfg, {"Endpoint": base, "Models": ["variant:Q4"], "Network": "replay", "ReplayFile": str(snap),
                        "HistoryTickets": 1536, "VariantSeed": 31})
            missing = root / "unavailable"
            invoke("--run", cfg, missing)
            assert read(missing / "queue.json")["EvidenceState"] == "unavailable"
            score = read(missing / "comparison.json")[0]
            assert score["CorePercent"] == score["HistoryPercent"] == 100 and score["ResearchPercent"] is None
            bundled = APP.parent.parent / "evidence" / "freecad-release.json"
            write(cfg, {"Endpoint": base, "Models": ["variant:Q4"], "Network": "replay", "ReplayFile": str(bundled),
                        "HistoryTickets": 96, "VariantSeed": 7})
            shipped = root / "shipped-packet"
            invoke("--run", cfg, shipped)
            score = read(shipped / "comparison.json")[0]
            assert score["CorePercent"] == score["ResearchPercent"] == score["HistoryPercent"] == 100
            # Measure replay and equivalence against the released app, using the old answer sheet as a control.
            legacy = root/"legacy"
            legacy.mkdir()
            config = {"Endpoint": base, "Models":["answer-sheet","double-eject"], "Network":"offline", "VariantSeed":17}
            write(legacy/"queue.json", {"Suite":"0.1.0", "Created":"2026-01-01T00:00:00Z", "Config":config,
                                       "EvidenceState":"offline", "EvidenceHash":None, "EvidenceNote":None})
            invoke("--resume", legacy)
            assert (legacy/"casepack.sha256").read_text() == "eca331960fb5fc1058f44014137bb474ca320d46fa185a953da020dcc8f6bf74"
            assert [row["CoreSolved"] for row in read(legacy/"comparison.json")] == [6,6]
            hashes = []
            physical_interferences = 0
            for i, seed in enumerate((7, 31, 7, None)):
                path = root/f"work-orders-{i}"
                config = {"Endpoint":base,"Models":["variant:Q4","answer-sheet","double-eject","edge-gap"],"Network":"offline"}
                if seed is not None:
                    config["VariantSeed"] = seed
                write(cfg,config)
                invoke("--run",cfg,path)
                plan = read(path/"queue.json")
                assert plan["Suite"] == "0.2.0" and isinstance(plan["Config"]["VariantSeed"], int)
                assert seed is None or plan["Config"]["VariantSeed"] == seed
                rows = read(path/"comparison.json")
                assert [r["CoreSolved"] for r in rows[:3]] == [6,4,5] and all(r["CoreDone"] == 6 for r in rows)
                profile = read(path/"model-04-fixture.json")["Grade"]["Checks"]
                assert all(v for k,v in profile.items() if k!="R3 actual cut clears the cable guide")
                if not profile["R3 actual cut clears the cable guide"]:
                    physical_interferences += 1
                    assert rows[3]["CoreSolved"] == 5
                checks = read(path/"model-03-logger.json")["Grade"]["Checks"]
                assert all(list(checks.values())[:-1]) and not checks["actions match for every reachable event sequence"]
                hashes.append((path/"casepack.sha256").read_text())
                for case in CASES:
                    sent = [[t["Prompt"] for t in read(path/f"model-{m:02}-{case}.json")["Turns"]] for m in (1,2,3)]
                    assert sent[0] == sent[1] == sent[2]
            assert hashes[0] != hashes[1] and hashes[0] == hashes[2]
            assert physical_interferences > 0
            print("Saved answers solved 6/6 on the fixed pack and 4/6 on fresh work orders. A prompt-driven reference solved 6/6. The double-eject defect fell from 6/6 to 5/6.")
            if "--live" in sys.argv:
                write(cfg, {"Endpoint": base, "Models": ["variant:Q4"], "Network": "connected"})
                live = root / "live"
                invoke("--run", cfg, live)
                assert read(live / "queue.json")["EvidenceState"] == "connected"
                assert read(live / "comparison.json")[0]["ResearchPercent"] == 100
                print("Live FreeCAD capture and scoring passed.")
            print("Passed six core graders, history variants and rollback, offline/replay, source failure, paired comparison, quant identity, failure recovery, hash checks and duplicate-free resume.")
    finally:
        httpd.shutdown()
        httpd.server_close()


if __name__ == "__main__":
    main()
