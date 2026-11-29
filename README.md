# SteveBench

I run R&D. I want to hand a local model a ridiculous prototype idea once and get back something I can build.

## RTX 4090 leaderboard

Every model gets the same six briefs and eight minutes per design. **% resolved** counts designs that pass all five checks.

| Model (Pi) | % resolved | Designs passed | Quant · GPU layers |
| --- | ---: | :--- | --- |
| [Qwen3.8 27B](https://thisisformuchfun.github.io/SteveBench/runs/qwen38-27b-pi.html) | **[33.3%](https://thisisformuchfun.github.io/SteveBench/runs/qwen38-27b-pi.html#cases)** | `■■□□□□` 2/6 | Q4_K_M · 66/66 |
| [MiMo V2.6 Distill Qwen 9B](https://thisisformuchfun.github.io/SteveBench/runs/mimo-9b-pi.html) | **[0%](https://thisisformuchfun.github.io/SteveBench/runs/mimo-9b-pi.html#cases)** | `□□□□□□` 0/6 | Q8_0 · 33/33 |
| [Qwen3-VL 8B Thinking](https://thisisformuchfun.github.io/SteveBench/runs/qwen3-vl-8b-pi.html) | **[0%](https://thisisformuchfun.github.io/SteveBench/runs/qwen3-vl-8b-pi.html#cases)** | `□□□□□□` 0/6 | Q4_K_M · 37/37 |
| [Qwen3.8 Flash Next 24GB](https://thisisformuchfun.github.io/SteveBench/runs/flash-next-pi.html) | **[0%](https://thisisformuchfun.github.io/SteveBench/runs/flash-next-pi.html#cases)** | `□□□□□□` 0/6 | REAP25 IQ4_XS · 49/49 |

Latest run 2026-11-29 UTC. On my everyday 4090 desktop, 20 of 24 attempts hit eight minutes.

[Case-by-case results](https://thisisformuchfun.github.io/SteveBench/#matrix) · [Run it](distribution/RUNNING.md) · [Scoring and limits](benchmark/README.md)

## What they have to build

| Design | What I test |
| --- | --- |
| [Fold an optical bench into a 96 mm deck](https://thisisformuchfun.github.io/SteveBench/designs/deck.html) | Fit three packages around a raised keep-out while the beam, cables and center of mass all stay in spec. |
| [Build a two-range optical receiver](https://thisisformuchfun.github.io/SteveBench/designs/frontend.html) | Choose real resistor and capacitor values for two gain ranges at their worst tolerance corners. |
| [Catch bursts across a timer rollover](https://thisisformuchfun.github.io/SteveBench/designs/capture.html) | Compile C99 and exercise a 16-bit timer through more than 4.29 billion elapsed ticks. |
| [Recover a weak optical signal under drift](https://thisisformuchfun.github.io/SteveBench/designs/lockin.html) | Recover in-phase and quadrature amplitudes through drift, missing phases and noisy samples. |
| [Fit a sensor stream through a narrow radio link](https://thisisformuchfun.github.io/SteveBench/designs/telemetry.html) | Match wire bytes exactly, then reject corrupt and noncanonical sensor frames. |
| [Keep a triggered camera inside its RAM budget](https://thisisformuchfun.github.io/SteveBench/designs/recorder.html) | Schedule camera exposures across storage stalls without overflowing RAM before the drain. |

[Executable grader](benchmark/judge.py) · [Reference designs](benchmark/reference/) · [Windows download](https://github.com/thisisformuchfun/SteveBench/releases/download/v0.6.0/SteveBench-0.6.0-win-x64.zip)
