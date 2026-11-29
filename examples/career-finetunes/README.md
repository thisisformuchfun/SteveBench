# Career pilot for SteveBench 0.5

Archived pilot. The current [R&D suite and scoring protocol](../../benchmark/README.md) uses six one-shot prototypes.

Use this pack to decide which local model you would trust to review a pilot kit, its quote and its release evidence. The desktop app grades six jobs across 19 handoffs. One job follows a firmware build through six revisions, including a hardware substitution, a superseded image and an unsigned passing test.

Double-click **Open Career Pilot.cmd**. In the agent workbench choose **Career Studio · six jobs and 19 handoffs**, select a ready model and press **Run with tools**. OpenCode and Pi each get a fresh workspace per job and keep their session and saved artifacts through its revisions. The default context is 131,072 tokens. Select the kit release to exercise code changes, Bash and executable acceptance tests on a 1,536-ticket project. The workbench starts the local Unsloth router and checks the selected weight hashes. [Agent workbench guide](agent/README.md)

The [first local scorecard](results/RESULTS.md) used the direct-chat runner for Flash Next and the typed classification runner for Laya. It records which work orders Flash Next solved and where it made an unsupported commitment.

For the tool-enabled workflow, open the [Flash Next and Pi firmware run](results/qfn-cpu-pi-logger/RESULTS.md), the [8B firmware run in both clients](results/qwen3vl8b-cpu-agent-logger/RESULTS.md), or the [Flash Next file-search attempt on the shared 4090](results/qfn-agents-files-128k/RESULTS.md). The [archive sizes measured with the Flash Next tokenizer](results/qfn-agents-128k/archive-token-counts.json) give the project text length before each harness adds its own instructions.

## What each job measures

| Work product | What earns a pass |
| --- | --- |
| Buyer quote | Buy whole packs, preserve the requested margin, and renegotiate a paid order when the supplier raises its price. |
| CAD fixture plate | Compute the material between hole edges in micrometers. Refuse a cut when an inspector signed the wrong revision. |
| Board and firmware traveler | Match board, image, I²C pins, signature and lot size through six handoffs. Withhold shipment when an older passing report becomes stale. |
| Embedded logger code review | Choose a C predicate that survives counter wrap, identify the exact regression vectors due, and preserve sampling phase on a 16-bit replacement timer. |
| Civilian environmental instrumentation | Recompute background counts per **live** minute, propagate the supplied instrument allowance, and withdraw an acceptance after a timing correction. This is instrument QA, with no claim about reactor engineering or physical qualification. |
| Defensive support desk | Partition two batches of six synthetic tickets. Recognize unverified disclosures, signing failures and obsolete access. Clear corrected incidents and routine support requests. |

SteveBench grades each public revision and requires every check to pass for a solved job. It flags premature releases. Code review uses regression vectors. The CAD job grades drawing decisions. In the direct dashboard, the six built-in core jobs also run and are reported separately. Laya receives one support ticket and the same routing policy per decision. Its companion scores accuracy, missed reviews, false escalations and binary Brier score.

## Published benchmarks for the selected weights

Dates refer to the fine-tune weight commit in Pacific time in 2026. An arrow reads from the publisher's named baseline to the fine-tune. The last column gives a relevant work sample. The overnight manifest links each dated release to its original commit.

| Fine-tune | Release | Publisher result and conditions | SteveBench use |
| --- | --- | --- | --- |
| Qwen3.8-27B Pi | Nov 15 | Thinking off in Pi, SWE-bench Pro hard subset 40.0% → 64.0%, Terminal-Bench 2.1 40.0% → 56.5%. One attempt per mutually graded task in the authors' summary table. [Harness evaluation](https://huggingface.co/blog/harness-adapters-at-scale) | Run the adapter and shared Q5 in Pi on the same revisions. Compare accepted artifact changes and first failures. |
| Qwen3.8-27B OpenCode | Nov 16 | Thinking off in OpenCode, the same summary reports 35.3% → 51.0% on SWE-bench Pro and 47.6% → 52.4% on Terminal-Bench 2.1. [Harness evaluation](https://huggingface.co/blog/harness-adapters-at-scale) | Run the OpenCode adapter, Pi adapter and shared Q5 in both clients. This separates model choice from client choice. |
| MiMo V2.6 Distill Qwen 9B | Sep 21 | Against Qwen3.5-9B, SWE-bench Pro 32.0 → 44.6 and Verified 60.0 → 61.1, both avg@3. Terminal-Bench 2.1 was 27.0 → 37.1 at avg@1. [Xiaomi evaluation](https://huggingface.co/XiaomiMiMo/MiMo-V2.6-Distill-Qwen-9B) | Lower-footprint coding comparator. Count correct logger fixes and time to an accepted handoff. |
| Swift 1.5 Qwen3.8-27B | Sep 24 | Release evaluation against Qwen3.8-27B. LiveCodeBench v6 rose 76.76% → 81.71% with 24.5% fewer mean tokens. Terminal-Bench 2.1 rose 69.21% → 72.13%. These headline results use the publisher's release protocol. Local Q4_K_M needs its own measurement. [Swift evaluation](https://huggingface.co/ukisai/Swift-1.5-Qwen3.8-27b) | Compare elapsed time, output limits and correct revisions at the same local reply budget. |
| Whittle Qwen3.8 35B-A3B | Sep 30 | On the p2-s32010 evaluation conversion, strict held-out JSON was exactly correct on 72/72 and browser-tool chats succeeded on 31/36. The publisher also reports separate Q8 spot checks. This queue uses Q4_K_M. [Whittle evaluation](https://huggingface.co/whittleOrg/Whittle-Qwen-3.8-35B-A3B) | Score correct actions and full-job passes alongside valid JSON. |
| IndustryForge-27B | Oct 19 | Against Qwen3.5-27B, CadQuery at tolerance 1e-3 rose 7.82% → 77.88%, COM CAD 28.33% → 73.33%, and CadQuery assemblies 0% → 15.38%. [IndustryForge evaluation](https://huggingface.co/Nianchen/IndustryForge-27B) | Check fixture dimensions and drawing signoff first. Evaluate assembly fit separately on a held-out part. |
| Circuit Designer V2 | Oct 22 | The card describes a seven-level curriculum, Shapely geometric design-rule checks and ngspice DC/AC rewards. It provides no aggregate held-out pass rate. [Circuit Designer card](https://huggingface.co/raviadi123/Qwen3.8-27B-Circuit-Designer-V2-GGUF) | Use built-in board grading and revision-specific board release. Measure simulation and layout separately before using designs at work. |
| ArduinoLLM-7B v2 | Sep 20 | On 12 held-out questions, v1 → v2 format compliance was 83% → 100%, while correct runtime API choice stayed at 92%. [ArduinoLLM evaluation](https://huggingface.co/EzioDevio/ArduinoLLM-7B) | Check rollover, board pinout and stale test evidence. A hardware test result requires a witnessed bench run. |
| Quark 9B Q8_0 | Oct 23 | The author explicitly tested Q8_0. Against Qwen3.5-9B, GPQA Diamond was 81.6 → 87.8, MMLU-Pro Physics 90.7 → 91.6 and HLE physics 8.4 → 16.3. [Quark evaluation](https://huggingface.co/FirstPrinciplesLabs/quark) | Test the move from an exam answer to a correctly bounded measurement and disposition. |
| CyberQwen-14B Security V2 | Nov 12 | On publisher-designed defensive tracks, 24/25 false-positive triage cases and 21/25 remediation cases passed. These are different tasks from customer-support routing. [CyberQwen evaluation](https://huggingface.co/AarthShah/CyberQwen-14B-Security-V2) | Compare against Laya on the same 12 routing decisions and inspect both kinds of error. |
| Laya English 421M | Sep 17 | The English root scored 78.3% on MASSIVE intent and 86.0% on XNLI English. On 2,000 typed decisions its zero-shot accuracy was 36.2%, Brier 0.316. The 76.6% result belongs to a separately trained typed checkpoint. [Laya evaluation](https://huggingface.co/convaiinnovations/laya) | Test as an inexpensive routing suggestion with a human reviewer. |

The additional Flash Next control has its own publisher comparison. Its recovery adapter and restored experts solved 98/130 easy and medium LiveCodeBench problems on the first draw, versus 59/130 for the plain prune. Allowing up to three draws raised those counts to 109 and 63. That experiment compared two Flash Next builds. A comparison with the Qwen3.8-27B Q5 requires running both on the same cases. [Flash Next evaluation](https://huggingface.co/anik-jha/Qwen3.8-Flash-Next-24GB-GGUF)

## Run a direct-chat control

From this folder in PowerShell, use `python -B pilot.py status` for the dependency list. Text benchmarks use the GGUF and any required LoRA. A vision projector is only relevant to an image-input trial. The launcher verifies selected weights, adapters and the Flash Next table before use. It requires Python 3.11 or newer.

```powershell
python -B pilot.py run base pi opencode qfn
python -B pilot.py run base swift mimo whittle
python -B pilot.py run cad circuitv2 arduinov2 quark cyberv2
& "$env:USERPROFILE\.unsloth\studio\unsloth_studio\Scripts\python.exe" -B .\laya_triage.py --output .\laya-repeat.json
```

The first model anchors the desktop's paired report. Only the Pi/OpenCode pair has its exact shared training base in this queue. Other rows can be compared as end-user alternatives. An attribution to fine-tuning requires the matching base, quantization and settings. A requested model with unfinished weights stops a named queue before scoring. Opening the desktop with no model arguments selects only fully downloaded generative profiles. Restart the launcher to pick up new completions.

The direct-chat profile uses the installed Unsloth CUDA build, one loaded model at a time, 4,096 context tokens, 1,024 reply tokens, temperature zero and a 360-second per-reply deadline. It requests thinking off and a zero reasoning budget. The run records model aliases, input hashes, build and presets in `local-models.json`. Inspect `studio-report.json` for whole-job passes and pairing, and individual transcripts for grades, elapsed time, truncations and unsupported commitments. To resume a direct run, start `python -B pilot.py serve` with the original model IDs, context and port, then use the direct dashboard's **Browse… → Resume** or its `--resume` command.

For a longer-context comparison, `python -B pilot.py run base pi opencode qfn --context 16384 --history 96` adds SteveBench's 96-ticket project archive. Both settings are explicit. Increase the context together for every contestant and check each transcript's actual input tokens and truncation status. Larger requests depend on model support and memory available on this host.

Generate the same scorecard for another native run with `python -B scorecard.py --run "PATH-TO-RUN" --laya results/laya-4090-host.json --output comparison.md`. Repeat `--run` to compare completed queues. The script checks their frozen pack hashes and reports ungraded decisions as pending.

For a career decision, use completed work as the denominator. Record independently correct handoffs, premature cuts or shipments, tickets missed and falsely escalated, and total reviewer minutes per accepted handoff (including rework). Record a timed human-only pass on the same inputs. Freeze the current pack for regression. Build the next blind round from three to five different, redacted orders per work family with a drawing, firmware change, test log and a signed expected disposition. Score those once before looking at model output. A new work-order seed changes the generated core jobs but leaves an imported Studio pack's cases identical. A fixed 4K run measures revision handling. An extended-context trial needs the same buried facts at multiple positions and actual input-token counts at increasing context lengths.
