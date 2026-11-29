# Run SteveBench

Download the [Windows x64 workbench](https://github.com/thisisformuchfun/SteveBench/releases/download/v0.5.1/SteveBench-0.5.1-win-x64.zip), extract the whole ZIP, and double-click **Open SteveBench.cmd**. Keep the folders together. The Windows desktop runtime is bundled.

## Try your own model

The agent workbench uses Windows Python 3.11+, an installed Pi or OpenCode CLI, and WSL with a distribution named `Ubuntu`. Ubuntu needs Bash, Git, Python 3 and util-linux with unprivileged user namespaces enabled. For a Node-based Pi install, Node must be on PATH. [Pi](https://docs.pi.dev/latest/cli) · [OpenCode](https://opencode.ai/)

1. Start your local model with tools enabled. In the workbench, select **Use an already running local server**. Enter its OpenAI-compatible loopback URL and the exact model ID returned by `/v1/models`. The workbench uses a password-free local endpoint.
2. Choose **Pi** or **OpenCode** and press **Run with tools**. Each job keeps its files and session through its revisions. **Run folder** opens the submitted files, tool log and grades.
3. Choose **Career Studio** for all six career jobs. The default kit job gives the agent a Git checkout, public Python tests and four release decisions.

The local server sets the memory allocation and model context. The workbench's 128K setting tells the client how much context it can use. Read the measured peak input in the result.

For the pinned Unsloth setup, point `STEVEBENCH_MODEL_HOME` at your model library. It contains `runtime/unsloth-b12776/llama-server.exe`, `models/qfn-24gb/` for [Flash Next, its recovery adapter and lookup table](https://huggingface.co/anik-jha/Qwen3.8-Flash-Next-24GB-GGUF), and `models/overnight/` for the other profiles. File names, sizes and digests are in [the roster](../examples/career-finetunes/profiles.json) and [Flash Next checksums](../examples/career-finetunes/qfn.sha256). Weights are a separate download. [Agent runner guide](../examples/career-finetunes/agent/README.md)

## Build on Windows

Install the .NET 9 SDK, then run these from the checkout in PowerShell.

```powershell
.\tools\build-release.ps1
.\share\SteveBenchmark.exe --agent-run --help
python -B tests\check_agents.py -v
```

The build writes the executable to `share\`. The agent integration tests use the installed clients and a scripted local provider. `tests/check_pilot.py` and `tests/check_studio.py` exercise the direct benchmark and the Studio grader. Run those two suites one at a time.

The [test site](https://thisisformuchfun.github.io/SteveBench/) is plain HTML, CSS and JavaScript in `docs/`. Edit `site/index.template.html` for the page and `tools/render_site.py` for the run log. Run `python tools/render_site.py` to rebuild it from the saved results. Preview it with `python -m http.server 8000 --directory docs` at `http://localhost:8000`.
