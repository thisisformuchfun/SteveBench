# SteveBench 0.5.0

Open **SteveBenchmark.exe** on Windows x64. The sunrise soundtrack starts on the home screen. Leave **Auto** and **Balanced Brain** selected and press the main button. SteveBench can use an existing local model or show the size of a suitable Hugging Face download before you start. The EXE includes its desktop runtime.

**Reviewing the benchmark?** Start with the reviewer brief. It maps the graders to their source, gives the commands for testing the shipped binary and explains how to report a finding. [Audit brief](AUDIT.md)

The main button now opens three Studio jobs alongside the six core jobs. Price a ForgeQuote order after the bid changes, revise a Meatbag Labs kit after a part substitution, and decide what evidence would justify funding an Opportunity Atlas idea. You can add a new family with a local JSON pack. The bundled six-stage commissioning pilot joins customer pricing, sourcing and line acceptance into one job. [Studio guide](STUDIO.md)

| Home preset | Preference |
| --- | --- |
| Smoothbrain | Smaller models, a 4K context target and 1,024 reply tokens |
| Balanced Brain | An 8K context target and 2,048 reply tokens |
| Big Brain | Larger models, higher weight precision, a 16K context target and 4,096 reply tokens |
| Context Goblin | The longest context that fits, up to 262,144 tokens, with 2,048 reply tokens |

## Run a comparison

The model box lists discovered local models, compatible public GGUF chat models ranked by Hugging Face, and three starter choices in the shipped snapshot. Connected mode refreshes an aging catalog after 12 hours. **Download & benchmark** installs a local runner as needed, verifies the model weights and starts the jobs. Advanced controls has sliders for VRAM or RAM, context, precision, prompt batch, reply limit, timeout and project history. Its fit estimate uses weight sizes and an estimate for the context cache and working buffers. An existing external inference server manages its own memory settings. [Hugging Face hardware panel](https://huggingface.co/docs/hub/hardware)

For an overnight comparison, choose **Auto** and check the installed models you want under **Advanced controls**. For several new Hub models, fetch each one first. The desktop can then run them as a single queue with the same tasks and seed. A single named Hub selection downloads and runs that model. Use **Offline** for local cases or **Replay** for the bundled research packet. Connected research captures a shared packet once per queue.

```powershell
.\SteveBenchmark.exe --catalog --offline | Out-Host
.\SteveBenchmark.exe --fit bartowski/SmolLM2-135M-Instruct-GGUF --preset smooth | Out-Host
.\SteveBenchmark.exe --grab-and-run bartowski/SmolLM2-135M-Instruct-GGUF --preset smooth --local-cases | Out-Host
```

Use `--fetch OWNER/REPO` to stage a model and `--install-runtime` to stage the engine. Use `--offline` to require cached files. The local library and new run history live under `%LOCALAPPDATA%\SteveBench`. Existing installations with data beside the EXE keep using that location. The music switch under Advanced controls remembers mute.

## Contents

| Path | What you’ll find |
| --- | --- |
| `SteveBenchmark.exe` | Self-contained Windows x64 desktop and CLI |
| `src/` | C# source, WPF interface, model catalog, fonts, portrait artwork and soundtrack |
| `tests/` | Loopback model fixtures, reference solutions, grader and desktop checks |
| `examples/` | A six-stage public commissioning pack for the Studio picker |
| `evidence/` | Frozen FreeCAD research packet, offline model smoke test and paired calibration results |
| `tools/` | Source build, package verification and the original soundtrack score |
| `notices/` | Upstream runtime and architecture-list notices. Font licenses are in `src/Assets/` |
| `SHA256SUMS.txt` | SHA-256 digest of each payload file |
