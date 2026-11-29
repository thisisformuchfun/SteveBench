# SteveBench agent results

Operator stopped the archived-input prefill to free the GPU for the file-search comparison. No completed handoff or model score was produced by this diagnostic.

Work order `kit-release/1` · seed 1701 · 131,072 harness context · archive evidence · thinking off.
The project contains 1,536 archived records.
The workbench starts the local Unsloth model with the saved preset.

| Model | Harness | Work order | Status | Whole job | Accepted / graded updates | First failed update | Unsupported commitments | Output-limit stops | Tool calls | Largest measured input |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| sb-flash-next-24g | opencode 1.18.19 | kit-release | harness error | incomplete | 0/0 | — | 0 | 0 | 0 | unreported |
| sb-flash-next-24g | pi 0.57.1 | kit-release | harness error | incomplete | 0/0 | — | 0 | 0 | 0 | unreported |

Kit releases are graded on six handoff fields and 12 executable test vectors in a clean checkout. Imported work orders use the desktop Studio grader. Unavailable or interrupted updates are ungraded.

| Model and harness | Update | Handoff fields | Code tests | Successful / attempted tools | Seconds |
| --- | --- | --- | --- | --- | --- |
| sb-flash-next-24g / opencode | 1 Initial order | ungraded | — | 0/0 | 280.9 |
| sb-flash-next-24g / pi | 1 Initial order | ungraded | — | 0/0 | 46.1 |

[Measured requests and grades](run.json)
