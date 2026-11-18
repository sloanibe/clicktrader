# Focused EMA24 slope study

**Steeper EMA24 slope did not produce a reliable, steadily increasing success
rate in this sample.** Raising the indicator's existing average-slope minimum
provided little improvement. Adding a minimum slope at the signal bar itself
showed a better overall percentage, but most of that improvement weakened
on the later dates. A smaller 33° sample is worth recording, without calling
it an established optimum.

All results use the current RangeEMA24Bounce rules, the same 27 clean MESZ26
sessions, six-tick range bars and 06:30 inclusive to 14:00 exclusive chart-time
entries, assumed Pacific local time. Success is **+6 ticks before −12 ticks**
after signal-bar close, with no earlier time/bar horizon. Signals are evaluated
independently. Unresolved at daily close remain separate and in the primary
percentage denominator. No P&L, position-occupancy or RSI/ADX/Stochastic
confirmation is used in this experiment.

## What slope currently means

The source uses a three-bar angle:

```text
angle3[i] = atan2(EMA24[i] - EMA24[i-3], 3 × tick_size) × 180 / pi
```

It averages the current and previous four angle3 readings. For a long,
that five-reading average must be >=20°; for a short, it must be <=−20°.
This is an average of angles, not the single current reading or the angle
of an average price change.

These are **tick-scaled angles per bar**, not literal screen angles. Screen
zoom changes the apparent slope. For a single three-bar angle, 30° corresponds
to about 0.577 tick/bar; 45° corresponds to one tick/bar.

Every other entry condition remains fixed: EMA8/24 order, recent EMA8 slope
>=18° in direction, original dynamic two/three-tick average gap, one-tick
near-touch allowance, strict directional close/body and no EMA50.

## Raising the existing average-slope minimum

| Minimum five-reading average | Successful / all signals | Success | Signals/day | Later six-day success |
|---|---:|---:|---:|---:|
| Current 20° | 1,224/1,768 | **69.23%** | **65.48** | 69.57% |
| 25° | 952/1,367 | 69.64% | 50.63 | 69.56% |
| 27°, chronological average-only choice | 835/1,195 | 69.87% | 44.26 | 69.37% |
| 30° | 644/929 | 69.32% | 34.41 | 69.21% |
| 35° | 359/522 | 68.77% | 19.33 | 67.20% |
| 40° | 159/226 | 70.35% | 8.37 | 70.00% |
| 45° | 47/67 | 70.15% | 2.48 | 63.33% |

Simply raising the original threshold from 20° to 30° roughly halves
opportunities without materially increasing percentage. Disjoint baseline
angle bins are also not monotonic: [25°,30°) scored 70.32%, [30°,35°)
70.02%, [35°,40°) 67.57%, and [40°,45°) 70.44%.

The average-only 27° choice improved the observed full percentage by only
0.65 points. Its paired day-bootstrap difference interval is −0.84 to +2.40
points, with no later improvement. Raising the average alone is not supported
as a useful upgrade on this evidence.

## Requiring more slope at the bounce itself

These rows **retain the original average >=20° rule** and add a minimum for
the current three-bar EMA24 angle. Conditions mirror for shorts.

| Additional current three-bar minimum | Successful / all signals | Success | Signals/day | Later six-day success |
|---|---:|---:|---:|---:|
| None, current baseline | 1,224/1,768 | 69.23% | 65.48 | 464/667 = 69.57% |
| 25° | 355/488 | 72.75% | 18.07 | 130/186 = 69.89% |
| **27°, chronological choice** | **236/321** | **73.52%** | **11.89** | **82/117 = 70.09%** |
| 30° | 127/171 | 74.27% | 6.33 | 45/65 = 69.23% |
| 33°, small retrospective highlight | 40/53 | 75.47% | 1.96 | 16/21 = 76.19% |
| 35° | 17/23 | 73.91% | 0.85 | 6/8 = 75.00% |

The 27° rule means:

- Keep all original EMA24 bounce rules, including the average20° minimum.
- Long: current angle3 >=27°; short: current angle3 <=−27°.
- Equivalently, EMA24 moves about 1.53 ticks over the last three completed
  bars in the trade direction. It does not require every intermediate value
  to rise/fall monotonically.

This changes the observed aggregate from 69.23% to 73.52%, a 4.29-point
increase, while retaining about 18% of baseline entries. It has 84 failures
and one unresolved daily close. Longs scored 132/175 = 75.43%, shorts
104/146 = 71.23%.

| Period | Baseline | Average20° plus current27° |
|---|---:|---:|
| Earlier 16 development sessions | 534/773 = 69.08% | 105/143 = 73.43% |
| Next five validation sessions | 226/328 = 68.90% | 49/61 = 80.33% |
| Later six check sessions | 464/667 = 69.57% | 82/117 = 70.09% |

The benefit falls to just 0.52 point later. The paired day-bootstrap
improvement interval is **−0.39 to +9.04 points** overall and −5.57 to +10.34
later. These intervals include no improvement and do not correct for selection
or earlier data reuse.

## The smaller 33° observation

Current33° plus the existing average20° condition scored:

- Development: 18/24 = 75.00%.
- Validation: 6/8 = 75.00%.
- Later: 16/21 = 76.19%.
- All days: 40/53 = 75.47%, 13 failures, no unresolved outcomes.

This was identified after inspecting the fixed one-degree curve. It is a
**retrospective small-sample highlight, not the chronological winner**.
Development24/validation8 fell below the predefined 60/20 selection minimums.
The standalone descriptive Wilson interval is roughly 62.4%–85.1%; the later
21-entry interval is wider. There is insufficient evidence to promise a
75% ongoing rate or to declare 33° optimal. Its exact entries are nevertheless
saved as `current3_fixed_33` for review and a possible fixed future test.

## Other slope measurements

The study tested 544 distinct slope rules:

- Existing five-angle-average minimum, 0°–75° in one-degree steps.
- Additional current three-bar minimum, same range and steps.
- Additional current one-bar minimum, same range and steps.
- Sustained minimum: each of the last five three-bar angles must exceed a
  specified minimum, same range and steps.
- Joint average/current-three-bar minima, 0°–75° in five-degree steps.

The one-bar family chose the unchanged baseline; it provided no useful
selection-period improvement. Requiring every recent three-bar slope >=28°
scored 132/178 = 74.16% overall but only 47/73 = 64.38% later.

The joint/global selection chose average >=30° and current-three-bar >=25°:
279/381 = 73.23%, 14.11/day, versus 107/154 = 69.48% later. Its later rate
was essentially the baseline's, despite a favorable validation period.

These results support distinguishing current slope from average recent
strength. They do not support the general rule that ever-steeper slope
continually improves bounce quality under the existing entry conditions.

## Selection and verification

The discovery universe contains 2,283 bars passing every current non-slope
entry gate. Only the original slow-slope gate is removed to allow lower
average thresholds. The old diagnostic EMA24 flag is not used as ground truth.
Reinstating average20° reproduces all 1,768 current baseline identities and
1,224 successes.

Each family and the combined pool use earlier16/next5/later6 chronological
partitions. Development profiles rank percentage subject to 60/120/240 or
half-baseline entries on eight active days, plus a Wilson profile. Validation
chooses among these fixed candidates with20 entries on three active days.
Later results do not select thresholds. All dates have been examined before;
the later period is a consistency check, not new untouched holdout.

Verification includes:

- Actual unchanged C# baseline engine versus Python on 7,102 broad candidate
  bars, with zero mismatches.
- A separate C# fixture copies the source in memory and removes only its
  slow-average gate, retaining every other condition. It confirms the entire
  2,283-entry discovery universe and all four slope metrics. Production
  source files are not edited.
- Saved profile memberships, one-degree curve counts and subsequent-bar
  outcome paths are reconciled with the compiled metrics and raw source bars.
- All 92 EMA-related Python tests pass, including angle units, reflected
  long/short conditions, causal windows, inclusive thresholds, and a baseline
  scored only on matching entries inside a wider discovery universe.

Saved [generated report](../analysis_output/ema24_slopes_2026_11_11/report.md),
[summary](../analysis_output/ema24_slopes_2026_11_11/summary.csv),
[all one-degree curves](../analysis_output/ema24_slopes_2026_11_11/threshold_curves.csv),
[disjoint angle bins](../analysis_output/ema24_slopes_2026_11_11/angle_bins.csv),
[exact entries](../analysis_output/ema24_slopes_2026_11_11/signals.csv),
[selection lock](../analysis_output/ema24_slopes_2026_11_11/selection_lock.json),
[manifest and uncertainty](../analysis_output/ema24_slopes_2026_11_11/manifest.json),
and [verification](../analysis_output/ema24_slopes_2026_11_11/verification.json).
Feature values, development scan, daily and direction records are alongside.

```bash
python3 tools/study_ema24_slopes.py
python3 tools/check_ema24_slope_study.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

Keep production unchanged. If testing slope further on new sessions, retain
the baseline and freeze current27° as the primary comparison; record current33°
as a separate smaller-sample hypothesis. The available sample does not
establish a stable optimal slope.
