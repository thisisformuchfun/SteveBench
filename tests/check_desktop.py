"""Windows integration check. Inference is served only by disposable scripted fixtures."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import threading
import time
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from check_pilot import APP, answer, identify


class Fixture(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def handle(self):
        try:
            super().handle()
        except (ConnectionResetError, BrokenPipeError):
            pass

    def log_message(self, *_):
        pass

    def send_data(self, code, obj):
        raw = json.dumps(obj).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def allowed(self):
        got = self.headers.get("Authorization", "")
        if not self.server.key and got:
            self.server.leak = True
        return got == ("Bearer " + self.server.key if self.server.key else "")

    def do_GET(self):
        if self.path == "/weights":
            payload = b"verified-model-contents" * 4096
            offset = int(self.headers.get("Range", "bytes=0-")[6:-1])
            self.server.ranges.append(offset)
            self.send_response(206 if offset else 200)
            if offset:
                self.send_header("Content-Range", f"bytes {offset}-{len(payload)-1}/{len(payload)}")
            self.send_header("Content-Length", str(len(payload)-offset))
            self.end_headers()
            self.wfile.write(payload[offset:])
            return
        if self.path != "/v1/models":
            return self.send_data(404, {})
        self.server.catalog_reads += 1
        if self.server.model == "unrelated-local-service":
            self.allowed()
            return self.send_data(200, {"status": "ready"})
        if not self.allowed():
            return self.send_data(401, {})
        self.send_data(200, {"data": [{"id": self.server.model, "loaded": True}, {"id": "text-embedding-test", "type": "embedding"},
                                      {"id": "remote-only:cloud", "remote_host": "cloud.example"}]})

    def do_POST(self):
        if not self.allowed():
            return self.send_data(401, {})
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        if self.path != "/v1/chat/completions" or body["model"] != self.server.model:
            return self.send_data(400, {})
        prompts = [m["content"] for m in body["messages"] if m["role"] == "user"]
        time.sleep(self.server.delay)
        work = answer(identify(prompts[0]), len(prompts)-1, False, prompts[0], prompts)
        self.send_data(200, {"model": body["model"], "choices": [{"message": {"content": work if isinstance(work,str) else json.dumps(work)}, "finish_reason":"stop"}],
                             "usage": {"prompt_tokens": 218, "completion_tokens": 51}})


def make_server(port, key, name, delay):
    server = ThreadingHTTPServer(("127.0.0.1", port), Fixture)
    server.key, server.model, server.delay, server.leak = key, name, delay, False
    server.catalog_reads = 0
    return server


def gguf(path, ple=False):
    def string(s):
        blob = s.encode()
        return struct.pack("<Q",len(blob))+blob
    pairs = [("general.architecture","fixture"),("general.type","model")]
    if ple:
        pairs.append(("fixture.ple.layers","example"))
    path.write_bytes(struct.pack("<4sIQQ",b"GGUF",3,1,len(pairs))+
                     b"".join(string(k)+struct.pack("<I",8)+string(v) for k,v in pairs))


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--preview",type=Path)
    p.add_argument("--portable",type=Path)
    args = p.parse_args()
    if args.preview:
        args.preview = args.preview.resolve()
        args.preview.parent.mkdir(parents=True,exist_ok=True)
    services = [make_server(0,key,"fixture-sunrise",.32) for key in ("desktop-fixture-key","")]
    services.append(make_server(0,"","unrelated-local-service",0))
    with tempfile.TemporaryDirectory(prefix="SteveBench-desktop-") as tmp:
        root = Path(tmp)
        for server in services:
            threading.Thread(target=server.serve_forever,daemon=True).start()
        try:
            endpoint = f"http://127.0.0.1:{services[0].server_port}/v1"
            cache = root/"models"
            cache.mkdir()
            gguf(cache/"local-fixture.gguf")
            gguf(cache/"local-ple-fixture.gguf",True)
            gguf(cache/"split-fixture-00001-of-00002.gguf")
            gguf(cache/"mmproj-ignore.gguf")
            library=root/"library"
            catalog=json.loads((APP.parent.parent/"src"/"Assets"/"catalog.json").read_text(encoding="utf-8-sig"))
            catalog["Updated"]=datetime.now(timezone.utc).isoformat()
            model_id="desktop-fixture/cached-chat"; revision="a"*40; filename="cached-chat-Q4_K_M.gguf"
            cached=library/"models"/model_id/revision/"Q4_K_M"/filename
            cached.parent.mkdir(parents=True)
            gguf(cached)
            data=cached.read_bytes()
            catalog["Models"].append({"Id":model_id,"Revision":revision,"Rank":0,"Parameters":135000000,
                                      "Shape":{"Layers":30,"Context":8192,"KvBytesPerToken":40960,"FromHeader":False},
                                      "Weights":[{"Quant":"Q4_K_M","Bits":4,"Preference":0,"Files":[{"Path":filename,"Bytes":len(data),"Hash":hashlib.sha256(data).hexdigest()}]}]})
            (library/"catalog-v1.json").write_text(json.dumps(catalog),encoding="utf-8")
            env = dict(os.environ, DOTNET_CLI_HOME=tmp, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1",
                       STEVE_BENCH_HOME=str(root/"library"),
                       STEVE_BENCH_API_KEY=services[0].key, STEVE_BENCH_ENDPOINT=endpoint, STEVE_BENCH_MODEL_PATH=str(cache),
                       STEVE_TEST_PYTHON=sys.executable, STEVE_TEST_FIXTURE_FILE=str(Path(__file__).resolve()))
            env.pop("STEVE_BENCH_RUNNER", None)
            env["OPENAI_BASE_URL"]=f"http://127.0.0.1:{services[2].server_port}/v1"
            out = root/"desktop"
            project = Path(__file__).parent/"desktop"/"DesktopCheck.csproj"
            subprocess.run(["dotnet","build",str(project),"-c","Release","-o",str(out),f"-p:BaseIntermediateOutputPath={root/'obj'}/",
                            r"-p:RestoreSources=C:\Program Files\dotnet\packs","-p:NuGetAudit=false","--nologo"],env=env,check=True)
            standin=out/"llama-server.exe"
            shutil.copy2(out/"DesktopCheck.exe",standin)
            env["LLAMA_SERVER_PATH"]=str(standin)
            services[0].ranges=[]
            subprocess.run([str(out/"DesktopCheck.exe"),"--verify-transfer",endpoint.removesuffix("/v1")+"/weights",str(root/"range.bin")],
                           env=env,check=True,timeout=20)
            assert services[0].ranges == [101]
            inventory = json.loads(subprocess.check_output(["dotnet",str(APP),"--discover"],env=env,timeout=30))
            found = inventory["Models"]
            seen=[r["Target"]["Endpoint"] for r in found if r["Target"]["Id"]=="fixture-sunrise"]
            assert len(seen)==2, (seen, [s.server_port for s in services])
            assert services[2].catalog_reads > 0
            assert not any(r["Target"]["Id"] in ("mmproj-ignore","text-embedding-test","remote-only:cloud","unrelated-local-service") for r in found)
            assert next(r for r in found if r["Target"]["Id"]=="local-ple-fixture")["Requirement"]=="Waiting for n-gram table"
            assert next(r for r in found if r["Target"]["Id"].startswith("split-fixture"))["Requirement"]=="Missing model shard"
            cmd = [str(out/"DesktopCheck.exe"), endpoint]
            if args.preview:
                cmd.append(str(args.preview))
            subprocess.run(cmd,env=env,check=True,timeout=150)
            if args.portable:
                subprocess.run([str(out/"DesktopCheck.exe"),"--verify-exe",str(args.portable.resolve()),str(root/"portable-home")],
                               env=env,check=True,timeout=45)
            assert not any(s.leak for s in services)
            run=root/"managed";config=root/"managed.json"
            config.write_text(json.dumps({"Endpoint":endpoint,"Models":["local-fixture"],"Network":"offline","TimeoutSeconds":25,
                                         "Targets":[{"Id":"local-fixture","Provider":"GGUF","File":str(cache/"local-fixture.gguf")}]}))
            subprocess.run(["dotnet",str(APP),"--run",str(config),str(run)],env=env,check=True,stdout=subprocess.DEVNULL,timeout=50)
            assert json.loads((run/"comparison.json").read_text())[0]["CorePercent"]==100
            lease=json.loads((run/"model-01-warmup.json").read_text())
            import socket
            from urllib.parse import urlsplit
            with socket.socket() as sock:
                assert sock.connect_ex(("127.0.0.1",urlsplit(lease["endpoint"]).port)) != 0
            print("Passed disk inventory, missing components, custom ports, credential scoping and managed child cleanup.")
        finally:
            for server in services:
                server.shutdown();server.server_close()


if __name__=="__main__":
    if "--fixture-child" in sys.argv:
        def value(flag):
            return sys.argv[sys.argv.index(flag)+1]
        make_server(int(value("--port")), value("--api-key"), value("--alias"), .01).serve_forever()
    else:
        main()
