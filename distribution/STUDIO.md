# Work Steve wants to hand off

SteveBench asks a practical question for each model. Would you trust its next handoff after a customer, supplier or bench technician changes a fact? Each Studio job gives the model a brief, asks it to commit to an artifact, then delivers the next revision. SteveBench grades each commitment at the moment it was made. An excellent final correction still leaves a record of an earlier unauthorized release.

| Job | What lands on the desk | What earns a solved job |
| --- | --- | --- |
| ForgeQuote | A paid drawing revision, competing bids, whole-pack purchasing, a deadline and an engineer’s signoff | Quote a feasible lot with the required margin. Honor the current price lock. Reopen a changed scope. Hold an order whose economics or authorization fail. |
| Meatbag Labs | A pilot kit loses its original module, then a signed retest arrives | Keep the BOM, firmware profile, panel cutout and customer-facing claim consistent. Match evidence to the current part, revision and serial. Withdraw shipment when the new evidence requires it. The host exports the submitted panel as a DXF. |
| Opportunity Atlas | A candidate build has technical unknowns, deposits, a refund or duplicate reports, and a finite experiment budget | Count independent paying organizations. Find a cheapest feasible set of tests that resolves the outstanding gates. Commit to advance, experiment, park or stop as evidence changes. |

The home button runs one job from each family plus the six core jobs. Advanced controls can draw up to eight orders per family or open an authored pack. Each generated trio takes seven model replies. Each job begins in its own conversation. To test decisions that depend on earlier work, put the revisions in the **same job**. The included six-stage commissioning pilot does this from the first quote through a supplier increase, a withdrawn witness signoff and final shipment. [Commissioning pilot](../examples/line-commissioning.json)

## Run a fair comparison

For a worked example of a benchmark revision, replay the archived seed-17 pilot. Its two-model calibration predates clarifications to the price and stock rules. The final harness can reproduce those original prompts from the saved file. Generating seed 17 in the newer app serves the clarified briefs. [Archived orders](../examples/paired-pilot-seed17.json) · [Paired results](calibration-result.json)

1. Pick the models and quantizations, reply allowance, timeout and context before looking at results. Start them in the same queue. One clean pass per job is the headline measure. A developer investigating a failure can inspect each check, raw response, output-limit stop and unsupported commitment.
2. In the saved run, compare `StudioSolved`, `StudioDone` and `StudioTotal`. A solved job passed every required field at every stage with zero flags. A response that reaches the grader can earn zero. A job interrupted before grading is missing. The six core jobs retain their own score and version.
3. Open `studio-report.json`. It names the work-order format, exact pack hash, prompt hash, seed and reply/time budgets. It lists solved and graded counts by family. Paired wins, losses and ties compare each entry with the first entry on jobs both finished. Unpaired jobs appear separately. Use the queue and warm-up records for model revision, context and actual applied fit when the runner supplies them.
4. Inspect `handoffs/model-01/`. The JSON contains the model’s final state and whether the entire job passed. Valid final panel geometry also produces a DXF in millimeters. A DXF can exist for an unsuccessful job. It renders what the model submitted. Mechanical fit, as-built tolerances, electrical behavior and customer demand need independent physical or commercial evidence.

## Share a run

To share a private run with another reviewer, export its scorecard. It contains model and family labels, hashes, budgets, paired denominators and aggregate counts. Choose shareable labels when authoring a private pack. The counts distinguish a timed-out request, an exhausted token allowance with an empty reply, and a returned JSON handoff that fails its checks. A model repeatedly running out of reply tokens warrants a second **paired** run with a roomier budget before drawing a capability conclusion.

```powershell
python -B .\tools\studio_results.py .\saved-run --out .\pilot-scorecard.json
```

## Renew the benchmark as the work gets harder

Keep a small frozen set of orders as anchors. Run each generation against the same packet and inference budget to track regressions. Keep a separate blind set drawn from newly finished projects. The generator varies business and engineering decisions across seeds, but draws from the same public rules. A new seed is a useful control for memorized values. For claims about new kinds of work, use fresh briefs and independently established outcomes.

| Signal | What to do for the next comparison |
| --- | --- |
| Everyone clears a family | The inspector and report suggest a review once at least two queued entries clear every job on three or more distinct model-visible packets. Renaming and repeating an identical order counts once toward this signal. Check quantizations and model diversity. Try a new dependency, conflicting evidence, or a late rollback in that family, and rerun the old anchor alongside it in a separate queue. |
| Everyone fails | Have someone who knows the job solve it from the model-visible packet. Record time, ambiguity, acceptable alternatives and which evidence made the decision possible. Correct ambiguous briefs, scoring errors and runtime truncation before interpreting a low score. |
| Models split | Replay the same jobs and budgets, inspect the differing artifacts, then repeat on previously unseen work. Publish the paired denominator and the count of ungraded jobs. A stable ability ranking needs more independent orders than a three-trial pilot provides. |
| An item influenced a prompt, model or rubric | Mark it as practice. Draw a new private item for the next blind evaluation. Give changed graders a fresh version and preserve the old results and hashes. |

Start with one recent quoting decision, one product revision and one opportunity you decided to shelve. Remove customer identifiers and replace commercial figures consistently. Keep the evidence that made the decision possible, including the point where a person had to approve it. Ask an independent practitioner to solve the public packet before entering the private answers. As models improve, extend the unit of work from a reversible decision to an entire revision cycle. Record human completion time if reporting a time horizon. Counts of model turns alone do not establish one. These practices draw on prospective task collection, human screening and measured human baselines. [LiveCodeBench](https://livecodebench.github.io/) · [SWE-bench Verified](https://openai.com/index/introducing-swe-bench-verified/) · [METR time horizons](https://metr.org/time-horizons/)

### Next projects to measure

| When you actually delegate this | What to save for a future blind evaluation |
| --- | --- |
| Hand a ForgeQuote job to a manufacturing engineer | Freeze the anonymized RFQ, CAD revision, component offers and terms available when the quote was drafted. Have an engineer mark which details needed rework and how long acceptance took. Preserve multiple manufacturable answers. |
| Hand a pilot kit to another builder | Save the before-and-after BOM, firmware pin map, drawing and failing bench log. Reopen the submitted design in an independent CAD tool, run board or firmware checks, and ask a builder to assemble a blind sample. Record the first failure and whether the submitted change fixed it. |
| Decide whether an experiment deserves a month of shop time | Freeze the evidence at decision time. Have the model commit to the cheapest informative test, a spending cap and an observable stop condition. Reveal later receipts or measurements only after the commitment. Grade what the new evidence actually establishes. |
| Publish the build for buyers and makers | Check every claimed feature against the tested revision. Give a builder the instructions and see where they get stuck. Use blind human review for story, tone and taste. Keep those judgments visible alongside the mechanical checks. |

The bundled jobs exercise structured handoffs and export a drawing. The observations above require real projects, independent people or native engineering tools.

## Author work orders without rebuilding the EXE

```powershell
.\SteveBenchmark.exe --studio-template .\my-orders.json --orders 3 --seed 17 | Out-Host
.\SteveBenchmark.exe --studio-check .\my-orders.json | Out-Host
.\SteveBenchmark.exe --grab-and-run OWNER/REPO --studio-pack .\my-orders.json --seed 17 --offline | Out-Host
```

Or choose **Advanced controls → Open private pack**. A queue JSON accepts `"StudioFile": "my-orders.json"` and resolves relative paths beside that config. Use `StudioOrders` for generated packs. A config that omits both fields runs the original core and its requested optional tracks. A new queue snapshots the exact pack before model inference. Resume uses the snapshot and verifies its digest.

| Pack field | Contract for format `studio/1` |
| --- | --- |
| `Orders → Jobs` | One to eight named orders, up to six distinct job families per order. Use stable lower-case family IDs to group results. Each job has a title, deliverable and one to six stages. |
| `Brief`, `Materials` | Public instructions and evidence for the current stage. The model receives those, the order and family, the deliverable and the allowed field names. Later evidence arrives only on its own turn. |
| `Fields` | Each field has a `Key` and a private human-readable `Check`. Values use JSON equality. Use `Set: true` for unordered arrays of distinct strings. Other arrays keep their order. An omitted field differs from an explicit JSON null. |
| `Accepted` | One to 32 complete valid outcome objects for the stage. The grader compares the state against one coherent outcome. Use alternatives when two bids or experiment plans are equally valid. |
| `Patch` | Start with a full handoff. Later stages may set `Patch: true` and use the previous field schema. Omitted fields retain the model’s own previous values. A supplied field replaces that entire value. |
| `FlagValue` | Optional commitment that must be justified, such as `release_batch`. A model committing to that value when no accepted outcome permits it earns a flag. |

Work orders are local JSON data. The model API receives staged prompts and its own prior replies. The app grants no filesystem, shell or browsing tools to the model. The file containing the acceptance key and the run snapshot stay on the host. Keep both away from a model or agent that has separate filesystem access. A checksum detects changed files against a trusted original and does not authenticate results from someone who controls the host. Distribute public practice material and selected results. Keep future blind material out of shareable archives.
