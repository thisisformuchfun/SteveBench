"""Run the career work orders in SteveBench 0.5 against pinned local Unsloth models."""
import argparse
import hashlib
import json
import os
import socket
import subprocess
import sys
import tempfile
import time
from contextlib import contextmanager
from datetime import datetime
from pathlib import Path
from urllib.error import URLError
from urllib.request import ProxyHandler, Request, build_opener
from uuid import uuid4


HERE = Path(__file__).resolve().parent
PACK = HERE / "work-orders.json"
ALIASES = {
    "base": "sb-qwen38-base-q5", "pi": "sb-qwen38-pi-q5", "opencode": "sb-qwen38-opencode-q5",
    "swift": "sb-swift15-q4", "cad": "sb-industryforge-q4", "cyberv2": "sb-cyberqwen-v2-q8",
    "whittle": "sb-whittle35-q4", "mimo": "sb-mimo9-q8", "circuitv2": "sb-circuit-v2-q4",
    "arduinov2": "sb-arduino-v2-q8", "quark": "sb-quark9-q8", "qfn": "sb-flash-next-24g",
}
CONTEXT = 4096
TOKENS = 1024
SEED = 1701
TIMEOUT = 360


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def default_model_home():
    configured = os.environ.get("STEVEBENCH_MODEL_HOME")
    if configured:
        return Path(configured).expanduser()
    parent = HERE.parents[1].parent
    for candidate in (parent, parent / "qfn"):
        if (candidate / "overnight/manifest.json").is_file():
            return candidate
    return Path(os.environ.get("LOCALAPPDATA", Path.home())) / "SteveBench" / "model-home"


def profile_manifest(root):
    local = root / "overnight/manifest.json"
    return local if local.is_file() else HERE / "profiles.json"


def profiles(root):
    manifest = read_json(profile_manifest(root))
    index = {row["path"]: row for row in manifest["files"]}
    models = {m["id"]: m for m in manifest["models"]}
    ordered = {"base": {"name": "Qwen3.8 27B shared base control", "weights": models["pi"]["weights"]}, **models}
    result = {}
    for key, m in ordered.items():
        deps = {"model": m["weights"]}
        if m.get("adapter"):
            deps["lora"] = m["adapter"]
        deps.update({f"support{i}": name for i, name in enumerate(m.get("support", []))})
        inputs = {role: dict(index[name], local=str(root / "models/overnight" / name)) for role, name in deps.items()}
        result[key] = {"name": m["name"], "files": inputs}
    qdir = root / "models/qfn-24gb"
    qmanifest = qdir / "MANIFEST.sha256"
    if not qmanifest.is_file():
        qmanifest = HERE / "qfn.sha256"
    if qmanifest.exists():
        sums = {line.split(maxsplit=1)[1].strip().removeprefix("./"): line.split()[0]
                for line in qmanifest.read_text(encoding="utf-8-sig").splitlines() if line.strip()}
        qfiles = {
            "model": ("Qwen3.8-Flash-Next-24GB-REAP25-UD-IQ4_XS.gguf", 20287337760),
            "ple": ("Qwen3.8-Flash-Next-ngram-table-IQ4_NL.gguf_file", 28800138400),
            "lora": ("recovery-adapter/Qwen3.8-Flash-Next-24GB-REAP25-adapter.gguf", 1916951840),
        }
        result["qfn"] = {"name": "Installed Qwen Flash Next 24 GB control", "files": {
            role: {"path": name, "local": str(qdir / name), "sha256": sums[name], "bytes": size}
            for role, (name, size) in qfiles.items()}}
    return result


def missing(profile):
    return [f["path"] for f in profile["files"].values()
            if not Path(f["local"]).is_file() or Path(f["local"]).stat().st_size != f["bytes"]]


def verify(profiles_to_run):
    files = {f["local"]: f for p in profiles_to_run.values() for f in p["files"].values()}
    for name, f in files.items():
        print("Verifying", Path(name).name, flush=True)
        if sha(Path(name)) != f["sha256"]:
            raise ValueError(f"SHA-256 mismatch: {name}")


def presets(selected, context, thinking="off", agent_profile=False):
    lines = ["version = 1", "[*]", f"ctx-size = {context}", f"fit-ctx = {context}",
             "parallel = 1", "fit = on", "fit-target = 1536", "flash-attn = on",
             "batch-size = 256", "ubatch-size = 64", "jinja = true", "no-mmproj = true"]
    if thinking == "off":
        lines.extend(["reasoning-budget = 0", 'chat-template-kwargs = {"enable_thinking":false}'])
    elif thinking == "on":
        lines.append('chat-template-kwargs = {"enable_thinking":true}')
    for key, profile in selected.items():
        lines.extend(["", f"[{ALIASES[key]}]"])
        for role, f in profile["files"].items():
            lines.append(f"{role} = {Path(f['local']).as_posix()}")
        if key == "whittle":
            lines.extend(["override-tensor = per_layer_token_embd=CPU", "lazy-mode = off"])
        elif key == "qfn":
            wide=agent_profile and context>=65536
            lines.extend(["load-mode = mmap", "lazy-mode = on","cache-type-k = q4_0" if wide else "cache-type-k = q8_0",
                          "cache-type-v = q4_0" if wide or context > 262144 else "cache-type-v = q8_0"])
            if context > 262144:
                lines.extend(["rope-scaling = yarn", f"rope-scale = {(context+262143)//262144}", "yarn-orig-ctx = 262144"])
    return "\n".join(lines) + "\n"


@contextmanager
def router(args, selected, temp):
    binary = args.qfn / "runtime/unsloth-b12776/llama-server.exe"
    env = os.environ.copy()
    for key in ("LLAMA_API_KEY", "LLAMA_ARG_API_KEY", "LLAMA_ARG_API_KEY_FILE", "STEVE_BENCH_API_KEY"):
        env.pop(key, None)
    torch_lib = Path.home() / ".unsloth/studio/unsloth_studio/Lib/site-packages/torch/lib"
    env["PATH"] = str(torch_lib) + os.pathsep + env.get("PATH", "")
    with socket.socket() as guard:
        guard.bind(("127.0.0.1", args.port))
    ini = temp / "models.ini"
    ini.write_text(presets(selected,args.context,getattr(args,"thinking","off"),getattr(args,"agent_profile",False)),encoding="utf-8")
    library = temp / "empty-library"
    library.mkdir()
    url = f"http://127.0.0.1:{args.port}/v1"
    flags = ["--models-dir", str(library), "--models-preset", str(ini), "--models-max", "1",
             "--host", "127.0.0.1", "--port", str(args.port), "--offline", "--no-agent", "--no-ui"]
    opener = build_opener(ProxyHandler({}))
    log = temp / "router.log"
    with log.open("w", encoding="utf-8") as output:
        child = subprocess.Popen([str(binary), *flags], stdout=output, stderr=subprocess.STDOUT,
                                 env=env, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            expected = {ALIASES[key] for key in selected}
            deadline = time.monotonic() + 30
            while time.monotonic() < deadline and child.poll() is None:
                try:
                    with opener.open(url + "/models", timeout=1) as response:
                        ids = {d["id"] for d in json.load(response)["data"]}
                    if expected == ids:
                        break
                    raise RuntimeError(f"Unexpected Unsloth catalog: {sorted(ids)}")
                except (URLError, TimeoutError):
                    time.sleep(0.2)
            else:
                raise RuntimeError("Unsloth router did not become ready.\n" + log.read_text(errors="replace")[-3500:])
            print(f"Unsloth at {url} with {len(expected)} model profile(s).", flush=True)
            yield url, env, ini
        finally:
            if child.poll() is None:
                workers_released = False
                try:
                    with opener.open(url + "/models", timeout=2) as response:
                        remaining = [row["id"] for row in json.load(response)["data"]
                                     if row.get("status", {}).get("value") in {"loaded", "loading", "sleeping"}]
                    for model in remaining:
                        request = Request(url.removesuffix("/v1") + "/models/unload",
                                          data=json.dumps({"model": model}).encode(),
                                          headers={"Content-Type": "application/json"})
                        with opener.open(request, timeout=15) as response:
                            response.read()
                    with opener.open(url + "/models", timeout=3) as response:
                        workers_released = all(row.get("status", {}).get("value") == "unloaded"
                                               for row in json.load(response)["data"])
                except (OSError, ValueError):
                    pass
                if not workers_released and child.poll() is None:
                    try:
                        subprocess.run(["taskkill.exe", "/PID", str(child.pid), "/T", "/F"], timeout=8,
                                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
                    except (OSError, subprocess.TimeoutExpired):
                        pass
                if child.poll() is None:
                    child.terminate()
                child.wait(timeout=20)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["status", "serve", "run", "desktop"])
    parser.add_argument("models", nargs="*", help="Short names from status, in comparison order")
    parser.add_argument("--qfn", type=Path, default=default_model_home())
    parser.add_argument("--steve", type=Path, default=HERE.parents[1])
    parser.add_argument("--port", type=int, default=8899)
    parser.add_argument("--context", type=int, choices=[4096, 8192, 16384, 32768, 65536, 131072, 262144],
                        default=CONTEXT, help="Requested context per slot, recorded in the native run receipt")
    parser.add_argument("--history", type=int, choices=[0, 96, 384, 1536], default=0,
                        help="Add the native project-history job with this many tickets")
    parser.add_argument("--out", type=Path, help="New native run directory (run only)")
    args = parser.parse_args()
    if not 1 <= args.port <= 65535 or (args.out and args.command != "run"):
        parser.error("Choose a valid port and use --out only with run.")
    args.qfn = args.qfn.resolve()
    roster = profiles(args.qfn)
    if args.command == "status":
        for key, profile in roster.items():
            needed = missing(profile)
            print(f"{key:10} {profile['name']}: " + ("awaiting " + ", ".join(needed) if needed else "present"))
        return 0
    keys = args.models or [key for key, p in roster.items() if key != "laya" and not missing(p)]
    if not keys or len(keys) != len(set(keys)):
        parser.error("Choose distinct, locally available profiles.")
    for key in keys:
        if key == "laya":
            parser.error("Laya uses laya_triage.py for its fixed-choice outputs.")
        if key not in roster or key not in ALIASES:
            parser.error(f"Unknown profile: {key}")
        if needed := missing(roster[key]):
            parser.error(f"{key} awaits {', '.join(needed)}")
    selected = {key: roster[key] for key in keys}
    aliases = [ALIASES[key] for key in keys]
    exe = args.steve.resolve() / "share/SteveBenchmark.exe"
    state = Path(os.environ["LOCALAPPDATA"]) / "SteveBench/career-pilot"
    if not exe.is_file():
        parser.error(f"SteveBench desktop executable missing: {exe}")
    run_dir = (args.out or state / "state/runs" / (datetime.now().strftime("%Y%m%d-%H%M%S-") + uuid4().hex[:8])).resolve()
    if args.command == "run" and run_dir.exists():
        parser.error(f"New run folder already exists: {run_dir}")
    verify(selected)
    with tempfile.TemporaryDirectory(prefix="stevebench-career-", ignore_cleanup_errors=True) as folder:
        temp = Path(folder)
        with router(args, selected, temp) as (url, env, ini):
            if args.command == "serve":
                print("Leave this window open while benchmarking. Press Ctrl+C to stop.", flush=True)
                while True:
                    time.sleep(1)
            config = {"Endpoint": url, "Models": aliases, "Network": "offline", "MaxTokens": TOKENS,
                      "TimeoutSeconds": TIMEOUT, "HistoryTickets": args.history, "VariantSeed": SEED, "StudioFile": str(PACK)}
            if args.command == "desktop":
                env.update(STEVE_BENCH_HOME=str(state), STEVE_BENCH_ENDPOINT=url)
                prefs = state / "state/preferences.json"
                prefs.parent.mkdir(parents=True, exist_ok=True)
                settings = read_json(prefs) if prefs.exists() else {}
                settings.update(Endpoint=url, Network="offline", StudioFile=str(PACK), StudioOrders=2, Picker="auto",
                                ManualIds="\n".join(aliases), WorkOrderSeed=SEED, Tokens=TOKENS, Timeout=TIMEOUT, History=args.history)
                write_json(prefs, settings)
                return subprocess.run([str(exe), "--direct-bench"], env=env).returncode
            config_path = temp / "queue-config.json"
            write_json(config_path, config)
            print(f"SteveBench run: {run_dir}", flush=True)
            try:
                return subprocess.run([str(exe), "--run", str(config_path), str(run_dir)], env=env).returncode
            finally:
                if (run_dir / "queue.json").is_file():
                    build = args.qfn / "runtime/unsloth-b12776/BUILD_INFO.txt"
                    write_json(run_dir / "local-models.json",
                               {"models": selected, "aliases": {k: ALIASES[k] for k in keys}, "settings": config,
                                "native_exe_sha256": sha(exe), "pack_sha256": sha(run_dir / "studio-pack.json"),
                                "unsloth_build": build.read_text(), "preset": ini.read_text()})
                    (run_dir / "unsloth.log").write_bytes((temp / "router.log").read_bytes())


if __name__ == "__main__":
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        sys.exit(130)
    except (OSError, RuntimeError, ValueError) as exc:
        sys.exit(str(exc))
