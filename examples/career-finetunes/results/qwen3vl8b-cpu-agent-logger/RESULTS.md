# SteveBench agent results

qwen3-vl:8b ran on the CPU using Unsloth b12776 at 131,072 tokens. The per-request output cap was 1,536. The public inference settings include the weight digest and cache configuration.

Work order `studio/1` · seed 1701 · 131,072 harness context · files evidence · thinking model.
The existing endpoint owns its inference settings.

| Model | Harness | Work order | Status | Whole job | Accepted / graded updates | First failed update | Unsupported commitments | Output-limit stops | Tool calls | Largest measured input |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| qwen3-vl-8b-q4km-cpu | pi 0.57.1 | studio-02-01 | complete | failed | 0/2 | 1 | 0 | 2 | 0 | 1,070 |
| qwen3-vl-8b-q4km-cpu | opencode 1.18.19 | studio-02-01 | complete | failed | 0/2 | 1 | 0 | 1 | 1 | 3,795 |

Kit releases are graded on six handoff fields and 12 executable test vectors in a clean checkout. Imported work orders use the desktop Studio grader. Unavailable or interrupted updates are ungraded.

| Model and harness | Update | Handoff fields | Code tests | Successful / attempted tools | Seconds |
| --- | --- | --- | --- | --- | --- |
| qwen3-vl-8b-q4km-cpu / pi | 1 Revision 1 | 0/3 | — | 0/0 | 235.5 |
| qwen3-vl-8b-q4km-cpu / pi | 2 Revision 2 | 0/3 | — | 0/0 | 232.1 |
| qwen3-vl-8b-q4km-cpu / opencode | 1 Revision 1 | 0/3 | — | 1/1 | 307.8 |
| qwen3-vl-8b-q4km-cpu / opencode | 2 Revision 2 | 0/3 | — | 0/0 | 294.4 |

[Measured requests and grades](run.json)
