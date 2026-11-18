# EMA8 bounce: varying separation between EMA8 and EMA24

Focused study on the **current broadened** `RangeEMA8Bounce`, varying only
current EMA8/EMA24 separation. All other entry conditions remain unchanged.
No indicator, diagnostic or exit rules were modified.

The [generated report](../analysis_output/ema8_separation_2026_11_11/report.md),
[manifest](../analysis_output/ema8_separation_2026_11_11/manifest.json), and
[minimum-gap table](../analysis_output/ema8_separation_2026_11_11/minimum_gaps.csv)
contain the full record. Historical separation results using the older strict
preceding pattern are not this baseline and should not be substituted here.

## Definition and controls

- Absolute distance between EMA8 and EMA24 **at the signal bar's close**.
  Preserve long EMA8 > EMA24 and short EMA8 < EMA24. This is not an average gap.
- Values in ticks; each MES tick is 0.25 price points.
- Retain the separate half-range gap floor. On six-tick bars this is three
  ticks, so a smaller fixed input cannot reduce the effective minimum below
  three without changing another requirement.
- Baseline fixed minimum: four ticks/one price point. Same loosened pattern,
  best recent slopes ≥39° on both EMAs, actual EMA8 contact, original depth
  rounding/cap, trend-side close/body and one-tick fresh-extreme requirement.
- Full 06:30–14:00 chart timestamps assumed Pacific local time; same 27 clean
  MESZ26 sessions and source-quality exclusions.
- Independent signal success classification: +6 ticks before −12 ticks. No
  actual profit-taking model, position lock or profit/cost ranking. Unresolved
  cases at session close remain in the denominator.

## Minimum-gap results

| Minimum gap | Price points | Successes/signals | Success % | Signals/day | Later six-day % |
|---|---:|---:|---:|---:|---:|
| 3 ticks | 0.75 | 1,160/1,596 | 72.68% | 59.11 | 69.46% |
| **4 ticks — current** | **1.00** | **1,114/1,531** | **72.76%** | **56.70** | **69.65%** |
| 5 ticks | 1.25 | 1,012/1,388 | 72.91% | 51.41 | 69.61% |
| 6 ticks | 1.50 | 862/1,163 | **74.12%** | **43.07** | **71.86%** |
| 8 ticks | 2.00 | 537/726 | 73.97% | 26.89 | 70.12% |
| 9 ticks | 2.25 | 410/548 | 74.82% | 20.30 | 71.67% |
| 10 ticks | 2.50 | 292/390 | 74.87% | 14.44 | 70.00% |
| 11 ticks | 2.75 | 218/280 | **77.86%** | **10.37** | **72.62%** |
| 12 ticks | 3.00 | 144/182 | **79.12%** | **6.74** | **79.63%** |
| 13 ticks | 3.25 | 95/119 | 79.83% | 4.41 | 83.33% |
| 14 ticks | 3.50 | 64/77 | 83.12% | 2.85 | 84.21% |
| 15 ticks | 3.75 | 46/50 | **92.00%** | **1.85** | **88.89% (8/9)** |
| 16 ticks | 4.00 | 26/28 | 92.86% | 1.04 | 80.00% |
| 18 ticks | 4.50 | 4/5 | 80.00% | 0.19 | 50.00% (1/2) |
| 24 ticks | 6.00 | 0/0 | Not estimable | 0 | Not estimable |

Additional half-tick and integer thresholds appear in the full CSV.

## Practical tradeoffs

- **Six ticks** is the moderate-filter hypothesis: observed percentage rises
  by 1.36 points while retaining about 76% of current opportunities. Validation
  percentage was slightly below baseline, so the improvement was not uniform.
- **Eleven ticks** is the fixed development/validation selection. It scored
  116/140 = 82.86% in development, 41/56 = 73.21% in validation, and 61/84 =
  72.62% on later days. Corresponding baselines were 75.51%, 72.15%, 69.65%.
  Overall improvement is 5.09 points, with roughly 82% fewer opportunities.
- **Twelve ticks** gives a higher full-sample percentage but a smaller sample.
  Validation was 23/33 = 69.70%, below that period's baseline. Do not select it
  using the later 79.63% result and describe that as fresh confirmation.
- **Fifteen ticks** is a highly selective research group: 28/30 = 93.33% in
  development, 10/11 = 90.91% in validation, and 8/9 = 88.89% later. Fifty
  total signals across 20 active days is useful exploratory evidence, but it
  missed the predeclared automatic-selection minimum of 60 development and
  20 validation signals. It is not an established 92% strategy.

The study does not establish a universal best threshold. Six and eleven ticks
are practical fresh-data comparison candidates for different frequency goals;
fifteen ticks is a separate high-selectivity hypothesis. None was implemented.

## Distance bands and uncertainty

Wider is not uniformly better. Non-overlapping bands scored 74.37% at 6–<8
ticks, 72.92% at 8–<10, 71.15% at 10–<12, and 76.62% at 12–<16. The 16–<24
band scored 92.86% but contains only 28 signals. These are descriptive bins.

Paired day-bootstrap intervals resample complete sessions to preserve some
within-day dependence. Twelve thousand resamples per reporting period provide
pointwise intervals and approximate Bonferroni intervals for the 19 alternative
minimum thresholds. They do not account for the band search or every earlier
experiment on this already-used dataset.

- Eleven-tick all-days improvement interval is approximately +0.44 to +8.97
  points under the profile bootstrap; its multiple-minimum adjusted interval
  spans zero (−2.14 to +11.07). Later-day uncertainty also spans zero.
- Twelve-tick adjusted all-days interval spans zero (−0.71 to +13.33).
- Fifteen-tick adjusted all-days interval is +8.13 to +28.79 points. Its later
  segment has only nine signals and an adjusted interval spanning zero.
- Very sparse groups can give unstable or misleadingly narrow bootstrap
  intervals, especially if their resampled development labels are all wins.

The large-gap association is promising, but fresh sessions are needed before
claiming future performance. All dates were examined in previous research.

## Reproduce and verify

```bash
python3 tools/study_ema8_separation.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

The run checks 20 minimum thresholds and 36 bounded ranges. Profile fitting
uses only the original 16 development days and five validation days; later
checks do not retune the fixed rule lock. The data already had broader prior
research exposure, so those later checks are not a newly untouched holdout.

The current indicator hash matches its compiled, C#-verified broadened source.
The baseline reproduces 1,531 signals and 1,114 successes. Forty-nine Python
checks passed, including minimum/floor behavior, inclusive lower and exclusive
upper boundaries, fractional EMA distances and use of current rather than
average separation. The saved ledger covers all otherwise eligible entries
with a gap of at least three ticks; any tested threshold can be reconstructed.
