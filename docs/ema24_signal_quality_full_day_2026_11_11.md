# RangeEMA24Bounce entry-quality research

Completed the same percentage-based research used for the EMA8 studies, over
**06:30–14:00 Pacific/chart time**. No indicator or strategy code was changed.

The [generated report](../analysis_output/ema24_signal_quality_full_day_2026_11_11/report.md),
[manifest](../analysis_output/ema24_signal_quality_full_day_2026_11_11/manifest.json),
and [signal ledger](../analysis_output/ema24_signal_quality_full_day_2026_11_11/signals.csv)
are the detailed record. Same MESZ26 export, six-tick bars, 27 clean days, and
data-quality exclusions as the EMA8 research.

## Objective and baseline

Maximize the **percentage of independent entries** reaching +6 ticks before
−12 ticks after the signal bar closes. These levels classify entry success;
they do not model the user's actual profit-taking exits. No profit, costs,
winning-signal count, or position lock is used in ranking. Unresolved signals
at session close remain in the denominator and are recorded separately.

The current `RangeEMA24Bounce.cs` already uses only EMA8/EMA24. It differs from
the diagnostic export's older `Ema24Bounce` flag. Reconstruct current entries
from the current C# source, not that flag. In the broad research universe,
1,147 bar classifications differ from the old diagnostic flag.

Current baseline rules, mirrored for short entries:

- Current EMA8 above EMA24.
- At least one of the recent seven three-bar EMA8 slopes is at least +18°.
- Mean of the recent five three-bar EMA24 slope angles is at least +20°.
- Mean absolute 8/24 gap over five bars is at least three ticks, reduced to two
  only when the signal bar's current three-bar EMA8 slope is at least +20°.
- Candle touches EMA24 or comes within one tick, closes strictly above EMA24,
  and has a strictly bullish body. Baseline excludes zero-body candles.
- No mandatory preceding candle pattern or 50 EMA rule.

The Python reconstruction matched the extracted, compiled production C# rule
engine on **all 7,102 broad candidate bars**, with **1,768 baseline signals and
zero mismatches**. The inputs are the exported EMA values rounded to six
decimals; this establishes source parity for those inputs, not which compiled
version is currently installed on the chart.

## Percentage results

| Period | Current baseline | Validation-selected candidate |
|---|---:|---:|
| Earlier 16 development days | 534/773 = 69.08% | 98/123 = 79.67% |
| Five validation days | 226/328 = 68.90% | 34/43 = 79.07% |
| Later six check days | 464/667 = 69.57% | 72/101 = 71.29% |
| All 27 clean days | 1,224/1,768 = **69.23%** | 204/267 = **76.40%** |

The baseline had 11 unresolved-at-close signals; the selected candidate had
none. Frequency changes from 65.48 to 9.89 signals per day, recorded as context
rather than an optimization goal. The selected candidate improved observed
percentage in all three chronological segments, but the improvement weakened
to 1.72 percentage points on the latest days.

The all-days paired day-bootstrap interval for the selected candidate's rate
improvement is +2.26 to +11.91 percentage points. On the later six days it is
−7.52 to +9.27 points, including zero. These are exploratory intervals, not
corrections for the full multiple-testing and repeated-data-use process.

## Exact selected research criteria

The candidate was selected using development and validation only; later-day
results did not alter it. Long/short rules mirror each other:

1. Current EMA8/EMA24 order in the signal direction, with current separation
   at least two ticks. This replaces the original dynamic five-bar-average gap.
2. Keep the recent seven-reading EMA8 best slope threshold of 18°.
3. Average three recent three-bar EMA24 slope readings and require at least
   10° in the trade direction. Baseline averages five readings and requires 20°.
4. Current three-bar EMA8 slope must be nonnegative in the trade direction.
5. Signal extreme may be up to two ticks short of EMA24 contact, or penetrate
   up to two ticks beyond it. Close remains strictly on the trend side of EMA24.
6. Rejection tail must be at least one tick. Body must match the trade
   direction, but zero-body candles are allowed in this candidate.
7. Signed net close movement over eight bars divided by total absolute
   close-to-close movement over those bars must be at least **0.40**.
8. No required preceding candle pattern or persistent-order filter; no 50 EMA.

The main research hypothesis is filtering for sustained directional progress
while permitting a shallower recovery around EMA24. This combination is not
established as a reliable optimum; it changes several rules together.

## Simpler one-filter comparisons

Each row keeps all baseline rules except the named additional/change criterion.
These are descriptive attribution checks, not alternative models selected on
later outcomes.

| Change to current baseline | All-days successes/signals | All-days % | Later successes/signals | Later % |
|---|---:|---:|---:|---:|
| Directional efficiency ≥0.40 | 54/72 | 75.00% | 24/32 | 75.00% |
| Current directional EMA8 slope ≥20° | 214/300 | 71.33% | 84/117 | 71.79% |
| Rejection tail ≥2 ticks | 760/1,080 | 70.37% | 280/399 | 70.18% |
| Actual EMA24 contact only | 927/1,335 | 69.44% | 345/495 | 69.70% |
| Fixed five-bar average gap ≥9 ticks | 80/120 | 66.67% | 29/41 | 70.73% |
| Penetration capped at two ticks | 783/1,151 | 68.03% | 306/445 | 68.76% |

The simple efficiency filter is worth a controlled fresh-data comparison, but
its sample is small: 22/28 successes in development, 8/12 in validation, and
24/32 later. Its all-days bootstrap improvement interval spans zero. Larger
tails or wider average spacing alone did not provide a strong improvement.

## Method and safeguards

- Tested 4,480 core combinations, 1,536 candle refinements and 972 context
  refinements: **6,988 configurations**. The latter two stages use seeds selected
  on development data only.
- Core dimensions: gap measurement/threshold, fast/slow slope thresholds,
  near-touch tolerance, and penetration limits. Refinements: tail/body sizes,
  current slopes, preceding candles, persistent EMA order, alternative averaging
  windows, directional efficiency, and zero-body eligibility.
- Evidence minimums: 60/120/240 development signals across at least eight days;
  at least 20 validation signals across three days. Within each profile rank
  by percentage; a fourth profile uses a confidence lower bound.
- Choose the highest eligible validation percentage, then score the later
  days without retuning. The selected moderate profile led validation at 79.07%.
- Every examined date had already been used in earlier research. No newly
  untouched future dataset exists in this export. Validate candidates on fresh
  days before considering an entry-rule change.
- Classify only subsequent bars; do not use entry-bar highs/lows as fills.
  Never carry classification across the daily close. Incomplete/gap-corrupt
  days remain excluded. No matching MESZ26 tick replay was available.
- Timestamp timezone/session metadata is absent; the data's daily 14:00–15:00
  break is consistent with the Pacific local-time assumption.

## Reproduce and verify

```bash
python3 tools/check_range_ema24_bounce.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
python3 tools/optimize_ema24_signal_quality.py --verify-csharp
```

Checks passed: 49 production rule checks, display anchoring/duplicate checks,
5,758 indicator/signal integration/parity checks, 7,102 exported-input C# versus
Python comparisons, and 24 Python research-engine/objective boundary tests.

Saved files include source/data fingerprints, exact candidate rules and rule
lock, independent classifications, per-day results, current/new baseline
comparisons, direction/time-of-day breakdowns, full development scans, and
bootstrap intervals. Existing indicator and trading-signal files were preserved.
