# HeikinAshi-CFRN cycle experiment, v3

Investigated 2026-10-17. The purpose is a broad cycle with less slope reversal
during fast countertrend excursions. The original green calculation, its
parameters, and its visibility are held fixed. These are response experiments,
not an estimate of executable trading performance or a CFRN formula match.

## Candidates and implementation

Compared the previous nested stochastic, Ehlers band-pass periods 80 and 120,
and TSI lengths 40/20. The two band-pass periods were declared before the probe;
there was no large grid search. The same development sample informed the
choice of default, so it is not an untouched holdout.

`HeikinAshiCFRNSlingshot.cs` now selects the operative cycle through `CycleMode`:

- **1, default:** Ehlers band-pass, period 80, bandwidth .15. A fixed eight-tick
  monotonic compression maps its price-unit output into signed plotted points.
- **0:** previous nested-stochastic cycle, preserved for comparison.
- **2:** TSI 40/20, a directional momentum alternative.

`ShowCycleComparison = true` overlays the unselected candidates. Only the
selected cycle supplies slope, loading/separation, release, return and cancellation
logic. The original green remains the default in every mode. All preview ticks
are calculated from completed state; cycle modes use no future bars, back-shifts,
forced slope retention, or trend-dependent offsets.

Full setup, parameter, formula and installation details are in the
[indicator guide](heikinashi_cfrn_slingshot.md).

## Recorded comparison

Input: the same MESU26 two-second HA diagnostic data used for prior revisions,
1,131,799 bars. The actual C# production engine emits every candidate, including
a separate instance for the 120-bar band-pass. All original green, brown and
legacy-stochastic values match the saved v2 replay exactly (maximum error 0.0).

Selection is independent of candidate cycle values and future prices:

1. Require 363 preceding observations since a reset so all candidates are warm.
2. Define price direction from the previous 80-bar close displacement. Require
   at least two price points of net movement and net movement / absolute path
   length >= .30 over those same 80 steps.
3. Require an original-green impulse beyond 20 in that direction within the
   prior 20 bars. Select when green crosses strictly beyond the opposite 20
   level. Leave at least 15 bars between selected excursions.
4. Measure the following five completed bars. Discard incomplete windows across
   gaps longer than 30 seconds. No trade outcomes enter selection or measurement.

These are **countertrend excursions**, including moves that become actual
reversals; they are not retrospectively chosen winning pullbacks. Both long
and short contexts contribute. There are **3,578 completed excursion windows**.
Three-bar cycle slope uses a .1-point-per-bar deadband, matching the chart.

| Candidate | Initially aligned with prior price direction | Kept aligned slope for all next 5 bars, among initially aligned | Avoided a clearly opposing turn, among initially aligned |
|---|---:|---:|---:|
| Previous stochastic | 1,830 / 3,578 (51.15%) | 297 / 1,830 (16.23%) | 313 / 1,830 (17.10%) |
| Band-pass 80 | 1,533 / 3,578 (42.85%) | 769 / 1,533 (50.16%) | 1,018 / 1,533 (66.41%) |
| Band-pass 120 | 1,128 / 3,578 (31.53%) | 477 / 1,128 (42.29%) | 794 / 1,128 (70.39%) |
| TSI 40/20 | 625 / 3,578 (17.47%) | 14 / 625 (2.24%) | 37 / 625 (5.92%) |

The conditional percentages have different denominators; initial alignment
coverage is shown explicitly. They do not establish that one candidate is a
better trading filter. Band-pass 80 is the starting default because it combines
greater slope persistence than stochastic with broader initial coverage and
less controlled reversal delay than band-pass 120. TSI often retains a bearish
value while its slope rises, which does not meet the requested behavior.

The plot uses the first chronological short-context excursion under those
rules, 2026-08-05 07:02:42 recorded chart time. Selection does not require a
candidate to look favorable. It ends at the next data gap if necessary rather
than displaying outputs during reset/warmup:

![Recorded comparison](../analysis_output/heikinashi_cfrn_cycle_comparison.png)

## Reversal delay

A separate controlled input combines an 80-bar price wave, a smaller eight-bar
fluctuation, and downward drift for 600 samples, then switches to a sustained
upward price ramp. Bandwidth and scale match the indicator. This deliberately
simple input illustrates the cost of memory; it is not representative proof.

The beginning of five consecutive rising three-bar slopes occurs 18 bars after
the upward reversal for band-pass 80, 33 for band-pass 120, and 7 for TSI. At
two seconds per bar, the first is 36 seconds. These starts are measured
retrospectively; confirming five slopes would require another four bars. They
are not live entry-delay estimates or universal latency bounds.

![Controlled reversal](../analysis_output/heikinashi_cfrn_cycle_comparison_reversal.png)

A pure band-pass also removes sustained trend drift and can ring or flatten
near zero even while price trends. Its phase need not agree with the range
chart's trend. We have not added a new automatic range-direction filter.

## Source-bar cadence

The reference screenshot is a four-tick range chart. This revision still uses
the HA chart's close as cycle input. On overlapping recorded dates Aug 5-Sept 11,
clock hours 06:30-13:00, the median time spanned by 80 bars was approximately
2.667 minutes for the two-second HA feed and 15.108 minutes for the four-tick
range feed (same-day windows, no resampling). Those are descriptive timestamps,
not proof of synchronized bar-completion times. Transferring the same period
number between feeds would change the effective horizon materially.

This revision does not reconstruct raw range bars from HA data or connect a
live secondary range series. Any later cross-chart implementation must establish
actual completion-time synchronization before using range values on the HA chart.

## Reproduce

The production engine and SDK checks are run by `tools/check_cfrn_slingshot.py`.
The independent analysis script requires matplotlib:

```bash
python3 tools/check_cfrn_slingshot.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition' \
  --replay /mnt/c/rangebar_diagnostics/HeikinAshiDiagnostic_2026-09-14_224625.csv \
  --output /tmp/heikinashi_cfrn_slingshot_v3_replay.csv
python3 tools/compare_slingshot_cycles.py /tmp/heikinashi_cfrn_slingshot_v3_replay.csv \
  analysis_output/heikinashi_cfrn_cycle_comparison.png
```

[Machine-readable measurements](../analysis_output/heikinashi_cfrn_cycle_comparison.json).
All numeric-response charts are exported as PNG and SVG. They are not
MultiCharts screenshots. Live chart rendering and alert delivery are unverified.
