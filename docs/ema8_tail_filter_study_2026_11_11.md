# Minimum rejection-tail filters — current broadened EMA8 detector

**Recommendation: retain no minimum-tail filter.** Requiring a minimum of two,
three or four ticks reduced the observed success percentage. No tested threshold
provided a statistically convincing improvement after day clustering and the
six-comparison adjustment. No indicator code was changed.

This uses the current [preceding-pattern relaxation](range_ema8_bounce.md),
not the older strict two-trend/two-countertrend baseline. All other conditions
remain exactly as currently implemented and C#-verified.

## Definition and scope

- Long rejection tail: `min(open, close) - low`.
- Short rejection tail: `high - max(open, close)`.
- Divide by MES tick size 0.25 to get ticks; exclude the candle body.
- Minimums are inclusive: two ticks means at least two, not exactly two.
- Six-tick/1.5-point MESZ26 bars; 06:30–14:00 chart timestamps assumed Pacific
  local time; same 27 clean sessions and source-quality exclusions as before.
- Classify every signal independently: +6 ticks before −12 ticks is success.
  These are classification levels, not actual profit-taking exits. Unresolved
  cases at session close are reported separately and remain in the denominator.
- No slope, gap, penetration, candle-pattern, direction or time-window changes.
- All dates have been examined previously; no fresh untouched holdout exists.

## Results

| Minimum rejection tail | Successes / signals | Success % | Signals/day | Later six-day success % |
|---|---:|---:|---:|---:|
| No minimum | 1,114/1,531 | **72.76%** | 56.70 | 69.65% |
| ≥1 tick | 870/1,212 | 71.78% | 44.89 | 69.68% |
| ≥2 ticks | 625/871 | 71.76% | 32.26 | 67.79% |
| ≥3 ticks | 384/551 | 69.69% | 20.41 | 66.13% |
| ≥4 ticks | 201/292 | 68.84% | 10.81 | 65.88% |
| ≥5 ticks | 75/102 | 73.53% | 3.78 | 70.59% |
| ≥6 ticks | 11/13 | 84.62% | 0.48 | 100% (3/3) |

The five-tick threshold improved aggregate percentage by only 0.77 points,
with wide uncertainty. The six-tick group contains only 13 signals, with only
three later observations. On six-tick bars a six-tick rejection tail means a
zero-body candle; the current indicator allows these, so they were retained
rather than silently changing that criterion.

Zero-tail candles alone had **244/319 = 76.49%** success. Thus even a one-tick
minimum discards a comparatively strong observed group. On these fixed-range
bars, larger tails generally leave smaller bodies; their existence does not
automatically indicate a higher-quality continuation entry.

## Uncertainty

Paired resampling of whole days preserves the nested filter/baseline comparison
and some within-day correlation. Used 20,000 bootstrap resamples per reporting
period. Intervals measure retained-minus-current success in percentage points.

| Minimum tail | Observed change | Pointwise 95% interval | Approximate six-comparison adjusted interval |
|---|---:|---:|---:|
| ≥1 | −0.98 | −2.10 to +0.10 | −2.51 to +0.48 |
| ≥2 | −1.01 | −2.65 to +0.68 | −3.20 to +1.25 |
| ≥3 | −3.07 | −5.75 to −0.39 | −6.73 to +0.67 |
| ≥4 | −3.93 | −8.40 to +0.70 | −9.85 to +2.46 |
| ≥5 | +0.77 | −7.04 to +7.04 | −10.16 to +9.05 |
| ≥6 | +11.85 | −11.46 to +27.69 | −21.32 to +28.99 |

Every comparison-adjusted interval includes zero. The adjustment uses
Bonferroni bootstrap quantiles for the six nonzero thresholds and is exploratory;
it does not account for every prior use of the dataset. Do not interpret the
13-signal subgroup's raw percentage as a reliable edge.

The predeclared development/validation selection retained threshold zero: no
minimum. Evidence thresholds were 60 development signals across eight days,
then 20 validation signals across three days with an improved percentage.
No later results retuned this decision.

## Saved evidence and reproduction

The [full report](../analysis_output/ema8_tail_filters_2026_11_11/report.md) and
[manifest](../analysis_output/ema8_tail_filters_2026_11_11/manifest.json) include
the current indicator hash, dataset hash, selection record, bootstrap intervals,
all periods, daily results, and exact-tail buckets. The signal ledger contains
all 1,531 current entries and their independently measured rejection tails.

```bash
python3 tools/test_ema8_tail_filters.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

Baseline reconstructed exactly: 1,531 current signals, 1,114 successes.
Directional tails were recomputed directly from original OHLC and matched the
research features; every size was tick aligned. Twenty-nine Python checks
passed, including long/short wick definitions, exclusion of candle bodies,
zero-body full tails, and inclusive minimum-threshold behavior.
