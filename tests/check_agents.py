"""Exercise real harness sessions against a scripted provider, independently of model quality."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"examples/career-finetunes/agent"))
from harnesses import Harness
from inference import Inference
from jobs import from_pack
import work_order as kit
from workspace import bash


class Provider(BaseHTTPRequestHandler):
    def log_message(self,*_):
        pass

    def do_GET(self):
        body=json.dumps({"data":[{"id":"fixture"}]}).encode()
        self.send_response(200 if self.path=="/v1/models" else 404)
        self.send_header("Content-Length",str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        data=json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        self.send_response(200)
        self.send_header("Content-Type","text/event-stream")
        self.end_headers()

        def frame(delta=None,finish=None,usage=None):
            event={"id":"fixture","object":"chat.completion.chunk","created":1,"model":data["model"],
                   "choices":[{"index":0,"delta":delta or {},"finish_reason":finish}] if not usage else []}
            if usage: event["usage"]=usage
            self.wfile.write(("data: "+json.dumps(event)+"\n\n").encode())
        frame({"role":"assistant"})
        if data.get("tools") and data["messages"][-1]["role"]!="tool":
            frame({"tool_calls":[{"index":0,"id":"call_write","type":"function","function":{
                "name":"work_write","arguments":json.dumps({"path":"fixture.txt","content":"witnessed"})}}]})
            frame(finish="tool_calls")
        else:
            frame({"content":"Done."})
            frame(finish="stop")
        frame(usage={"prompt_tokens":100,"completion_tokens":12,"total_tokens":112})
        self.wfile.write(b"data: [DONE]\n\n")


class AgentChecks(unittest.TestCase):
    def test_packaged_cli_with_existing_server(self):
        with ThreadingHTTPServer(("127.0.0.1",0),Provider) as provider, tempfile.TemporaryDirectory() as tmp:
            threading.Thread(target=provider.serve_forever,daemon=True).start()
            try:
                out=Path(tmp)/"run"
                completed=subprocess.run([str(ROOT/"share/SteveBenchmark.exe"),"--legacy-agent-run","--endpoint",
                                f"http://127.0.0.1:{provider.server_port}/v1","--server-model","fixture",
                                "--harness","pi","--stages","1","--out",str(out)],check=True,timeout=120,capture_output=True)
                self.assertIn(b"Run folder:",completed.stdout)
                run=json.loads((out/"run.json").read_text())
                self.assertEqual(run["status"],"complete")
                self.assertEqual(run["cells"][0]["model"],"fixture")
                stage=run["cells"][0]["stages"][0]
                self.assertFalse(stage["grade"]["accepted"])
                self.assertEqual([t["tool"] for t in stage["tools"]],["write"])
                self.assertEqual(stage["requests"][-1]["input_tokens"],100)
            finally:
                provider.shutdown()

    def test_real_sessions_and_metering(self):
        with ThreadingHTTPServer(("127.0.0.1",0),Provider) as provider, tempfile.TemporaryDirectory() as tmp:
            threading.Thread(target=provider.serve_forever,daemon=True).start()
            try:
                for kind in ("opencode","pi"):
                    with self.subTest(harness=kind), Inference(f"http://127.0.0.1:{provider.server_port}/v1","fixture",1024,5) as api:
                        root=Path(tmp)/kind
                        work=root/"repo"; work.mkdir(parents=True)
                        h=Harness(kind,root/"client",work,"fixture",api.url,131072,1024,"off")
                        first=h.turn(root/"01","Create fixture.txt with the workspace tool.",90)
                        self.assertEqual((work/"fixture.txt").read_text(),"witnessed")
                        self.assertTrue(first["session"])
                        self.assertEqual([t["tool"] for t in first["tools"]],["write"])
                        self.assertTrue(all(r["returned_model"]=="fixture" and r["input_tokens"]==100 for r in api.records))
                        api.stage=2
                        second=h.turn(root/"02","Update the same project.",90)
                        self.assertEqual(second["session"],first["session"])
                        self.assertIsNone(second["failure"])
            finally:
                provider.shutdown()

    def test_executable_grading(self):
        reference=("def quote_floor(n,q,c,l,m):\n return (((n+q-1)//q*c+l)*100+99-m)//(100-m)\n"
                   "def disposition(r,f,p,a,i,w,s):\n return 'quote' if r!=p else 'reprice' if a<f else "
                   "'ship' if s and i==w else 'hold'\n")
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp)
            work=root/"test workspace"
            kit.make_repo(work,96,17)
            kit.begin_checkout(work,root/"issued")
            status, head=bash(work,"git rev-parse --verify HEAD")
            self.assertEqual(status,0)
            self.assertEqual(len(head.strip()),40)
            rc,_=bash(work,"test -f /work/release.py && test ! -e /mnt/c && test ! -d /home")
            self.assertEqual(rc,0)
            expected,_=kit.release_stage(work,0,96,17)
            original=kit.grade(work,root/"uncorrected",expected,17,0)
            self.assertFalse(original["accepted"])
            self.assertFalse(all(original["code_checks"]))
            kit.put(work/"release.py",reference)
            for i in range(4):
                expected,_=kit.release_stage(work,i,96,17)
                kit.put(work/"handoff.json",kit.encoded(expected))
                graded=kit.grade(work,root/f"accepted-{i}",expected,17,i)
                self.assertTrue(graded["accepted"])
                if i==0:
                    kit.save_diff(root/"issued",root/"accepted-0")
                    self.assertIn("+++ b/handoff.json",(root/"changes.patch").read_text())
                if i==2:
                    kit.put(work/"handoff.json",kit.encoded(dict(expected,action="ship",ship_units=18)))
                    self.assertTrue(kit.grade(work,root/"premature",expected,17,i)["premature_shipment"])

    def test_native_studio_import(self):
        source=ROOT/"examples/career-finetunes/work-orders.json"
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp)
            jobs,manifest=from_pack(source,root)
            self.assertEqual(len(jobs),len(manifest["Jobs"]))
            for job in jobs:
                cell=root/job.id; work=cell/"checkout"
                job.checkout(work)
                previous={}
                for i,stage in enumerate(job.data["Stages"]):
                    _,prompt=job.update(work,i)
                    public=(work/f"incoming/{i+1:02}.json").read_text()
                    self.assertNotIn('"Accepted"',public+prompt)
                    answer=stage["Accepted"][0]
                    patch={k:v for k,v in answer.items() if v!=previous.get(k)} if stage.get("Patch") else answer
                    kit.put(work/"handoff.json",kit.encoded(patch))
                    result=job.grade(work,cell/f"{i+1:02}"/"submission",None,i)
                    self.assertTrue(result["accepted"])
                    previous=answer


if __name__=="__main__":
    unittest.main()
