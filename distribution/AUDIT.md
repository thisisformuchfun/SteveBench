# SteveBench audit brief

Can someone trust a model to price a real job, revise a shippable kit, or decide when to stop an experiment after the facts change? SteveBench 0.5.0 adds a versioned Studio work-order format, `studio/1`, alongside core pack 0.2.0. The source and fixtures can be reviewed on any platform. Executable checks use Windows x64. [Studio tasks, scoring and renewal](STUDIO.md)

## Reproduce the checks

1. Compare the ZIP's SHA-256 with the separately supplied checksum. After extraction, verify the payload before building. These commands run from the extracted directory.

   ```powershell
   Get-FileHash -Algorithm SHA256 ..\SteveBench-0.5.0-win-x64-audit.zip
   python -B .\tools\audit_bundle.py verify
   .\SteveBenchmark.exe --catalog --offline | Out-Host
   ```

2. Build the source. The release toolchain was the Windows .NET SDK 9.0.321 with Microsoft runtime packs 9.0.23. Building the portable EXE may require a first NuGet restore. The application itself needs neither the SDK nor Python. To run the fixture checks, use Python 3.10 or later.

   ```powershell
   .\tools\build-release.ps1
   Get-FileHash -Algorithm SHA256 .\SteveBenchmark.exe, .\build\portable\SteveBenchmark.exe
   ```

3. Run the checks one at a time. The Studio and core tests use a scripted local inference API. The desktop test operates the dashboard and measures the standalone EXE's Windows audio output when a render endpoint is available. It uses temporary model files and a simulated child runner. Close any active benchmark first because SteveBench reserves one queue per Windows session.

   ```powershell
   python -B .\tests\check_studio.py
   python -B .\tests\check_pilot.py
   python -B .\tests\check_desktop.py --portable .\SteveBenchmark.exe
   ```

   Add `--live` to `check_pilot.py` to test the current public FreeCAD release capture. The separate real-model smoke test used a 256-token reply limit and records every check across the six core and three Studio jobs. [Smoke result](smoke-result.json)

4. To replay the published small-model settings on a machine that already has these weights and the local runner, use a new output directory. The scripted reference reads the visible materials and tests correctness. The smoke run measures what the named chat model actually returned.

   ```powershell
   .\SteveBenchmark.exe --grab-and-run bartowski/SmolLM2-135M-Instruct-GGUF --preset smooth --studio-orders 1 --seed 17 --vram 0.25 --context 4096 --bits 4 --batch 64 --output-tokens 256 --timeout 120 --offline --out .\smoke-replay | Out-Host
   ```

## Code and evidence to inspect

| Review area | Entry points | Questions to resolve |
| --- | --- | --- |
| Future work and holdouts | `src/StudioOrders.cs`, `src/StudioPack.cs`, `src/StudioScores.cs`, `tests/studio_reference.py`, `tests/check_studio.py` | Can the model infer the right commercial, physical and evidence decisions from the public packet? Confirm revised prices, stale signatures, duplicate receipts, coherent ties, fail-then-retest cases, partial queues, reopened DXFs, unseen families and prompt isolation. |
| Sharing private evaluations | `tools/studio_results.py` | Verify that the scorecard counts valid JSON, empty replies, truncations and interruptions by family. Check which model and family labels you intend to share. |
| Task difficulty and graders | `src/Cases.cs`, `src/WorkOrders.cs`, `src/ProjectHistory.cs`, `tests/desktop/GraderAudit.cs` | Do independent correct solutions pass? Can a wrong physical fit, unit conversion, routing or state transition earn full credit? Which tasks distinguish capable models across unseen orders? |
| Comparison validity | `src/QueueRunner.cs`, `src/Protocol.cs`, `tests/check_pilot.py` | Check identical prompts, seeds, frozen evidence, answer limits, per-case flags, model identity and recovery of interrupted queues. Trace a timeout, malformed reply and output-limit stop into the comparison table. |
| Model acquisition | `src/ModelHub.cs`, `src/RunnerSetup.cs`, `src/HubCommands.cs` | Inspect revision pins, complete shards, supported architectures, transfers, SHA-256 checking and cancellation. Confirm an offline run uses only its installed dependencies. |
| Hardware fit and local runtime | `src/ModelFit.cs`, `src/ModelInventory.cs`, `src/ModelLease.cs` | Compare estimated memory with measured loading at multiple context lengths. Check CPU fallback, partial GPU loading, process cleanup and handling of pre-existing inference servers. |
| Desktop and data handling | `src/Dashboard.xaml`, `src/Dashboard.xaml.cs`, `src/Dashboard.Hub.cs`, `src/ConsoleMedia.cs`, `tests/check_desktop.py` | Follow a new install, an offline relaunch, a protected local endpoint, muted startup and a multi-model queue. Identify destinations and data fields used during discovery, download and scoring. |

Six core jobs cover a CNC fixture, LED routing, firmware recovery, a product revision, astronomy triage and a purchasing decision. An all-checks pass with zero flags counts as solved. The percentage gives each core job equal weight once all six have grades. Connection or identity failures leave an incomplete core percentage blank. Optional project history and research have their own scores.

Two core jobs vary with the seed. Four are repeatable controls. The reference fixture includes an old answer sheet, a prompt-driven reference and a deliberately incorrect logger. Expected solved counts for those responders on the current pack are four, six and five respectively. The mutation check exercises 168 single-transition changes to the logger. Repetition across seeds supplies new evidence only for jobs whose inputs actually changed.

The model submits structured data to a fixed host grader. The host controls paths and evidence retrieval. The published source contains the test logic and the fixtures contain solutions. Keep genuinely held-out evaluation material outside a distributed pack. Assess differences between models using paired, previously unseen orders and equal inference budgets. Real hardware fitness and long-term market demand need separate observations. [SWE-bench Verified human screening](https://openai.com/index/introducing-swe-bench-verified/) · [EvalPlus evaluation methodology](https://arxiv.org/abs/2305.01210)

## Real-model calibration

The live paired run used the archived public pilot. It records the executable digest used at the time. The revised briefs specify the minimum viable price for an unpaid quote and require enough units of one module to cover the entire lot. The final EXE has its own live smoke record. The Studio test reopens the archived pilot and checks that the full prompt digest matches the real comparison bit for bit. [Frozen pilot pack](../examples/paired-pilot-seed17.json)

On seed 17, SmolLM2-135M Q4_K_M and Qwen3.8 Flash Next IQ4_XS each received the same three Studio jobs with an 8,192-token requested context, 256 reply tokens and 120 seconds per request. Both solved 0/3. SmolLM2 returned visible text but zero valid JSON handoffs. Qwen hit the output limit on all seven turns with empty visible answers. An earlier exploratory run at 768 reply tokens and a 90-second limit timed out on Qwen’s first ForgeQuote turn. The pilot measures usable handoffs at these budgets. Calibrating engineering ability needs room for answers, fresh held-out projects and independent human solutions. [Paired pilot record](calibration-result.json)

## Reporting a finding

Give the impact, source file and line, inputs and seed, expected behavior, observed behavior, and the check that establishes the difference. Distinguish a problem observed with the released EXE from a source-level hypothesis. For a model result, record the repository revision, quantization, context, output budget and run status. Include a minimal synthetic fixture when available. End with the checks you ran and the hardware, runtime or benchmark claims that still need independent evidence.
