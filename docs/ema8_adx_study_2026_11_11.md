# ADX and DMI versus RSI on the current EMA8 bounce

**ADX was competitive with RSI28, but did not establish a higher overall
success percentage.** The selected ADX-only filter scored 146/176 = 82.95%
at 6.52 opportunities/day, compared with frozen RSI28 at 126/150 = 84.00%
and 5.56/day. ADX performed better in the later six sessions, but its
comparison with RSI remains uncertain and varies across periods.

The user requested **six-tick success**. All selection and reporting here
use **+6 ticks before −12 ticks** after the signal-bar close, through the
daily session close, without an earlier time/bar limit. Six MES ticks are
1.5 points; twelve ticks are three points. These are independent entry-quality
labels, not a P&L model or a proposed profit-taking strategy.

## Results

Same 27 clean MESZ26 sessions and 06:30 inclusive to 14:00 exclusive entry
window in chart timestamps, assumed Pacific local time. The current relaxed
8/24 EMA bounce is unchanged: no EMA50, preceding color-pattern requirement,
minimum tail or EMA-length tuning. Overnight bars supply indicator history;
they do not supply simulated evening entries. Unresolved daily-close signals
remain separate and in the percentage denominator.

| Confirmation | Successful / all signals | Success | Signals/day | Later six-day success |
|---|---:|---:|---:|---:|
| Current EMA8 bounce, no confirmation | 1,114/1,531 | 72.76% | 56.70 | 381/547 = 69.65% |
| Frozen RSI28 | 126/150 | **84.00%** | 5.56 | 41/54 = 75.93% |
| Frozen RSI7 practical rule | 310/386 | **80.31%** | 14.30 | 111/144 = 77.08% |
| Selected ADX-only filter | 146/176 | **82.95%** | **6.52** | **52/63 = 82.54%** |
| Selected ADX+DMI filter | 236/309 | 76.38% | 11.44 | 68/104 = 65.38% |
| Moderate-sample ADX-only profile | 208/262 | 79.39% | 9.70 | 67/86 = 77.91% |

The selected ADX-only filter has 29 failures and one unresolved close. It
adds 26 entries over RSI28 across all days, an increase of about 17%, while
its observed percentage is 1.05 points lower. These are different signal
populations, not the same trades with different exit rules.

## Selected ADX-only rule

For every otherwise-valid current EMA8 bounce, require:

- **ADX length 9.**
- **ADX now >=40.**
- **ADX now > ADX five bars earlier.**

Apply the same ADX conditions to longs and shorts. ADX measures strength;
the existing EMA bounce supplies direction. Five-bar increase is a net change,
not a requirement that every intervening ADX value increase. No DMI condition,
extra upper limit below 100, or RSI condition is part of this standalone rule.

| Period | Selected ADX | Frozen RSI28 | Frozen RSI7 |
|---|---:|---:|---:|
| Earlier 16 development sessions | 69/79 = 87.34% | 55/62 = 88.71% | 134/163 = 82.21% |
| Next five validation sessions | 25/34 = 73.53% | 30/34 = 88.24% | 65/79 = 82.28% |
| Later six check sessions | 52/63 = 82.54% | 41/54 = 75.93% | 111/144 = 77.08% |

The weaker validation period matters: later strength does not make this a
uniformly superior filter. Its observed improvement over the unconfirmed
baseline is 10.19 percentage points; the exploratory paired day-bootstrap
interval is +4.46 to +15.07 points. Against RSI28, the interval is **−9.69
to +6.61 points** overall and −15.41 to +19.96 later, both spanning zero.
Against RSI7, the overall interval is −4.12 to +8.65 points.

There is also directional asymmetry: ADX longs were 84/94 = 89.36%, while
shorts were 62/82 = 75.61%. This is descriptive; a new long-only rule was not
selected or implemented after seeing those results.

## Does DMI add anything?

Standard **DMI14 direction agreement alone retained every baseline entry**:
1,114/1,531 = 72.76%. Long DI+ > DI− / short DI− > DI+ therefore provided no
additional filtering in this population at that length. Adding this same
direction check to ADX14 >=20 or >=25 also left those filters unchanged.

The separate tuned ADX+DMI search selected:

- Length 7 for ADX/DMI.
- ADX now **below** ADX three bars earlier, without a positive minimum level.
- Long DI+ exceeds DI− by at least 10 DI points; reverse for shorts.

It scored 85.71% in development, 73.85% in validation and 65.38% later;
76.38% overall. That instability does not justify choosing it over the
ADX-only or RSI candidates. The ADX+DMI search tested both strengthening and
weakening trends; the falling-strength condition was learned on the earlier
data, not invented from later results.

Some conventional ADX14 controls:

| Fixed condition | Successes/signals | Success | Signals/day | Later success |
|---|---:|---:|---:|---:|
| ADX14 >=20 | 721/971 | 74.25% | 35.96 | 71.38% |
| ADX14 >=25 | 443/592 | 74.83% | 21.93 | 73.26% |
| ADX14 >=30 | 251/337 | 74.48% | 12.48 | 73.64% |
| ADX14 >=25 and higher than previous bar | 144/182 | 79.12% | 6.74 | 81.97% |

A conventional ADX14 turn-up or DI14 fresh cross with ADX >=20 confirmed no
entries in this baseline. They are reported as zero observations, not a
zero-percent measured success rate.

## Combining RSI and ADX

Only intersections of already-fixed rules were evaluated. There was no joint
RSI/ADX optimization or later threshold fitting.

| Fixed intersection | Successful / all signals | Success | Signals/day | Later result |
|---|---:|---:|---:|---:|
| RSI7 practical rule AND selected ADX9 rule | 35/38 | **92.11%** | **1.41** | 13/13 |
| RSI28 AND selected ADX9 rule | 1/1 | 100% of one observation | 0.04 | No observations |
| RSI28 AND selected ADX+DMI rule | 16/18 | 88.89% | 0.67 | 4/5 |
| RSI7 AND selected ADX+DMI rule | 76/94 | 80.85% | 3.48 | 19/30 |

The RSI7/ADX9 combination is worth recording as a selective hypothesis,
with two failures and one unresolved close. It was 15/16 in development,
7/9 in validation and 13/13 later. **Thirty-eight observations do not establish
a reliable 92% rate.** Its full-period difference interval versus RSI28 is
−4.12 to +17.52 points. The later sample is too small for a reported bootstrap
interval under this study's minimums.

RSI28 and selected ADX9 barely overlap; their standalone favorable rates do
not imply they will work better when stacked. A 1/1 result is not useful
evidence of a 100% system. Bootstrap intervals are suppressed whenever either
group has fewer than 20 signals or fewer than five active sessions.

## Selection, calculations and limitations

The search tested **2,898 ADX-only** and **9,114 ADX+DMI** rules over lengths
5, 7, 9, 14, 21 and 28. Features include level bands, net rises/falls over
one/three/five bars, minimum change, turns, threshold crosses, DI direction
and margin, DI recovery and fresh DI crosses. ADX is never multiplied by
trade direction; only DI lead and its changes are direction-aligned.

Each family uses the same selection policy as the prior RSI/Stochastic
studies: earlier 16 sessions select percentage profiles with at least 60/120
signals on eight days, half/three-quarter frequency profiles and a Wilson
profile. The next five sessions choose among those fixed candidates, with
at least 20 entries on three days. The later six sessions do not choose
settings. Frozen RSI entries exactly match their previous records.

All dates were already used in previous studies. The later check is not a
fresh untouched holdout. The bootstrap intervals are descriptive and do not
correct for multiple comparisons or repeated use of the same data. Different
search spaces and different retained populations also limit claims of
indicator-family superiority.

Research uses strict Wilder directional movement, including competing-move
ties set to zero, true range with previous close, and 1/N smoothing. Initial
DI values use N changes; initial ADX averages N DX readings at index 2N−1.
Zero true range or zero directional sum returns zero. Formula references:
[platform DMI documentation](https://toslc.thinkorswim.com/center/reference/Tech-Indicators/studies-library/C-D/DMI.html)
and [ADX calculation](https://chartschool.stockcharts.com/table-of-contents/technical-indicators-and-overlays/technical-indicators/average-directional-index-adx).

Installed MultiCharts ADX/DMI study defaults were inspected (length 14).
Underlying native functions were not executed point-for-point; this study
does not claim native chart-value parity. That comparison should precede
implementation of a research filter in the displayed indicator.

## Verification and saved records

- An independent smoothed-sum implementation matches all full-source ADX/DI
  series within 1e-9 points; maximum observed error was about 9.24e-14.
- All 1,531 baseline first-touch outcome paths reconcile with the source bars.
- Independent feature replay checks 9,186 feature records and 36,744
  membership decisions. All 132 summary rows and 17,641 ledger records
  reconcile; no mismatches.
- All 86 EMA-related Python tests pass, including a hand-calculated ADX
  fixture, initialization, true-range gaps, competing-movement ties, flat
  series, causality, long/short reflection and rule boundaries.

Saved [generated report](../analysis_output/ema8_adx_2026_11_11/report.md),
[summary](../analysis_output/ema8_adx_2026_11_11/summary.csv),
[exact signal ledger](../analysis_output/ema8_adx_2026_11_11/signals.csv),
[features](../analysis_output/ema8_adx_2026_11_11/features.csv),
[selection lock](../analysis_output/ema8_adx_2026_11_11/selection_lock.json),
[manifest and uncertainty](../analysis_output/ema8_adx_2026_11_11/manifest.json),
and [verification](../analysis_output/ema8_adx_2026_11_11/verification.json).
Daily, direction, overlap and both development-scan files are alongside them.

```bash
python3 tools/study_ema8_adx.py
python3 tools/check_ema8_adx_study.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

Keep RSI28 and RSI7 as benchmarks. The ADX9 >=40 / rising-over-five-bars
condition is a reasonable additional-data candidate; its intersection with
the frozen RSI7 rule is a smaller, exploratory candidate. No production
indicator, trading-exit rule or default setting was changed by this study.
