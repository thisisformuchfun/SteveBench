# Run SteveBench on Windows

Download the [0.6.0 Windows x64 workbench](https://github.com/thisisformuchfun/SteveBench/releases/download/v0.6.0/SteveBench-0.6.0-win-x64.zip), extract the whole ZIP and open **Open SteveBench.cmd**.

1. Install Windows Python 3.11 or newer and either [Pi](https://docs.pi.dev/latest/cli) or [OpenCode](https://opencode.ai/). For the npm version of Pi, put Node on PATH.
2. The offline workspace uses WSL with a distribution named `Ubuntu`. Install Python 3, Git, GCC, libc development headers and util-linux in Ubuntu. The workspace requires unprivileged user namespaces.
3. Start a tool-capable, OpenAI-compatible model on loopback with a 131,072-token context and a 1,536-token thinking limit. Select **Use an existing local endpoint**, enter the URL and the model ID from `/v1/models`, choose the harness and press **Run all six designs**. The packaged runner can also load a pinned local Unsloth profile. Model weights are a separate download.
4. Open the run folder to inspect `receipt.json`, the saved designs and per-case logs. The [protocol](../benchmark/README.md) explains how to reproduce or verify a score.

For managed loading, point `STEVEBENCH_MODEL_HOME` at a library containing `runtime/unsloth-b12776/llama-server.exe` and its CUDA dependencies. The `--weights` option accepts a GGUF anywhere on disk. The pinned Flash Next profile additionally expects its recovery adapter and lookup table in `models/qfn-24gb/`. [Flash Next checksums](../examples/career-finetunes/qfn.sha256)

## Build from source

From the checkout with the .NET 9 SDK:

```powershell
.\tools\build-release.ps1
.\share\SteveBenchmark.exe --agent-run --help
python -B tests/check_rd.py -v
python -B tools/render_site.py
```

The static site lives in `docs/`. Preview it with `python -m http.server 8000 --directory docs`. The [0.5.1 archive](https://github.com/thisisformuchfun/SteveBench/releases/tag/v0.5.1) preserves the earlier work-order pilots and their original documentation.
