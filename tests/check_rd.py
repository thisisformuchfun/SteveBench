"""Validate all six independent reference designs, near misses and the model-free scoring path."""
import json
from http.server import ThreadingHTTPServer
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import threading
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT/"benchmark"))
import run
import judge
from check_agents import Provider
sys.path.insert(0, str(ROOT/"tools"))
import rd_results


class ResearchDesignTests(unittest.TestCase):
    def test_all_reference_designs_resolve(self):
        for case in run.CASES:
            with self.subTest(case=case["id"]):
                checks = judge.grade(case, ROOT/"benchmark/reference"/case["id"])
                self.assertEqual(checks, dict.fromkeys(case["checks"], True))

    def test_blank_submissions_never_resolve(self):
        with tempfile.TemporaryDirectory() as tmp:
            for case in run.CASES:
                self.assertEqual(judge.grade(case, Path(tmp)), dict.fromkeys(case["checks"], False))

    def test_near_misses(self):
        deck = {"source":[18,14],"detector":[76,15],"controller":[50,47]}
        self.assertEqual(judge.deck(deck), [True, True, False, True, True])
        circuit = {"dim":{"r_kohm":680,"c_pf":10},"bright":{"r_kohm":33,"c_pf":150}}
        self.assertEqual(judge.frontend(circuit), [True, True, True, False, True])
        self.assertEqual(judge.capture_expected([(65000,111),(65001,90),(65031,110),(65032,120)]), [0])
        problem = {"slots":4,"ram":4,"drain":[0,4,0,4],"frames":[[0,1,1,4],[1,2,1,4]]}
        self.assertTrue(judge.feasible(problem, [0,2]))
        self.assertFalse(judge.feasible(problem, [0,1]))
        self.assertFalse(judge.feasible(problem, [False,2]))
        self.assertIsNone(judge.demod_expected([1, None, 2, None, 3]))
        self.assertEqual(judge.crc(b"123456789"), 0xF4)

    def test_manifest(self):
        self.assertEqual(len(run.CASES), 6)
        self.assertEqual(len({c["id"] for c in run.CASES}), 6)
        self.assertEqual(len(run.fingerprint()),64)
        for case in run.CASES:
            brief = (ROOT/"benchmark/cases"/case["id"]/"README.md").read_text(encoding="utf-8")
            self.assertIn(case["artifact"], brief)
            self.assertEqual(len(set(case["checks"])),5)

    def test_interrupted_stream_keeps_measured_tokens(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder=Path(tmp)
            (folder/"server.log").write_text("\n".join([
                "| task 0 | init sampler, took 1 ms, tokens: text = 1500, total = 1500",
                "| task 0 | n_gen = 100, tg = 5.0 t/s",
                "| task 0 | n_gen = 125, tg = 6.0 t/s",
                "| task 0 |        eval time = 22000 ms / 132 tokens",
                "| task 1 | init sampler, took 1 ms, tokens: text = 2000, total = 2000",
                "| task 1 | n_gen = 200, tg = 10.0 t/s",
            ]),encoding="utf-8")
            cases=[{"id":"one","requests":1,"peak_input":1500},{"id":"two","requests":1,"peak_input":0}]
            timing=rd_results.decode_timing(folder,cases)
            self.assertEqual(timing["median_tokens_per_second"],8.0)
            self.assertEqual(timing["case_tokens"],{"one":{"peak_input":1500,"generated_at_least":132},
                                                "two":{"peak_input":2000,"generated_at_least":200}})
            self.assertNotIn("case_tokens",rd_results.decode_timing(folder,cases[:1]))

    def test_packaged_harness_issues_every_brief(self):
        # This provider writes fixture.txt, which is a valid tool call and a failed
        # design for all six specifications. Its evidence stays in this temporary run.
        with ThreadingHTTPServer(("127.0.0.1",0),Provider) as provider, tempfile.TemporaryDirectory() as tmp:
            threading.Thread(target=provider.serve_forever,daemon=True).start()
            try:
                out=Path(tmp)/"run"
                result=subprocess.run([str(ROOT/"share/SteveBenchmark.exe"),"--agent-run","--harness","pi",
                    "--endpoint",f"http://127.0.0.1:{provider.server_port}/v1","--server-model","fixture","--out",str(out)],
                    capture_output=True,timeout=180)
                self.assertEqual(result.returncode,0,result.stdout+result.stderr)
                receipt=json.loads((out/"receipt.json").read_text())
                self.assertEqual(receipt["status"],"complete")
                self.assertEqual(receipt["suite_sha256"],run.fingerprint())
                self.assertEqual([c["id"] for c in receipt["cases"]],[c["id"] for c in run.CASES])
                for c in receipt["cases"]:
                    self.assertEqual((c["status"],c["tools"],c["requests"]),("failed",1,2))
                    self.assertEqual(set(c["checks"].values()),{False})
                    self.assertEqual((out/c["id"]/"workspace/fixture.txt").read_text(),"witnessed")
            finally:
                provider.shutdown()

    def test_published_receipts_reject_partial_and_tampered_runs(self):
        folders=sorted((ROOT/"benchmark/results").glob("*-pi"))
        if not folders:
            self.skipTest("The local checkout has no published runs yet.")
        for folder in folders:
            model=next(m for m in rd_results.MODELS if folder.name==m["id"]+"-pi")
            original=rd_results.verified(folder,model)
            with tempfile.TemporaryDirectory() as tmp:
                copy=Path(tmp)/"run"
                shutil.copytree(folder,copy)
                partial=dict(original,cases=original["cases"][:-1])
                run.save(copy/"receipt.json",partial)
                with self.assertRaises(ValueError): rd_results.verified(copy,model)
                changed=dict(original,inference=dict(original["inference"],components={"lora":"unregistered"}))
                run.save(copy/"receipt.json",changed)
                with self.assertRaises(ValueError): rd_results.verified(copy,model)
                run.save(copy/"receipt.json",original)
                spec=run.CASES[0]
                path=copy/spec["id"]/"submission"/spec["artifact"]
                path.parent.mkdir(exist_ok=True,parents=True)
                path.write_text('{"changed":true}',encoding="utf-8")
                with self.assertRaises(ValueError): rd_results.verified(copy,model)


if __name__=="__main__":
    unittest.main()
