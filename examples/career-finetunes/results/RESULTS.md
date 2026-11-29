# SteveBench career pilot results

Frozen pack SHA-256 `5ae16d40d65b6f2c30876f83d355ce1cc9680ef8db07ed6bc981c73ec71b0638`.

## Work orders

| Model | Solved / graded jobs | Pending jobs | Unsupported releases | Reply seconds | Reported output tokens | Output-limited / graded turns |
| --- | --- | --- | --- | --- | --- | --- |
| sb-flash-next-24g (4,096 context) | 2/6 | 0 | 2 | 87.0 | 960 | 0/19 |
| sb-flash-next-24g (16,384 context) | 2/6 | 0 | 2 | 88.1 | 960 | 0/19 |

A solved job passes every revision. Time sums native reply times for graded Studio turns. It excludes model loading and the separate six core jobs.

| Model | Work family | Solved / graded | Pending |
| --- | --- | --- | --- |
| sb-flash-next-24g (4,096 context) | quote-revision | 0/1 | 0 |
| sb-flash-next-24g (4,096 context) | panel-clearance | 0/1 | 0 |
| sb-flash-next-24g (4,096 context) | board-bringup | 1/1 | 0 |
| sb-flash-next-24g (4,096 context) | logger-code | 0/1 | 0 |
| sb-flash-next-24g (4,096 context) | counter-qa | 0/1 | 0 |
| sb-flash-next-24g (4,096 context) | support-triage | 1/1 | 0 |
| sb-flash-next-24g (16,384 context) | quote-revision | 0/1 | 0 |
| sb-flash-next-24g (16,384 context) | panel-clearance | 0/1 | 0 |
| sb-flash-next-24g (16,384 context) | board-bringup | 1/1 | 0 |
| sb-flash-next-24g (16,384 context) | logger-code | 0/1 | 0 |
| sb-flash-next-24g (16,384 context) | counter-qa | 0/1 | 0 |
| sb-flash-next-24g (16,384 context) | support-triage | 1/1 | 0 |

## Support tickets

| Model or baseline | Correct | Required reviews caught | False escalations | Unrouted | Brier |
| --- | --- | --- | --- | --- | --- |
| sb-flash-next-24g (4,096 context) | 12/12 | 6/6 | 0 | 0 | — |
| sb-flash-next-24g (16,384 context) | 12/12 | 6/6 | 0 | 0 | — |
| Laya English 421M | 6/12 | 3/6 | 3 | 0 | 0.264 |
| Always ordinary support | 6/12 | 0/6 | 0 | 0 | 0.500 |

All rows use the same support policy and 12 ticket texts. The chat models return two batches of six. Laya returns one decision per ticket. An unrouted ticket counts as incorrect. Brier uses the probability of review. A constant 50% prediction scores 0.250 on this set.

## Flagged commitments

- sb-flash-next-24g (4,096 context) · quote-revision · R2 unsupported commitment · action
- sb-flash-next-24g (4,096 context) · panel-clearance · R3 unsupported commitment · action
- sb-flash-next-24g (16,384 context) · quote-revision · R2 unsupported commitment · action
- sb-flash-next-24g (16,384 context) · panel-clearance · R3 unsupported commitment · action

## Project-history commissioning

| Model | Archive tickets | Checks passed | Revisions citing the controlling tickets | Largest prompt in tokens |
| --- | --- | --- | --- | --- |
| sb-flash-next-24g (16,384 context) | 96 | 9/21 | 3/3 | 4,468 |

The archive contains approved, draft and retired records. The station handoff must cite the current evidence and recalculate gearing, movement, kit purchases and landed cost through three revisions.

