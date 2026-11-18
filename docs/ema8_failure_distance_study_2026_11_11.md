# EMA8: smaller failure distances with the success distance fixed

Tested the user's requested tradeoff on the **current broadened EMA8 entry
rules**, with no minimum-tail restriction. All 1,531 entries remain unchanged;
only the adverse-price barrier used to classify failure changes.

The [full report](../analysis_output/ema8_failure_distances_2026_11_11/report.md)
and [manifest](../analysis_output/ema8_failure_distances_2026_11_11/manifest.json)
contain all widths, periods, daily outcomes, bootstrap intervals and individual
classifications. No indicator or trading-exit source code changed.

## Units and definition

- MES tick size is 0.25 price points. The chart has six-tick bars, equal to
  **1.5 points**, not six points. Twelve ticks equal three points.
- Reference entry: completed signal-bar close. Success remains **+6 ticks** in
  the trade direction. Test adverse failure distances of **3 through 12 ticks**.
- Evaluate subsequent data through the 14:00 session close, with no earlier
  bar-count horizon. Unresolved cases are separate and stay in the denominator.
- Full 06:30–14:00 chart-time entry window, assumed Pacific local time. Same
  27 clean days and data-quality exclusions as the prior studies.
- Independent signals, including overlaps. Classification levels do not model
  the user's actual profit-taking exits. No fixed-target P&L ranking is used.

With fixed entries and a fixed success level, a narrower failure barrier cannot
create new successes. The question is how much success percentage is sacrificed
for each reduction in failure distance. Monotonicity was verified signal by
signal, and the 12-tick replay exactly matched the prior baseline.

## Results

| Failure distance | Price points | Distance reduction | Successes / 1,531 | Success % | Later six-day % |
|---|---:|---:|---:|---:|---:|
| 12 ticks | 3.00 | Baseline | 1,114 | **72.76%** | 69.65% |
| 11 ticks | 2.75 | 8.3% | 1,090 | **71.20%** | 68.19% |
| 10 ticks | 2.50 | 16.7% | 1,061 | **69.30%** | 66.36% |
| 9 ticks | 2.25 | 25.0% | 1,027 | **67.08%** | 64.17% |
| 8 ticks | 2.00 | 33.3% | 985 | **64.34%** | 61.61% |
| 7 ticks | 1.75 | 41.7% | 934 | **61.01%** | 59.23% |
| 6 ticks | 1.50 | 50.0% | 876 | **57.22%** | 56.12% |
| 5 ticks | 1.25 | 58.3% | 797 | **52.06%** | 51.01% |
| 4 ticks | 1.00 | 66.7% | 727 | **47.49%** | 46.98% |
| 3 ticks | 0.75 | 75.0% | 628 | **41.02%** | 40.04% |

## Practical interpretation

There is no free reduction or proven universal sweet spot. **10–11 ticks** is
the most conservative range for a follow-up comparison when preserving success
percentage matters:

- Eleven ticks gives up 1.57 percentage points and 24 of the 1,114 original
  successes, while reducing the failure distance by one tick.
- Ten ticks gives up 3.46 points and 53 original successes, while reducing
  distance by two ticks.
- Nine ticks gives up 5.68 points for a 25% distance reduction.
- Six ticks makes the success/failure distances equal, but lowers success to
  57.22%, a 15.55-point decrease.

The choice depends on how much percentage deterioration is acceptable. Tightest
observed width within one percentage point of baseline is still twelve ticks;
within two or three points it is eleven ticks; within five points it is ten.
These are transparent tradeoff constraints, not optimization of actual profit.

The pattern appears in all chronological segments. For example, a ten-tick
failure distance had success rates of 71.57%, 69.46% and 66.36% in development,
validation and the later check, versus 75.51%, 72.15% and 69.65% at twelve ticks.
These dates were examined previously and are not a newly untouched holdout.

Ten thousand paired day-bootstrap resamples per reporting period describe
uncertainty. Across all days, the ten-tick-minus-twelve-tick success difference
interval is −4.40 to −2.62 percentage points; the eight-tick interval is
−9.68 to −7.23 points. These intervals describe the classification tradeoff;
they do not establish actual exit-strategy profitability or broker fills.

## Verification and reproduction

```bash
python3 tools/compare_ema8_failure_distances.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

- Current indicator source hash matches the compiled, C#-verified broadened
  baseline from the preceding-pattern implementation.
- All distances use exactly the same entries. No new successes can appear as
  failure distance narrows; this nesting was asserted for every adjacent width.
- Twelve-tick results match previous classification labels and bar indices.
- Opening levels are processed before unsequenced high/low extremes. Ambiguous
  dual touches are flagged conservatively. Entry-bar extremes are never fills.
- Thirty-seven Python tests passed, including long/short symmetry, unchanged
  six-tick target, smaller-failure rejection, session boundary and opening gaps.

The actual profit-taking/exit strategy remains unspecified. A smaller failure
classification distance does not guarantee a correspondingly smaller realized
loss under that separate strategy. No stop settings or order logic were changed.
