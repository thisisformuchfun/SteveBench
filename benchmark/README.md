# One-shot R&D, version 1

I want to find out how far a local model can take a first prototype. Each entry runs all six briefs in the order below. Every design starts with one user message, the same brief on disk, an empty project apart from that brief, and a fresh agent session. The model can read, write, edit and use Bash until it submits. It gets no follow-up from me. Every model receives the dimensions, signal definitions and interfaces as text. Vision-capable models run in text mode on this set.

| Design brief | What the grader does |
| --- | --- |
| [Optical deck](cases/deck/README.md) | Checks three real-valued geometry relationships, package clearances, cable lengths and loaded center of mass on a 96 × 60 mm plate. Any valid placement passes. |
| [Optical receiver](cases/frontend/README.md) | Sweeps component tolerance extremes against gain, clipping, ADC sensitivity, rise time and 1% settling in both ranges. |
| [Burst capture](cases/capture/README.md) | Compiles submitted C99 and replays sampled comparator crossings, including rejected edges and an 80,000-sample run spanning more than 2³² elapsed ticks. |
| [Software lock-in](cases/lockin/README.md) | Compares quadrature estimates with an exact-rational least-squares oracle under drift, noise, missing phases and loss of identifiability. |
| [Telemetry codec](cases/telemetry/README.md) | Tests the actual wire bytes, signed delta boundaries, decoding, CRC failures and malformed or noncanonical frames. |
| [Camera recorder](cases/recorder/README.md) | Simulates exposures, RAM occupancy before each drain and final storage flush. An independent exhaustive search decides when no plan exists. |

## Scoring

**% resolved = 100 × designs passing all five checks ÷ 6.** Programs run in a separate, offline Ubuntu workspace. The grader copies only the named artifact into that workspace. It calculates expectations outside the submitted program. An empty artifact scores a failed design. A model that uses up its time or request allowance is graded on the files it has saved. An infrastructure failure leaves the run incomplete. Only completed six-design runs enter the leaderboard.

Pi is the published comparison harness. OpenCode can run the identical suite and its results carry its own harness label. The model, quantization, harness version, run date, context, weight digest and executable check results travel with every published run. The layer count comes from the inference engine. Windows can back GPU allocations with system RAM, so the run page also gives the dedicated GPU allocation at load when available. I ran these models one at a time on my in-use desktop. Other desktop workloads share the GPU during the eight-minute clock. One design moves the headline score by 16.7 percentage points.

I borrowed the percentage-resolved format from SWE-bench. Here one instance is a complete prototype brief. [SWE-bench leaderboard](https://www.swebench.com/)

| Shared setting | Value |
| --- | --- |
| Context window | 131,072 tokens |
| Maximum output per model request | 4,096 tokens |
| Maximum thinking within each response | 1,536 tokens on the pinned runtime, leaving room for a tool call or saved design |
| Request budget | 12 per design |
| Wall time | 480 seconds per design |
| Temperature | 0 |
| Inference engine | Unsloth llama.cpp b12776, one slot, CUDA flash attention, Q8_0 key and value caches |
| Tools | Workspace read, write, edit and offline Bash |

The 131,072-token window is the available capacity. Each run page shows how much input actually reached the model and how often the clock ran out. When the single-slot engine log accounts for every request in order, I use its prompt sizes and last observed token counts. The generated total is a lower bound because the clock can stop a stream between samples. Otherwise the page uses the largest input reported by completed API responses. Decode speed is the median of the engine's last cumulative tokens/sec sample per request with at least 64 generated tokens. Flash Next loads its recovery adapter and PLE table with the quantized weights. All three hashes are in its receipt.

During setup, MiMo used the full 4,096-token response for thinking on two briefs and produced no artifact. I fixed the same 1,536-token thinking cap for all models before the scored runs. The board uses the first complete run for each listed model and harness under this protocol.

The [manifest](suite.json), exact brief text and [grader](judge.py) have a joint SHA-256 fingerprint in every receipt. The runner, harness adapter and sandbox scripts also have individual digests. The [reference designs](reference/) exercise all 30 checks. Reference files and grading code stay outside the agent's project. The suite is public, so models may encounter the material before evaluation.

## Reproduce a run

Use the [Windows setup](../distribution/RUNNING.md). For an installed GGUF, the runner starts the local Unsloth engine and records its settings:

```powershell
python -B benchmark/run.py --weights C:/models/model.gguf --server-model my-model --harness pi --model-home C:/models/library --out run-01
```

For a running local endpoint, configure the same context and reasoning limits on the server, then supply its model ID:

```powershell
python -B benchmark/run.py --endpoint http://127.0.0.1:8080/v1 --server-model my-model --harness opencode --out run-02
```

Read `receipt.json` and each design's `submission/` folder. Reproduce the reference grades with `python -B tests/check_rd.py -v`. To register a measured 4090 result, add its exact model identity and weights to [the roster](models.json), then run `python -B tools/rd_results.py RUN_FOLDER MODEL_ID` and `python -B tools/render_site.py`. The exporter independently reruns the submissions and checks the suite, model, device, case order, checks and file digests.

To inspect one design from a completed run, use `python -B benchmark/replay.py CASE SUBMISSION_FOLDER`. For example, `python -B benchmark/replay.py capture benchmark/reference/capture` compiles the reference firmware and prints each of the five check results.
