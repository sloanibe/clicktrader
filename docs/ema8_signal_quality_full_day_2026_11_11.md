# EMA8 signal quality — full 06:30–14:00 window

User-requested follow-up to the [morning percentage study](ema8_signal_quality_2026_11_11.md).
Entry percentage is the objective. Profit, costs and successful-entry count do
not rank candidates. No indicator code was changed.

Same MESZ26 six-tick bars, 27 clean sessions and exclusions. Entries are allowed
from 06:30 inclusive until 14:00 exclusive, using chart timestamps assumed
Pacific local time. All signals are classified independently, including
overlapping signals: +6 ticks before −12 ticks is success; unresolved cases
at session close are separate. Classification barriers are not actual exits.
The primary denominator includes all signals, including unresolved cases.

The [generated report](../analysis_output/ema8_signal_quality_full_day_2026_11_11/report.md)
and [manifest](../analysis_output/ema8_signal_quality_full_day_2026_11_11/manifest.json)
record the complete experiment. All dates were examined previously; later
chronological checks are not a new untouched holdout.

## Full-window comparisons

| Rules | All-days successes/signals | All-days % | Later six days successes/signals | Later % | Signals/day, all days |
|---|---:|---:|---:|---:|---:|
| Current independent baseline | 342/469 | 72.92% | 122/169 | 72.19% | 17.37 |
| Baseline with gap ≥9 ticks only | 130/169 | 76.92% | 45/61 | 73.77% | 6.26 |
| Selective development profile | 126/159 | 79.25% | 45/60 | 75.00% | 5.89 |
| Moderate development profile | 214/275 | 77.82% | 69/91 | 75.82% | 10.19 |
| Validation-selected profile | 1110/1492 | 74.40% | 360/529 | 68.05% | 55.26 |

Four baseline signals were unresolved at close. The nine-tick-gap, selective,
and moderate groups had none. Do not interpret classifications as profit.

The nine-tick-gap change preserves all other current rules. Its observed
percentage rose from 72.92% to 76.92% across the full window. Its day-bootstrap
95% interval for improvement is −0.30 to +8.02 percentage points, including zero.
The morning-only result had been 79.79%; extending entries to 14:00 lowers the
aggregate percentage of that same simple filter to 76.92%.

## Higher-percentage research profiles

The selective profile is the highest development-percentage candidate with
at least 60 development signals and eight active development days. It scored
57/67 = 85.07% in development, 24/32 = 75% in validation, and 45/60 = 75% later.
It has the highest full-sample percentage among the locked shortlist, **79.25%**.
That aggregate comparison is descriptive, not a prospective selection result.

Selective criteria, mirrored for longs and shorts:

- EMA8/EMA24 ordered in the direction, separated by at least nine ticks.
- Best recent directional three-bar EMA8 and EMA24 slopes at least zero;
  this removes the original 39-degree minimum steepness requirements.
- Preserve the strict two-trend/two-countertrend preceding candle pattern.
- Allow the signal extreme from one tick short of touching EMA8 through
  4.5 ticks beyond it. This includes near touches that the current rules reject.
- Signal close on the trend side of EMA8; trend-colored or zero-body candle.
- Signed eight-bar close displacement divided by total absolute close movement
  must be at least 0.20, a directional-efficiency requirement.
- No extra fresh-extreme requirement or minimum rejection-tail size.

The moderate profile uses nine-tick spacing, nonnegative best recent slopes,
one to four countertrend candles preceded by a trend candle, up to two ticks
of penetration or a one-tick near touch, and a new extreme of at least one
tick beyond the prior two bars. It does not impose the efficiency filter.
Exact machine-readable rules are in `selection_lock.json`.

## Selection caveat and recommendation

The fixed policy selected the evidence-weighted profile on validation success
percentage: 75.41%, versus 75.00% for the selective profile. That selected model
fell to 68.05% on later days, below the later baseline of 72.19%. This selection
failure must remain visible. Do not replace the chosen model after viewing
later outcomes and describe the replacement as independently validated.

Practical next comparisons are the simple nine-tick-gap baseline and the
selective/moderate profiles, using fresh sessions. Their full-window results
are promising observed percentages, but none establishes a reliable universal
maximum. Keep current indicator rules unchanged pending that comparison.

## Reproduce

```bash
python3 -m unittest discover -s tests -p 'test_*ema8*.py'
python3 tools/optimize_ema8_signal_quality.py --entry-end 14:00
```

The run tested 7,680 core combinations and 4,320 refinements on the original
16 earlier development days. It retained the original five validation and six
later-check days. Results, daily classifications, complete scans and signal
ledgers are saved in `analysis_output/ema8_signal_quality_full_day_2026_11_11`.
The morning run and its original artifacts were preserved separately.
