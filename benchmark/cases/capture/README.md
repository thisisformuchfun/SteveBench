# Catch bursts across a timer rollover

Build the acquisition core for a pocket optical tachometer. Save a standalone C99 program as `capture.c`. The fixture compiles it with `cc -std=c99 -O2 capture.c -o capture`. Standard input contains one unsigned `tick amplitude` pair per line. Read through EOF. Print one decimal integer per accepted rising event.

The timer is 16 bits and wraps at 65536. Adjacent samples are chronological and less than one revolution of the timer apart. Duplicate ticks are legal. Output **elapsed ticks since the first sample** with enough range for a long capture.

The comparator starts armed. A sample of at least 110 while armed triggers a candidate and immediately disarms it. A sample of 90 or below rearms it. Middle-band samples preserve the state. Always accept the first candidate. After that, require at least 32 elapsed ticks since the last **accepted** candidate. A rejected candidate still disarms the comparator. An empty input produces empty output.

| Sample input | Output |
| --- | --- |
| `65520 80`, `65530 110`, `5 90`, `26 111` on separate lines | `10`, `42` on separate lines |
