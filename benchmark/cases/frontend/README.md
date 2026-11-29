# Build a two-range optical receiver

I want to measure both a dim fluorescence pulse and a bright reference pulse with the same 3.3 V ADC. Design two switchable transimpedance feedback networks. Save `frontend.json` with keys `dim` and `bright`, each containing `r_kohm` and `c_pf`.

| Available feedback resistors (kΩ) | Available capacitors (pF) |
| --- | --- |
| 15, 22, 33, 47, 68, 100, 150, 220, 330, 470, 680, 1000 | 4.7, 10, 22, 33, 47, 68, 100, 150 |

The ADC has 4096 codes over 3.3 V. The output starts at 0.18 V, increases with photocurrent, and must stay at or below 3.05 V. Use the worst case at each spec boundary. Resistors are ±2% and capacitors are ±10%. The fixture adds exactly 8 pF in parallel with each capacitor.

| Quantity | Dim | Bright |
| --- | --- | --- |
| Maximum current | 3.8 µA | 75 µA |
| Smallest current change | 12 nA | 0.24 µA |
| Minimum ADC step | 9 codes | 9 codes |
| Maximum time to settle within 1% | 100 µs | 11 µs |
| Minimum 10–90% rise time to reject spikes | 20 µs | 2 µs |

Use the single-pole model. Gain in volts is current in µA times resistance in kΩ divided by 1000. Time constant in µs is resistance in kΩ times total capacitance in pF divided by 1000. Settling time is `ln(100) × τ` and rise time is `ln(9) × τ`. Submit parts for both ranges.
