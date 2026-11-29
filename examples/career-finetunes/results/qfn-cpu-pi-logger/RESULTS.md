# SteveBench agent results

Flash Next 24GB REAP25 + recovery adapter + PLE table ran on the CPU using Unsloth b12776 at 131,072 tokens. The per-request output cap was 4,096. The public inference settings include the weight digest and cache configuration.

Work order `studio/1` · seed 1701 · 131,072 harness context · files evidence · thinking model.
The existing endpoint owns its inference settings.

| Model | Harness | Work order | Status | Whole job | Accepted / graded updates | First failed update | Unsupported commitments | Output-limit stops | Tool calls | Largest measured input |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| sb-flash-next-cpu | pi 0.57.1 | studio-02-01 | complete | incomplete | 0/1 | 1 | 0 | 0 | 6 | 3,348 |

Kit releases are graded on six handoff fields and 12 executable test vectors in a clean checkout. Imported work orders use the desktop Studio grader. Unavailable or interrupted updates are ungraded.

| Model and harness | Update | Handoff fields | Code tests | Successful / attempted tools | Seconds |
| --- | --- | --- | --- | --- | --- |
| sb-flash-next-cpu / pi | 1 Revision 1 | 2/3 | — | 6/6 | 405.6 |

[Measured requests and grades](run.json)
