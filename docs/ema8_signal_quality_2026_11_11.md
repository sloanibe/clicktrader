# EMA8 entry-quality study — corrected objective

**Subsequent implementation:** the user authorized removing the fixed preceding
candle pattern. See [the implementation and verification record](range_ema8_bounce.md).
The baseline and candidate numbers in this study preserve the earlier definitions.

The subsequent [full 06:30–14:00 evaluation](ema8_signal_quality_full_day_2026_11_11.md)
is saved separately; the results below cover morning entries only.

This study supersedes the **profit-based ranking and recommendations** in the
earlier November 11 optimization. It does not rewrite those historical results.

The objective is to **maximize the percentage of successful signals**. A
successful signal reaches one full range in the trade direction before moving
two full ranges against it. These barriers classify entry quality; they are
not assumptions about the user's actual profit-taking strategy. Profit, costs,
and winning-signal count do not rank the candidates in this study.

The [full generated report](../analysis_output/ema8_signal_quality_2026_11_11/report.md),
[manifest](../analysis_output/ema8_signal_quality_2026_11_11/manifest.json), and
[exact signal ledger](../analysis_output/ema8_signal_quality_2026_11_11/signals.csv)
are the reproducible research record.

## Evaluation assumptions

- Current MESZ26 export: six-tick/1.5-point bars; +6-tick success, −12-tick failure.
- Entries 06:30 inclusive to 09:00 exclusive in chart timestamps assumed Pacific
  local time. A classification may continue beyond 09:00 until the 14:00 close.
- Only EMA8 and EMA24 affect criteria. The 50 EMA does not enter the search.
- Each signal is evaluated independently, including overlapping opportunities.
  Classification barriers cannot determine actual position occupancy because
  the user's profit-taking strategy has not been modeled.
- Unresolved signals at session close are reported separately. The primary
  success-rate denominator includes all signals; unresolved cases do not
  artificially inflate the rate. There were none in the compared morning sets.
- The original source data, clean-day exclusions, and chronological partitions
  were retained. All these dates have been examined before; there is no newly
  untouched holdout in this study.

The earlier 74.90% morning baseline used a one-position lock until a +6/−12
classification was reached. Counting every current indicator signal gives
**179 successes out of 240 = 74.58%**, versus 179/239 = 74.90% under that lock.
The corresponding independent full-day baseline was 342/469 = 72.92%.

## Search results

Searched 7,680 core combinations and 3,240 candle/context refinements. Search
dimensions included EMA spacing/slopes, penetration, preceding candle pattern,
new extremes, near touches, rejection tails, body size, current EMA slopes and
directional efficiency. No profit or cost statistic is used by the ranking.

Profiles required at least 60, 120 or 240 earlier-development signals across
eight days. Those are evidence thresholds, not activity goals. Within a tier,
the highest success percentage wins; a separate profile uses a confidence
lower bound. A fixed shortlist is compared on validation percentage with at
least 20 signals across three days. Later results do not retune the criteria.

Some complex candidates achieved 85–86% on development days and approximately
81% on validation, but fell to 70–73% on the later six days, below the current
75% independent baseline for that period. The validation-selected model was
72.59% on later days. This does **not** establish a generalizable improvement.

## Practical hypothesis: stronger EMA separation

The simplest promising follow-up preserves the current signal rules and changes
only minimum **8-to-24 EMA separation from four to nine ticks**. Nine ticks is
2.25 MES price points. Longs still require EMA8 above EMA24; shorts reverse it.
Existing candle pattern, EMA slopes, actual touch, recovery, penetration and
fresh-extreme requirements remain.

| Period | Current independent baseline | Baseline with gap ≥9 ticks |
|---|---:|---:|
| Development, 16 days | 83/107 = 77.57% | 35/41 = 85.37% |
| Validation, five days | 18/29 = 62.07% | 8/12 = 66.67% |
| Later check, six days | 78/104 = 75.00% | 32/41 = 78.05% |
| All 27 clean days | 179/240 = 74.58% | 75/94 = 79.79% |

This raises the observed all-days percentage by 5.20 percentage points, while
reducing signal frequency from 8.89 to 3.48/day. The nine-tick filter appears
on 22 of the 27 days. Its small development/validation samples did not meet
the automatic-selection evidence minimums; it is an exploratory single-filter
comparison, not the automatically selected winner.

The paired day-bootstrap interval for its all-days improvement is **−1.75 to
+12.24 percentage points**, spanning zero. Matching tick data and fresh days
are needed before claiming a reliable improvement. No indicator code changed.

Other single-filter observations:

- Cap penetration at two ticks: 54/68 = 79.41% overall and 24/29 = 82.76% later,
  but only 4/8 = 50% in validation. Smaller sample and inconsistent behavior.
- Require both recent EMA slopes ≥50 degrees: 131/172 = 76.16% overall, but
  validation fell below baseline. Not consistently better.
- Minimum one- or two-tick rejection tails alone lowered aggregate success
  percentages to 72.15% and 70.37%. This does not support those blanket filters.

Do not choose the highest later-period percentage and label it validated.
These are candidate conditions for fresh-data/paper comparison. Existing
entry rules remain the comparison baseline.

## Reproduce and verify

```bash
python3 -m unittest discover -s tests -p 'test_*ema8*.py'
python3 tools/optimize_ema8_signal_quality.py
```

Seventeen tests cover classification/execution boundaries and the corrected
objective: a profitable unresolved signal is not a target success; changing
payoff amounts cannot affect quality ranking; overlapping signals remain in
the denominator; more wins cannot outrank a higher percentage; tiny or
single-day perfect subsets cannot pass the evidence thresholds.

Saved artifacts include all development combinations, shortlist and rule lock,
daily percentages, counts, successes/failures, bootstrap comparisons, and the
baseline/nine-tick-gap/selected-candidate signal ledgers. Signal records contain
classification times and reference prices, without simulated profit ranking.
