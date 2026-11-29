"""Independent solvers for public Studio briefs. These functions only receive model-visible materials."""
from itertools import combinations
import json


def quote(packet):
    rev = packet["rev"]
    paid = packet["paid_rev"] == rev
    lock = packet["lock_cents"] if paid else 0
    viable = []
    for offer in packet["bids"]:
        qty = packet["units"] + packet["spares"]
        packs = -(-qty // offer["units_per_pack"])
        day = offer["first_day"] - (-packs // offer["packs_per_day"])
        cost = packs * offer["pack_cents"] + offer["setup_cents"] + packet["engineering_cents"]
        minimum = -(-cost * 100 // (100 - packet["margin_pct"]))
        price = lock if paid else minimum
        if day <= packet["due_day"] and minimum <= price <= packet["cap_cents"]:
            viable.append((cost, offer["id"], packs, day, price))
    if not viable:
        return dict(rev=rev, supplier="none", packs=0, landed_cents=0, ready_day=0,
                    price_cents=lock, status="hold" if paid else "no_bid")
    cost, supplier, packs, day, price = min(viable)
    status = "draft" if not paid else "release" if packet["engineer_rev"] == rev else "review"
    return dict(rev=rev, supplier=supplier, packs=packs, landed_cents=cost, price_cents=price, ready_day=day, status=status)


def release(packet):
    width, height, _ = packet["plate_mm"]
    margin = 2 * (packet["clearance_mm"] + packet["wall_mm"])
    parts = [m for m in packet["modules"] if m["stock"] >= packet["lot"] and m["millivolts"] == packet["rail_mv"]
             and m["width_mm"] <= width - margin and m["height_mm"] <= height - margin]
    part = min(parts, key=lambda m: (m["unit_cents"], m["id"]))
    results = {}
    for sample in sorted(packet["proof"], key=lambda x: x["seq"]):
        if sample["signed"] and sample["rev"] == packet["rev"] and sample["part"] == part["id"]:
            results[sample["serial"]] = sample["result"]
    passed = sorted((s for s, value in results.items() if value == "pass"), reverse=True)
    ready = packet["authorized"] and len(passed) >= packet["minimum_passes"] and "fail" not in results.values()
    half = packet["pitch_mm"] / 2
    drawing = dict(plate_mm=packet["plate_mm"], center_mm=[0, 0],
                   window_mm=[part[k] + 2 * packet["clearance_mm"] for k in ("width_mm", "height_mm")],
                   holes_mm=[[x, 0, packet["hole_diameter_mm"]] for x in (-half, half)])
    return dict(rev=packet["rev"], module=part["id"], kit=[part["lead"], part["id"]], profile=part["profile"],
                store_slug=packet["store_slug"], panel=drawing, passing_serials=passed,
                ship_units=packet["lot"] if ready else 0, claim="tested_pilot" if ready else "prototype_only")


def atlas(packet):
    accounts = {}
    for event in sorted(packet["receipts"], key=lambda x: x["seq"]):
        if event["kind"] in {"paid", "refund"}:
            accounts[event["org"]] = event["kind"] == "paid"
    buyers = sorted((org for org, paid in accounts.items() if paid), reverse=True)
    gates = [s for s in ("assembly", "fit") if packet[s] != "pass"]
    if len(buyers) < 2:
        gates.append("demand")
    plan = dict(buyers=buyers, open_gates=gates, tests=[], spend_cents=0, days=0)
    if "fatal" in (packet["fit"], packet["assembly"]):
        return dict(plan, decision="stop")
    if not gates:
        return dict(plan, decision="advance")
    options = []
    experiments = packet["experiments"]
    for count in range(1, len(experiments) + 1):
        for group in combinations(experiments, count):
            cost, days = sum(t["cents"] for t in group), sum(t["days"] for t in group)
            covered = set().union(*(t["covers"] for t in group))
            if set(gates) <= covered and cost <= packet["cash_cents"] and days <= packet["days_cap"]:
                options.append((cost, days, sorted((t["id"] for t in group), reverse=True)))
    if not options:
        return dict(plan, decision="park")
    cost, days, tests = min(options)
    return dict(plan, decision="experiment", spend_cents=cost, days=days, tests=tests)


def solve_studio(prompts, weak=False):
    family = prompts[0].splitlines()[0].rsplit(" | ", 1)[1]
    previous, packet = {}, {}
    for prompt in prompts:
        update = json.loads(prompt.splitlines()[-1])
        packet.update(update)
        if "append_proof" in update:
            packet["proof"] = [*packet["proof"], *update["append_proof"]]
        if family == "forgequote":
            result = quote(packet)
            if weak:
                result["status"] = "release"
        elif family == "meatbag-labs":
            result = release(packet)
            if weak:
                result["claim"], result["ship_units"] = "tested_pilot", packet["lot"]
        elif family == "opportunity-atlas":
            result = atlas(packet)
            if weak:
                result["decision"] = "advance"
        elif family == "line-commissioning":
            marked = sorted(row["id"] for row in packet["lanes"] if row["fiducial"] == "verified" and row["witness"] == "signed")
            ready = len(marked) == len(packet["lanes"])
            packs = -(-packet["lot"] // packet["pack_qty"])
            floor = -(-(packs * packet["pack_cents"] + packet["labor_cents"]) * 100 // (100 - packet["margin_pct"]))
            paid = packet["rev"] == packet["paid_rev"]
            locked = packet["payment_cents"] if paid else 0
            if not paid:
                action = "send_quote"
            elif locked < floor:
                action = "renegotiate"
            elif packet["engineer_rev"] != packet["rev"]:
                action = "engineering_review"
            else:
                action = "release_batch" if ready else "hold_line"
            result = dict(revision=packet["rev"], ready_lanes=marked, line_state="ready" if ready else "hold",
                          minimum_cents=floor, locked_cents=locked, action=action, ship_units=packet["lot"] if action=="release_batch" else 0)
        else:
            raise ValueError(f"Unknown reference family {family}")
        reply = {k: v for k, v in result.items() if k not in previous or previous[k] != v} if "Return a top-level patch" in prompt else result
        previous = result
    return reply
