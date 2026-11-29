"""Meter a single harness against one loopback model while passing streaming tool calls through."""
import http.client
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import threading
import time
from urllib.parse import urlsplit


def local_address(endpoint):
    parsed = urlsplit(endpoint)
    if (parsed.scheme != "http" or parsed.hostname not in ("localhost", "127.0.0.1", "::1")
            or parsed.username is not None or parsed.password is not None or parsed.query or parsed.fragment):
        raise ValueError("Choose a loopback HTTP endpoint such as http://127.0.0.1:8898/v1")
    return parsed.hostname, parsed.port or 80, parsed.path.rstrip("/") or "/v1"


def check_served_model(endpoint, model):
    host, port, path = local_address(endpoint)
    conn = http.client.HTTPConnection(host, port, timeout=12)
    try:
        conn.request("GET", path + "/models")
        response = conn.getresponse()
        raw = response.read(2_000_001)
        if response.status != 200 or len(raw) > 2_000_000:
            raise ValueError(f"Local model catalog returned HTTP {response.status} or exceeded its size limit")
        rows = json.loads(raw).get("data", [])
        if not any(isinstance(row, dict) and row.get("id") == model for row in rows):
            raise ValueError(f"The local endpoint does not advertise the requested model ID: {model}")
    finally:
        conn.close()


class Inference:
    def __init__(self, endpoint, model, output_limit, steps, timeout=1200):
        self.host, self.port, self.path = local_address(endpoint)
        self.model, self.output_limit, self.steps = model, output_limit, steps
        self.timeout=timeout
        self.lock = threading.Lock()
        self.records = []
        self.stage = 0
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.server.meter = self
        self.url = f"http://127.0.0.1:{self.server.server_port}/v1"

    def __enter__(self):
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        return self

    def __exit__(self, *_):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join()

    def snapshot(self, stage):
        with self.lock:
            return [r.copy() for r in self.records if r["stage"] == stage]


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def json_response(self, status, result):
        raw = json.dumps(result).encode()
        self.send_response(status)
        self.send_header("Content-Type","application/json")
        self.send_header("Content-Length",str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def do_GET(self):
        if self.path.rstrip("/") != "/v1/models":
            return self.json_response(404, {"error":"Unknown route"})
        self.json_response(200, {"object":"list","data":[{"object":"model","id":self.server.meter.model,"owned_by":"local"}]})

    def do_POST(self):
        meter = self.server.meter
        if self.path.rstrip("/") != "/v1/chat/completions":
            return self.json_response(404, {"error":"Only chat completions are available"})
        size = int(self.headers.get("Content-Length", 0))
        if not 0 < size <= 16 * 1024 * 1024:
            return self.json_response(400, {"error":"Invalid request size"})
        data = json.loads(self.rfile.read(size))
        if data.get("model") != meter.model:
            return self.json_response(400, {"error":"Unexpected model identity"})
        tools = [t.get("function",{}).get("name","") for t in data.get("tools",[])]
        if any(t not in {"work_read","work_write","work_edit","work_bash"} for t in tools):
            return self.json_response(400, {"error":f"Unexpected tools in measured session: {tools}"})
        cap = min(data.pop("max_completion_tokens", None) or data.get("max_tokens") or meter.output_limit, meter.output_limit)
        data.update(max_tokens=cap, temperature=0)
        streaming = bool(data.get("stream"))
        if streaming:
            data["stream_options"] = {"include_usage":True}
        record = dict(stage=meter.stage, tools=tools, max_output=cap, messages=len(data.get("messages",[])),
                      input_tokens=None, output_tokens=None, returned_model=None, finish=None, error=None,
                      offered_tool_call=False, seconds=None)
        with meter.lock:
            if sum(r["stage"] == meter.stage for r in meter.records) >= meter.steps:
                return self.json_response(400, {"error":{"message":"SteveBench per-update request budget reached","type":"budget"}})
            meter.records.append(record)
        upstream = http.client.HTTPConnection(meter.host, meter.port, timeout=meter.timeout)
        started, headers_sent = time.monotonic(), False

        def observe(chunk):
            if chunk.get("model"):
                record["returned_model"] = chunk["model"]
            usage = chunk.get("usage") or {}
            if usage.get("prompt_tokens") is not None:
                record["input_tokens"], record["output_tokens"] = usage["prompt_tokens"], usage.get("completion_tokens")
            for choice in chunk.get("choices", []):
                record["finish"] = choice.get("finish_reason") or record["finish"]
                msg = choice.get("delta") or choice.get("message") or {}
                if msg.get("tool_calls"):
                    record["offered_tool_call"] = True

        try:
            upstream.request("POST", meter.path + "/chat/completions", json.dumps(data).encode(), {"Content-Type":"application/json"})
            response = upstream.getresponse()
            self.send_response(response.status)
            self.send_header("Content-Type", response.getheader("Content-Type","application/json"))
            self.send_header("Connection","close")
            self.end_headers()
            headers_sent = True
            if response.status != 200 or not streaming:
                raw = response.read()
                if response.status == 200:
                    observe(json.loads(raw))
                else:
                    record["error"] = f"Upstream HTTP {response.status}: {raw[:500].decode(errors='replace')}"
                self.wfile.write(raw)
            else:
                for line in response:
                    if line.startswith(b"data:"):
                        payload = line[5:].strip()
                        if payload and payload != b"[DONE]":
                            observe(json.loads(payload))
                    self.wfile.write(line)
                    self.wfile.flush()
        except (OSError, ValueError, http.client.HTTPException) as exc:
            record["error"] = str(exc)
            if not headers_sent:
                self.json_response(502, {"error":{"message":str(exc)}})
        finally:
            upstream.close()
            record["seconds"] = round(time.monotonic()-started, 3)
            self.close_connection = True
