# Focused EMA8/EMA24 slope and candle-body penetration study

User-requested research on three factors, varied independently and jointly:
the slope of EMA8, the slope of EMA24, and the percentage of a signal candle's
body extending through EMA8. No indicator entry or exit code changed.

The [full report](../analysis_output/ema8_slopes_body_2026_11_11/report.md),
[manifest](../analysis_output/ema8_slopes_body_2026_11_11/manifest.json), and
[independent-factor results](../analysis_output/ema8_slopes_body_2026_11_11/independent_axes.csv)
are the detailed record. Other artifacts include joint models, exact body
geometry, conditional tests, daily results and signal classifications.

## Frozen baseline and definitions

- Current loosened `RangeEMA8Bounce`: no fixed preceding pattern, no minimum
  tail, no 50 EMA entry criterion. Baseline 1,114/1,531 = **72.76%**, 56.70/day.
- Same MESZ26 six-tick bars, 27 clean days, 06:30–14:00 chart timestamps assumed
  Pacific local time. Same incomplete/gap-corrupt-day exclusions.
- Success/failure remains **+6/−12 ticks**. The earlier smaller-failure-distance
  study did not change that baseline. Barriers classify independent entries;
  actual profit-taking and position occupancy are not modeled.
- Current slope is the directional three-bar angle at signal close:
  `atan2(EMA[0]-EMA[3],3*tickSize)`. Short directions reverse the sign. These
  tick-normalized degrees are not literal screen angles under arbitrary zoom.
- Best recent slope is the maximum directional three-bar reading in the last
  seven readings. The current indicator requires both recent best slopes ≥39°;
  its current slopes can be smaller. The study tests both meanings independently.
- Other gates stay fixed: current four-tick/half-range 8/24 spacing, actual EMA8
  contact, original penetration cap/rounding, trend-side close and matching/zero
  body, and a new extreme at least one tick beyond both preceding bars.

## Body percentage has two meanings

For a long candle with open below EMA8 and close above it:

1. **Adverse/pullback-side body fraction:** portion below EMA8 divided by
   `abs(close-open)`.
2. **Trend/recovered body fraction:** portion above EMA8 divided by the same
   body size. Shorts reverse above/below.

Example: a four-tick long body with one tick below EMA8 and three ticks above
has 25% adverse fraction and 75% recovered fraction. These are body percentages,
not wick penetration and not percentages of the full six-tick range bar.

A body entirely above EMA8 can have 100% recovered fraction even though only
its wick touched the EMA. Therefore strict **body crossing** is tested separately:
body low < EMA8 < body high. The baseline has 969 strict body crossings, 549
positive bodies entirely on the trend side, and 13 zero-body candles. Body
percentages are undefined for dojis; body-percentage filters exclude those
13 rather than assigning them an arbitrary 0% or 100%.

Both interpretations were tested; the optional clarification about which side
the user intended was not required to compute the two explicit measurements.

## Findings: current slopes independently

These rows add only the named current-slope condition to the baseline; the
other EMA's original recent-best requirement remains.

| Additional current slope | Signals | Success % | Signals/day | Later six-day % |
|---|---:|---:|---:|---:|
| None | 1,531 | 72.76% | 56.70 | 69.65% |
| EMA8 ≥20° | 1,312 | 72.64% | 48.59 | 69.70% |
| EMA8 ≥39° | 937 | 71.82% | 34.70 | 68.62% |
| EMA8 ≥50° | 581 | 71.08% | 21.52 | 67.54% |
| EMA8 ≥60° | 196 | 67.35% | 7.26 | 58.93% |
| EMA24 ≥50° | 469 | 74.41% | 17.37 | 69.86% |
| EMA24 ≥60° | 63 | **88.89%** | 2.33 | **88.89%** |

Raising current EMA8 steepness alone did not improve the aggregate percentage.
Steep current EMA24 slopes were more promising in this sample. The ≥60° group
contains 56/63 successes across 20 active days: 31/33 in development, 9/12 in
validation and 16/18 later. It is a small, highly selective subgroup, below the
automatic-selection sample minimums. It should not be marketed as an 89% system.

The exploratory paired day-bootstrap percentage improvement interval for this
EMA24 subgroup is +8.49 to +23.90 points over all days, and +3.12 to +33.91 on
later days. These are unadjusted for all tested rules and repeated data use;
the estimates need fresh-data confirmation.

Raising **best recent** EMA8 slope from 39° to 60° had only a small aggregate
change: 73.12%, 1,224 signals. Raising best recent EMA24 to 60° gave 76.36%,
330 signals, but only 71.30% later. Current and best-recent slopes should not
be confused when interpreting a chart.

## Findings: body crossing/recovery

Requiring larger **adverse-side** body fractions did little: ≥25% scored
72.63% and ≥50% scored 72.73%. These compare with baseline 72.76%.

Requiring actual body crossing, then measuring how much finishes on the trend
side, produced a more useful progression:

| Crossed-body recovery condition | Successes/signals | Success % | Signals/day | Later six-day % |
|---|---:|---:|---:|---:|
| At least 25% recovered | 704/953 | 73.87% | 35.30 | 71.71% |
| At least 50% recovered | 484/650 | 74.46% | 24.07 | 73.14% |
| At least 75% recovered | 233/304 | **76.64%** | 11.26 | **75.44%** |
| 75% recovered, current EMA8 ≥39° | 216/280 | **77.14%** | 10.37 | **76.47%** |
| 75% recovered, current EMA8 ≥50° | 76/99 | 76.77% | 3.67 | 82.35% (28/34) |

The 75%-recovered plus EMA8≥39° rule was 96/122 = 78.69% in development,
42/56 = 75% in validation and 78/102 = 76.47% later, each above that period's
baseline. It remains exploratory: all-days improvement interval is −0.87 to
+10.07 points, spanning zero. The latest 82.35% for the still stricter 50° row
uses only 34 signals and is not a reason to select that row after the event.

Adding the 39° fast-slope condition **after** the 75%-body-recovery filter
improves aggregate percentage by just 0.50 points. Its incremental interval is
−1.08 to +1.92 points, so evidence for the extra slope gate is weak. The body
crossing/recovery definition accounts for more of the observed improvement.

## Joint search and opportunity tradeoff

Searched 2,940 combinations of independent current/best EMA slope thresholds
and body-fraction conditions. With both original slope requirements removed,
only 1,657 entries pass the remaining current gates, compared with 1,531 now.
That limits the extra opportunities available by changing slopes alone.

Development profiles targeted maximum percentage with evidence minimums,
baseline-frequency retention, or expanded frequency without reducing the
development percentage. A fixed shortlist was checked on validation, then
later days. The automatic shortlist retained the baseline: its highest
development-percentage models did not beat baseline validation percentage.
The direct user-hypothesis comparisons above are separate descriptive checks,
not replacements declared prospectively validated after observing later data.

No reliable improvement in both current frequency and percentage emerged.
The body-recovery candidate raises the observed percentage while filtering
out about 82% of current signals. The steep-EMA24 subgroup is even smaller.

## Research recommendation

The useful next comparisons on fresh days are:

- Actual body crossing with ≥75% recovered onto the trade side, first without
  an extra fast-slope gate; compare the ≥39° current-fast version alongside it.
- A separately tracked steep-current-EMA24 group (≥60°), with its limited
  sample count always visible.

This does not justify simply demanding a steeper EMA8 or more body below the
EMA on long entries. Body-side definitions and current-versus-recent slopes
materially change the interpretation. No new signal filters were implemented.

## Reproduce and verify

```bash
python3 tools/study_ema8_slopes_body.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

Forty-four tests passed, including body-versus-full-range denominators,
long/short symmetry, wick-only touches, true body crossings, doji handling and
independently varied slopes. Baseline identities match the already compiled
production replay; current source/data hashes are stored in the manifest.
