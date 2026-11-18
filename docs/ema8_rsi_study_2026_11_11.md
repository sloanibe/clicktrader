# RSI confirmation for current RangeEMA8Bounce

RSI was incorporated into the **internal signal-quality simulation** and tested
as an additional confirmation. No RSI condition has been applied to the chart
indicator or live trading source.

The [generated report](../analysis_output/ema8_rsi_2026_11_11/report.md),
[manifest](../analysis_output/ema8_rsi_2026_11_11/manifest.json), and
[rule lock](../analysis_output/ema8_rsi_2026_11_11/selection_lock.json) record the
full experiment, exact rules, results, hashes and limitations.

## Baseline and RSI calculation

- Current loosened EMA8 baseline, four-tick minimum EMA8/EMA24 gap, no minimum
  tail or preceding-candle pattern, no EMA50 criterion. All other filters fixed.
- Same 27 clean MESZ26 days and exclusions; entries 06:30–14:00 chart timestamps
  assumed Pacific local time. Overnight closes supply indicator history only.
- Independent entries: +6 ticks before −12 ticks is success. Actual profit-taking
  and position occupancy are not modeled. Unresolved-at-close cases remain in
  the denominator; no profit or cost statistic ranks candidates.
- Baseline 1,114/1,531 = **72.76%**, 56.70 opportunities/day.
- Close-based Wilder RSI lengths **5, 7, 9, 14, 21 and 28**. Seed smoothed gains
  and losses with the mean of the first N changes; subsequent coefficient 1/N.
  RSI is 100 times average gain divided by average gain plus average loss.
- Flat gain/loss state is 50, all gains 100, all losses zero. Comparisons use
  1e-10 RSI-point tolerance so floating-point noise cannot create momentum.
- Long confirmation uses raw RSI; short uses `100−RSI`, mirroring every
  threshold and directional-momentum rule without an implicit long bias.
- The installed MultiCharts RSI study was inspected: close-based, length14,
  display levels 70/30. Its underlying native Function.RSI was not executed
  point-for-point. Research formula and initial conditions are explicit.

Calculation reference: [Fidelity's description of Wilder RSI smoothing](https://www.fidelity.com/bin-public/060_www_fidelity_com/documents/learning-center/trading-with-momentum-transcript.pdf).
The source record includes the installed study's path/hash. Continuous RSI
uses only closes available at each signal; it does not reset every night.
Every entry has at least 1,087 bars since a visibly oversized price bar/internal
data hole or dataset start, well beyond the study's 280-bar global warmup.

## Results

| Confirmation | Successes / signals | Overall success | Opportunities/day | Latest six-day success |
|---|---:|---:|---:|---:|
| No RSI filter — current | 1,114/1,531 | **72.76%** | **56.70** | **69.65%** |
| RSI7 ≥60 long / ≤40 short | 919/1,247 | 73.70% | 46.19 | 70.36% |
| RSI14 above/below its three-bar RSI mean | 451/586 | 76.96% | 21.70 | 73.61% |
| RSI7 level confirmation + three-bar RSI mean | 310/386 | **80.31%** | **14.30** | **77.08%** |
| RSI28 three-bar momentum + three-bar RSI mean | 126/150 | **84.00%** | **5.56** | **75.93%** |

Rows are independent additional filters on the same baseline. They are not
disjoint signal families and must not be added together as extra opportunities.

## Practical candidate: RSI7 level and mean confirmation

Keep all current EMA8 rules, then require:

- **Long:** close-based RSI(7) ≥60 and RSI(7) strictly above its current three-bar
  simple average.
- **Short:** RSI(7) ≤40 and strictly below its current three-bar simple average.

The average includes the current closed bar and the two preceding values. No
separate three-bar RSI net-change condition is required for this profile.

| Period | Current baseline | RSI7 candidate |
|---|---:|---:|
| Earlier 16 development days | 518/686 = 75.51% | 134/163 = 82.21% |
| Five validation days | 215/298 = 72.15% | 65/79 = 82.28% |
| Later six check days | 381/547 = 69.65% | 111/144 = 77.08% |

The candidate leaves 73 failures and three unresolved cases among 386 total
signals. Observed percentage improves in all three segments. The all-days
paired day-bootstrap improvement interval is +4.11 to +11.12 percentage points;
later-only is +0.99 to +12.70. These intervals are exploratory, not a correction
for the full 10,284-rule search or previous use of these dates.

This is a useful **fresh-data/paper-test candidate**, rather than a validated
live improvement. It retains approximately one quarter of current opportunities.

## More selective candidate: RSI28 recovery momentum

Keep current EMA8 rules, then:

- **Long:** RSI(28) now is strictly above RSI(28) three bars ago and above its
  current three-bar simple average.
- **Short:** RSI(28) now is strictly below its value three bars ago and below
  the current three-bar simple average.

There is no extra 50/60/70 level threshold in this selected rule. The JSON's
dip_bars/dip_level defaults are inactive because its family is `level`, not
`dip_reclaim`.

This was the fixed shortlist's validation-percentage winner: 55/62 = 88.71%
in development, 30/34 = 88.24% in validation, and 41/54 = 75.93% later.
Full sample is 126/150 = 84%, with 24 failures and no unresolved cases.
Its reduced opportunity count and declining later percentage must stay visible.
The all-days improvement interval is +7.08 to +15.79 points; later-only is
+0.03 to +17.04. Neither interval makes 84% a reliable forecast.

## Other observations

- RSI14 ≥50 long / ≤50 short did not remove any current signals. Even ≥55
  long / ≤45 short kept all 1,531. Those common trend levels added no confirmation
  beyond existing EMA conditions in this dataset.
- RSI14 ≥65 long / ≤35 short scored 75.46%, with 379 signals. At ≥70/≤30 it
  scored 81.48%, with only 81 signals. Stronger RSI levels can be selective.
- Avoiding high aligned RSI did not help: RSI14 restricted to aligned 50–70
  scored 72.28%, versus the 72.76% baseline. A blanket overbought/oversold veto
  can discard favorable trend-continuation entries.
- One-bar rising RSI14 alone scored 72.69%, essentially unchanged. RSI14 above
  its three-bar average was more useful than that simple one-bar direction test.
- The standard RSI14 recent-dip-below45/reclaim50 and same-bar cross50 presets
  produced no entries within the current EMA8 population. These are strong
  existing-trend signals, not a generic oversold-reversal universe.

## Search procedure and safeguards

Searched **10,284 RSI rules** on the original 16 earlier development days.
Families cover RSI level bands, directional momentum over 1/3/5 bars, 3/5-bar
RSI mean confirmation, recent dips followed by reclaim, threshold crossback,
and RSI turns. Level and momentum comparisons mirror shorts.

Percentage profiles required at least 60 or 120 development signals across
eight days. Other profiles retained at least half or three quarters of the
baseline development count; an evidence-weighted profile used a confidence
lower bound. The shortlist was frozen, then selected by validation percentage
with at least 20 signals across three validation days. Later data did not alter
the selected RSI28 rule. RSI7 is a predeclared moderate-evidence profile, not
a new model fitted to the later outcomes.

All dates were examined previously in the other EMA studies. There is no new
untouched holdout; many tested combinations can look good by chance. RSI and
EMA measures are correlated price-derived features. Fresh sessions and native
RSI-value checks should precede an implementation decision.

## Reproduce and verify

```bash
python3 tools/study_ema8_rsi.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

Fifty-seven tests passed. RSI math was checked against a known 14-period
example (70.464135...), rising/falling/flat cases, prefix causality, price-scale
invariance, long/short symmetry and crossing/dip/momentum boundaries. An
independent smoothed net/absolute-change formula matched every computed RSI
point across all six lengths to within 4.3e-14.

Saved evidence includes all development candidates, exact rule lock, standard
comparisons, RSI-value bins, feature history at each signal, daily results and
profile classifications. The current EMA8 indicator source hash still matches
its prior compiled verification; this experiment did not change it.
