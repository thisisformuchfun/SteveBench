"""Validate all six independent reference designs, near misses and the model-free scoring path."""
import json
from http.server import ThreadingHTTPServer
from pathlib import Path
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


if __name__=="__main__":
    unittest.main()
