# 0.5.1 agent workbench archive

The [current leaderboard](../../../benchmark/README.md) uses the six-design R&D suite. The instructions here accompany the historical 0.5.1 ZIP. To replay these commands with a 0.6.0 executable, substitute `--legacy-agent-run` for `--agent-run`.

Open the [Windows workbench](https://github.com/thisisformuchfun/SteveBench/releases/download/v0.5.1/SteveBench-0.5.1-win-x64.zip), select **OpenCode**, **Pi**, or both, and press **Run with tools**. The local Unsloth router loads one verified model at a time. The coding clients, Bash and results run on this machine. The installed project uses Ubuntu in WSL. No sign-in is required.

If you already have a model open in Unsloth, Ollama or another OpenAI-compatible local server, select **Use an already running local server** and enter its loopback API address and exact model ID. Both clients use that running service. Its launch settings control the model window and reasoning. The workbench verifies the advertised model and the identity returned on inference. The CLI equivalents are `--endpoint` and `--server-model`.

## Choose the work

- **Kit release** gives the agent a Python repository, public tests, a job ticket and a searchable project archive. Four change orders cover the initial release, supplier repricing, an unsigned firmware retest and final authorization. The agent must repair the code and maintain a signed-evidence handoff. Each revision is scored on six saved fields and twelve executable checks. The grader reopens the submitted files and tests the code in a fresh workspace.
- **Career Studio** runs the existing quote, CAD fixture, board and firmware, logger, instrument QA and defensive support jobs through the selected clients. Each of the 19 handoffs becomes an incoming file. The native Studio grader evaluates the saved artifact with the pack's existing acceptance conditions and revision rules. An imported job that asks for a drawing disposition earns credit for that decision. It does not establish that a physical board or part works.
- **Choose a private Studio pack** runs the same workflow on a local `studio/1` file. The client receives the active instructions, materials and field names. Acceptance keys and future changes stay outside the working directory.

## Context and tools

The default requests **131,072 context tokens**, with up to 4,096 generated tokens per model request and 16 model requests per update. **Search workspace files** lets the agent retrieve only the records it chooses. **Issue archive in context** puts the entire archive in the first user message and also puts it on disk. For a context comparison, hold the model, harness, seed, archive size and reasoning setting fixed. Read the largest **server-reported input** and the termination status alongside the score. A configured window measures capacity. The server's token count measures what a request used.

OpenCode and Pi each get their own persistent conversation and workspace. The workbench supplies read, write, exact text edit and real Bash to both. Bash can search the archive, run Python and exercise the public tests. Both harnesses start with isolated client settings so that personal extensions and credentials cannot change the paired comparison. The workbench records the installed CLI version, session IDs, tool outcomes, submitted artifact hashes and server token usage.

The managed Flash Next profile uses a Q4_0 key and value cache for agent windows of 65,536 tokens and above. The 1,000,000-token choice also applies 4× YaRN scaling beyond the 262,144-token native window. It is an opt-in experiment. Evidence placement, actual token use and successful task completion must be measured separately at that setting. Other generative profiles can be selected once their pinned weights and any required adapters have finished downloading. Laya uses its separate classification runner.

For seed 1701, the installed Flash Next tokenizer counted **42,547 tokens** in the 1,536-record archive, **113,358** in 4,096 records and **968,687** in 35,000 records. The archive-in-context option issues this text in the first request together with the client's instructions and tools. At 128K, 4,096 records leave room for that overhead and follow-up work. File search can solve the same order with much less input. [Tokenizer receipt](../results/qfn-agents-128k/archive-token-counts.json)

## Run a comparison from PowerShell

From the SteveBench project root, run either command. The first uses the four-update kit release. The second runs the 19 career handoffs.

```powershell
& .\share\SteveBenchmark.exe --agent-run --models qfn --harness opencode pi --context 131072 --briefing files
& .\share\SteveBenchmark.exe --agent-run --models qfn --harness opencode pi --context 131072 --pack ".\examples\career-finetunes\work-orders.json"
```

Use `--agent-run --list` for model readiness and `--agent-run --help` for all settings. To compare the Pi and OpenCode fine-tunes, select `--models base pi opencode` once all three are ready. Each model is then tested in both clients. Set `--thinking off` to match the published harness-adapter comparison. For a full-archive trial, add `--briefing archive --records 1536` to the kit command.

To isolate the two-revision firmware logger job within the career pack, add `--job studio-02-01` to the second command. The original pack and its hash are kept with the results.

## Read the evidence

Choose a saved run and open **Run folder**. `RESULTS.md` reports whole-job passes, the first failed revision, unsupported commitments, output-limit stops, tool activity and peak input. `run.json` records the settings, runner hashes, model identity and per-request usage. The work-order directory holds the persistent Git checkout. Each graded update contains the frozen submission and a `changes.patch` against the previous submission or issued starter. Harness events and standard error are saved per update. A timeout, unavailable endpoint or interrupted update is visible as an infrastructure outcome. A completed turn with missing or wrong work receives its artifact grade.

Desktop runs live under `%LOCALAPPDATA%\SteveBench\agent-runs`. Use `--out` to select a new directory. The **Stop** button records cancellation and releases the workbench's own processes. For the original one-reply-per-handoff comparison, open **Direct benchmark…**.
