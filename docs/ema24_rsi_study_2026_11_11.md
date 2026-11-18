# RSI confirmation on the current 24 EMA bounce

Completed the same RSI confirmation study as for EMA8, keeping the **current
RangeEMA24Bounce entry rules** unchanged. RSI was added only to the internal
simulation; no indicator or live trading code was modified.

The [full generated report](../analysis_output/ema24_rsi_2026_11_11/report.md),
[manifest](../analysis_output/ema24_rsi_2026_11_11/manifest.json), and
[rule lock](../analysis_output/ema24_rsi_2026_11_11/selection_lock.json) contain
all tested families, fixed comparisons, chronological results and source hashes.

## Scope and baseline

- Same 27 clean MESZ26 sessions, six-tick bars and source-quality exclusions.
- Full 06:30–14:00 chart timestamps assumed Pacific local time; overnight
  closes supply RSI history but are not simulated entries.
- Independent signal success remains +6 ticks before −12 ticks after the
  signal-bar close. Actual profit-taking exits and position occupancy are
  not modeled. Unresolved-at-close cases remain in the denominator.
- Current EMA24 baseline reconstructed from `RangeEMA24Bounce.cs`, not the
  diagnostic's older `Ema24Bounce` flag or a previously optimized entry model.
- Source hash matches the prior C#-verified engine; exact 1,768 baseline bar and
  direction identities were reproduced. Baseline 1,224/1,768 = **69.23%**,
  **65.48 opportunities/day**.
- RSI math, periods, candidate grid, tolerances and selection policy are shared
  with the [EMA8 RSI study](ema8_rsi_study_2026_11_11.md): close-based Wilder RSI,
  lengths 5/7/9/14/21/28, 10,284 candidate filters, mirrored short rules.
- No price or EMA input after the signal is used in RSI features. Minimum
  available history is 1,070 bars since a visibly corrupt source bar/start,
  comfortably exceeding the 280-bar warmup requirement.

The existing EMA24 slope, dynamic two/three-tick average gap, one-tick near
touch and strict directional body/close requirements were not optimized here.
Only RSI confirmation changes.

## Results

| RSI confirmation | Successes/signals | Overall success | Signals/day | Later six-day success |
|---|---:|---:|---:|---:|
| None — current baseline | 1,224/1,768 | **69.23%** | **65.48** | **69.57%** |
| RSI5 five-bar recovery momentum only | 218/292 | **74.66%** | **10.81** | **75.96%** |
| RSI5 recovery + directional level cap | 214/284 | **75.35%** | **10.52** | **75.25%** |
| RSI14 five-bar recovery momentum | 205/282 | 72.70% | 10.44 | 76.47% |
| Transferred EMA8 RSI7 level + RSI mean rule | 42/56 | 75.00% | 2.07 | 88.46% (23/26) |
| Transferred EMA8 RSI28 recovery + RSI mean rule | 215/316 | 68.04% | 11.70 | 69.42% |

These populations overlap and must not be added together as extra opportunities.
The transferred RSI7 rule was only 14/21 = 66.67% in development and 5/9 =
55.56% in validation; its favorable later 23/26 result does not establish that
it transfers reliably to EMA24. The original EMA8 RSI28 rule did not improve
the current EMA24 baseline.

## Primary finding: five-bar RSI recovery

For every otherwise-valid current EMA24 signal:

- **Long:** close-based RSI(5) at the signal close is **higher than RSI(5)
  five bars earlier**.
- **Short:** RSI(5) is **lower than five bars earlier**.

This is net change across five bars, not a requirement that all five
intermediate RSI changes move in the trade direction. It does not impose an
RSI 50/60/70 threshold or an RSI moving-average condition.

| Period | Baseline | RSI5 recovery only | RSI5 recovery + cap |
|---|---:|---:|---:|
| Development, 16 days | 534/773 = 69.08% | 101/133 = 75.94% | 100/130 = 76.92% |
| Validation, five days | 226/328 = 68.90% | 38/55 = 69.09% | 38/53 = 71.70% |
| Later check, six days | 464/667 = 69.57% | 79/104 = 75.96% | 76/101 = 75.25% |

The momentum-only confirmation improves the observed aggregate by 5.43
percentage points, while retaining about 16.5% of baseline opportunities.
The improvement was negligible in validation, so fresh-data confirmation is
important even though development and later percentages were favorable.

## Validation-selected rule: add a level cap

The fixed search procedure selected the moderate-evidence profile:

- **Long:** RSI(5) now > RSI(5) five bars ago **and RSI(5) ≤65**.
- **Short:** RSI(5) now < RSI(5) five bars ago **and RSI(5) ≥35**.

No extra midline condition is imposed. In the rule JSON, family `level` means
dip_bars/dip_level defaults are inactive; mean_bars=0 means no RSI mean filter.

The cap alone was nearly neutral: 1,211/1,750 = 69.20%, versus baseline 69.23%.
Adding it to the recovery rule excluded eight signals, four successes and four
failures, raising the full-sample percentage by 0.69 points. On later days it
removed three successes, reducing percentage relative to momentum alone.
Most of the evidence therefore points to **recovery momentum**, not the cap.

The selected combined rule was 214/284 = 75.35%, with 66 failures and four
unresolved cases. Paired day-bootstrap intervals for its percentage improvement
were +2.56 to +9.21 points overall and +0.49 to +8.72 later. These are exploratory
and do not correct for the entire 10,284-rule search or previous data use.

## Other RSI observations

- RSI14 ≥50 for longs / ≤50 for shorts retained 1,767 of 1,768 signals and did
  not improve percentage. The existing EMA context already supplies that
  confirmation for almost all signals in this dataset.
- Strong RSI14 thresholds ≥60 for longs / ≤40 for shorts produced **zero**
  qualifying EMA24 signals, unlike the EMA8 population.
- RSI14 above/below its own three-bar RSI average scored 67.74%, below baseline.
  One-bar or three-bar RSI14 directional momentum alone also failed to help.
- RSI14 five-bar recovery momentum did better: 72.70% overall, with 282 signals.
- The highest-development-percentage RSI7 dip/reclaim candidate weakened from
  82.93% in development to 58.33% in validation and was not selected. Reporting
  that failure avoids treating every fitted high percentage as useful.

## Method and recommendation

Fit the shared candidate grid only on the original 16 earlier development
days. Percentage profiles used 60/120 signals across at least eight days;
frequency profiles retained half or three quarters of development opportunities;
an evidence profile used a confidence lower bound. Freeze the shortlist, choose
highest validation percentage with at least 20 signals across three days, then
score later dates without changing the chosen rule.

All these dates had been examined in prior EMA research. They are reused
chronological checks, not a new untouched holdout. RSI and EMA are correlated
price-derived measurements, and many filters can look favorable by chance.

The practical fresh-data comparison should include **RSI5 five-bar recovery
alone** and the **selected cap version** alongside the unchanged baseline.
The simpler momentum rule retains slightly more observations and performed
slightly better later; the extra cap has not established a consistent benefit.
No RSI filter has been applied to the chart yet.

## Reproduce and verify

```bash
python3 tools/study_ema8_rsi.py --bounce 24
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

The shared runner now accepts `--bounce 8` or `--bounce 24`, preserving the
original EMA8 mode. A separate temporary EMA8 rerun reproduced all previously
saved EMA8 profile totals and rates after the refactor.

Fifty-seven Python tests passed. The six RSI series match an independent
smoothed-net/absolute-change formulation within 4.3e-14. Tests cover a known
Wilder example, prefix causality, scale invariance, mirrored shorts and strict
momentum/crossing boundaries. Installed native RSI defaults were inspected;
point-for-point execution parity with native Function.RSI remains unverified.

Saved outputs include per-period and per-day results, fixed comparisons,
RSI-value bins, full development scan, rule lock, RSI features and exact
profile classifications. The current indicator source hash remains unchanged.
