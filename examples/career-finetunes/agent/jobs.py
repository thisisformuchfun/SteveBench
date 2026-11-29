"""File-backed work orders and native Studio pack import."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess

import work_order as kit


class KitJob:
    id = "kit-release"
    name = "Kit release code and traveler"
    titles = [title for title, _ in kit.STAGES]

    def __init__(self, args):
        self.args = args

    def checkout(self, work):
        return kit.make_repo(work, self.args.records, self.args.seed)

    def update(self, work, index):
        return kit.release_stage(work, index, self.args.records, self.args.seed)

    def grade(self, work, folder, key, index):
        return kit.grade(work, folder, key, self.args.seed, index)


class StudioJob:
    def __init__(self, ident, job, file, exe):
        self.id, self.name, self.file, self.exe = ident, job["Title"], file, exe
        self.data = job
        self.titles=[f"Revision {i+1}" for i in range(len(job["Stages"]))]

    def checkout(self, work):
        work.mkdir(parents=True)
        kit.put(work/"README.md",f"# {self.name}\n\n{self.data['Deliverable']}. Read each incoming work order. "
                "Save the requested JSON in handoff.json. The project, tools and agent session persist between revisions.\n")
        return ""

    def update(self, work, index):
        stage=self.data["Stages"][index]
        mode=("A top-level patch is accepted. Omitted keys carry forward from the previous submission."
              if stage.get("Patch") else "Return a complete handoff.")
        public={"deliverable":self.data["Deliverable"],"brief":stage["Brief"],"materials":stage["Materials"],
                "allowed_fields":[field["Key"] for field in stage["Fields"]],"mode":mode}
        path=f"incoming/{index+1:02}.json"
        kit.put(work/path,kit.encoded(public))
        return None,(f"{self.name}, update {index+1}. Read {path}, use /work and its real tools as needed, "
                     "then save the resulting JSON object in handoff.json and verify it. "+mode)

    def grade(self, work, folder, _, index):
        folder.mkdir(parents=True)
        file=work/"handoff.json"
        if file.is_file() and file.resolve().is_relative_to(work.resolve()) and file.stat().st_size<=262144:
            shutil.copyfile(file,folder/"handoff.json")
        cell=folder.parent.parent
        revisions=[cell/f"{i+1:02}"/"submission/handoff.json" for i in range(index+1)]
        raw=subprocess.check_output([str(self.exe),"--studio-grade",str(self.file),self.id,*map(str,revisions)],
                                    timeout=30,encoding="utf-8")
        result=json.loads(raw)
        artifact=folder/"handoff.json"
        return {"handoff":result["fields"],"code_checks":[],"flags":result["flags"],"premature_shipment":False,
                "accepted":result["accepted"],
                "artifact_hashes":{"handoff.json":hashlib.sha256(artifact.read_bytes()).hexdigest()} if artifact.exists() else {}}


def from_pack(source, run):
    exe=Path(__file__).resolve().parents[3]/"share/SteveBenchmark.exe"
    frozen=run/"studio-pack.json"
    if source.stat().st_size>2*1024*1024:
        raise ValueError("Studio packs may be at most 2 MiB")
    shutil.copyfile(source,frozen)
    receipt=json.loads(subprocess.check_output([str(exe),"--studio-check",str(frozen)],timeout=30,encoding="utf-8"))
    data=json.loads(frozen.read_text(encoding="utf-8-sig"))
    jobs=[StudioJob(f"studio-{oi:02}-{ji:02}",job,frozen,exe)
          for oi,order in enumerate(data["Orders"],1) for ji,job in enumerate(order["Jobs"],1)]
    if [j.id for j in jobs]!=[j["Id"] for j in receipt["Jobs"]]:
        raise ValueError("Native work order index does not match this pack")
    return jobs,receipt
