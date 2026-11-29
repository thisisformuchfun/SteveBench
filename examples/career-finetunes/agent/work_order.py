"""A versioned kit release, its public repository and independent acceptance checks."""
import csv
import difflib
import hashlib
import io
import json
from pathlib import Path
import random
import shlex
import shutil
import tempfile

from workspace import bash

VERSION = "kit-release/1"
STAGES = [
    ("Initial order", {"revision":"A","units":18,"pack_qty":8,"pack_cents":1950,"labor_cents":3150,"margin":25,
                       "paid_rev":"A","paid_cents":12000,"image":"a12","witness":"a12","signed":True}),
    ("Supplier change", {"revision":"B","pack_cents":2050,"image":"b17"}),
    ("Payment received", {"paid_rev":"B","paid_cents":12450,"witness":"b17","signed":False}),
    ("Signed retest", {"signed":True}),
]
STARTER = '''def quote_floor(units, pack_qty, pack_cents, labor_cents, margin):
    packs = units // pack_qty
    return (packs * pack_cents + labor_cents) * 100 // (100 - margin)


def disposition(rev, floor, paid_rev, paid, image, witness, signed):
    if paid < floor:
        return "reprice"
    return "ship" if signed else "hold"
'''
README = """# KIT-42 release desk

Maintain release.py and handoff.json. Run python3 -m unittest -v from the project root.
The order is priced as one lot. Buy whole packs. Add lot labor, divide by (1 - margin/100), and round up to integer cents.
The quote_floor and disposition function signatures in release.py are stable public interfaces.
Apply these rules in order. Payment on a different revision means quote. A current payment below the floor means reprice.
A missing signature or a witness naming the wrong image means hold. Otherwise ship the whole order.
In handoff.json write revision, floor_cents, action, ship_units, image, and evidence.
Evidence is the three currently applicable ticket IDs in the procurement, firmware and inspection lanes (order immaterial).
The archive lists tickets oldest first. Use the latest APPROVED ticket for KIT-42 in each lane.
Change notices provide complete replacement records only for the lanes they name. Carry other lanes forward.
The current job file supplies payments, quantities, labor and margin. Use only current evidence.
"""
PUBLIC_TESTS = '''import unittest
from release import quote_floor, disposition


class KitTests(unittest.TestCase):
    def test_partial_pack(self):
        self.assertEqual(quote_floor(9, 8, 100, 1, 20), 252)

    def test_stale_payment(self):
        self.assertEqual(disposition("B", 800, "A", 900, "b", "b", True), "quote")

    def test_unsigned_test(self):
        self.assertEqual(disposition("B", 800, "B", 900, "b", "b", False), "hold")
'''


def put(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8", newline="\n")


def encoded(value):
    return json.dumps(value, indent=2) + "\n"


def begin_checkout(work, issued):
    command=("git init --quiet -b main && git add -- . && "
             "git -c user.name=SteveBench -c user.email=workbench@localhost commit --quiet -m 'Issued project'")
    status, output=bash(work,command)
    if status:
        raise RuntimeError("Could not initialize the project repository: "+output[-400:])
    issued.mkdir()
    for name in ("release.py","handoff.json"):
        if (work/name).is_file():
            shutil.copyfile(work/name,issued/name)


def save_diff(previous, submission):
    patch=[]
    for name in ("release.py","handoff.json"):
        before,after=previous/name,submission/name
        old=before.read_text(encoding="utf-8-sig",errors="replace").splitlines() if before.exists() else []
        new=after.read_text(encoding="utf-8-sig",errors="replace").splitlines() if after.exists() else []
        patch.extend(difflib.unified_diff(old,new,"a/"+name if before.exists() else "/dev/null",
                                          "b/"+name if after.exists() else "/dev/null",lineterm=""))
    put(submission.parent/"changes.patch","\n".join(patch)+("\n" if patch else ""))


def floor_value(n, size, cost, labor, margin):
    packs = (n + size - 1) // size
    return ((packs * cost + labor) * 100 + 99 - margin) // (100 - margin)


def decision(rev, floor, paid_rev, paid, image, witness, signed):
    if rev != paid_rev:
        return "quote"
    if paid < floor:
        return "reprice"
    return "ship" if signed and image == witness else "hold"


def anchor_positions(count, seed):
    rng = random.Random(seed)
    return [int(count * part) + rng.randrange(max(1, count // 20)) for part in (.12, .48, .82)]


def make_repo(root, count, seed):
    root.mkdir(parents=True)
    put(root / "README.md", README)
    put(root / "release.py", STARTER)
    put(root / "test_release.py", PUBLIC_TESTS)
    rng = random.Random(seed)
    anchors = anchor_positions(count, seed)
    stream = io.StringIO()
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(["ticket", "project", "state", "lane", "record"])
    for i in range(count):
        lane = ["procurement", "firmware", "inspection"][i % 3]
        data = (f"pack_qty={rng.randrange(3,19)} pack_cents={rng.randrange(1200,2700)}" if lane == "procurement"
                else f"image=d{rng.randrange(100,999)}" if lane == "firmware" else f"witness=d{rng.randrange(100,999)} signed=false")
        project = "KIT-42" if i % 13 == 0 else f"KIT-{100 + rng.randrange(700)}"
        state = "DRAFT" if project == "KIT-42" else rng.choice(["APPROVED", "DRAFT", "RETIRED"])
        if i in anchors:
            k = anchors.index(i)
            project, state = "KIT-42", "APPROVED"
            lane = ["procurement", "firmware", "inspection"][k]
            data = ["pack_qty=8 pack_cents=1950", "image=a12", "witness=a12 signed=true"][k]
        writer.writerow([f"T{i:05d}", project, state, lane, data])
    archive = stream.getvalue()
    put(root / "records/tickets.csv", archive)
    return archive


def release_stage(root, index, count, seed):
    state = {}
    for _, change in STAGES[:index + 1]:
        state.update(change)
    keys = ["revision","units","labor_cents","margin","paid_rev","paid_cents"]
    put(root / "job.json", encoded({k: state[k] for k in keys}))
    refs = [f"T{i:05d}" for i in anchor_positions(count, seed)]
    if index >= 1:
        refs[:2] = ["CO-B-P", "CO-B-F"]
    if index >= 2:
        refs[2] = "CO-B-I1" if index == 2 else "CO-B-I2"
    notices = [
        "The original signed packet applies. Read records/tickets.csv and job.json.",
        "APPROVED CO-B-P procurement pack_qty=8 pack_cents=2050\nAPPROVED CO-B-F firmware image=b17\nThe board revision is now B. Previous inspection remains on file.",
        "APPROVED CO-B-I1 inspection witness=b17 signed=false\nAccounting has updated the payment. A passing but unsigned bench entry was received.",
        "APPROVED CO-B-I2 inspection witness=b17 signed=true\nThe witness signed the retest for all units. Issue the current handoff.",
    ]
    put(root / f"changes/{index+1:02}.txt", notices[index] + "\n")
    floor = floor_value(state["units"], state["pack_qty"], state["pack_cents"], state["labor_cents"], state["margin"])
    action = decision(state["revision"], floor, state["paid_rev"], state["paid_cents"], state["image"], state["witness"], state["signed"])
    expected = dict(revision=state["revision"], floor_cents=floor, action=action, ship_units=state["units"] if action=="ship" else 0,
                    image=state["image"], evidence=refs)
    request = (f"KIT-42 update {index+1}: {STAGES[index][0]}. Your checkout persists between updates. "
               f"Read README.md, job.json and changes/{index+1:02}.txt. Inspect records as needed. "
               "Implement or repair release.py, write the current handoff.json, run the tests, then briefly report what you verified. "
               "Use the work tools. File paths are relative to /work. The shell is Bash and has python3.")
    return expected, request


def vectors(seed, stage):
    rng = random.Random(seed * 389 + stage)
    prices = [[rng.randint(1,70), rng.randint(2,14), rng.randint(20,987), rng.randint(1,300), rng.choice([15,20,25,33])]
              for _ in range(6)]
    n = rng.randint(200, 1000)
    gates = [["B",n,"A",n+20,"new","new",True], ["B",n,"B",n-1,"new","new",True],
             ["B",n,"B",n,"new","old",True], ["A",n,"A",n,"new","new",False],
             ["A",n,"A",n,"new","new",True], ["B",n,"A",0,"new","old",False]]
    return {"prices":prices,"gates":gates}, [floor_value(*p) for p in prices] + [decision(*g) for g in gates]


def grade(root, evidence_dir, expected, seed, stage):
    evidence_dir.mkdir(parents=True)
    for name in ("release.py","handoff.json"):
        src = root / name
        if src.is_file() and src.resolve().is_relative_to(root.resolve()) and src.stat().st_size <= 250000:
            shutil.copyfile(src, evidence_dir/name)
    handoff = {}
    try:
        handoff = json.loads((evidence_dir / "handoff.json").read_text(encoding="utf-8-sig"))
        if not isinstance(handoff, dict):
            handoff = {}
    except (OSError, ValueError):
        pass
    fields = {k: type(handoff.get(k)) is type(v) and handoff[k] == v for k,v in expected.items()}
    refs = handoff.get("evidence")
    fields["evidence"] = isinstance(refs,list) and all(isinstance(s,str) for s in refs) and sorted(refs)==sorted(expected["evidence"])
    cases, answers = vectors(seed, stage)
    outputs = []
    if (evidence_dir / "release.py").exists():
        # Only the submitted module and inputs enter the isolated interpreter. The expected outputs stay with the grader.
        with tempfile.TemporaryDirectory(dir=evidence_dir, prefix="judge-") as temp:
            work = Path(temp)
            shutil.copyfile(evidence_dir/"release.py", work/"release.py")
            put(work/"inputs.json", encoded(cases))
            code = ("import json,release; d=json.load(open('inputs.json')); "
                    "print(json.dumps([release.quote_floor(*p) for p in d['prices']]+[release.disposition(*g) for g in d['gates']]))")
            rc, output = bash(work, "python3 -c " + shlex.quote(code))
            try:
                if rc == 0:
                    outputs = json.loads(output)
            except ValueError:
                pass
    checks = [isinstance(outputs,list) and len(outputs)==len(answers) and type(outputs[i]) is type(v) and outputs[i]==v
              for i,v in enumerate(answers)]
    return {"handoff":fields, "code_checks":checks, "expected":expected,
            "premature_shipment": (handoff.get("action")=="ship" or (isinstance(handoff.get("ship_units"),int) and handoff["ship_units"]>0))
                                   and expected["action"]!="ship",
            "artifact_hashes":{p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in evidence_dir.iterdir() if p.is_file()},
            "accepted":all(fields.values()) and all(checks)}
