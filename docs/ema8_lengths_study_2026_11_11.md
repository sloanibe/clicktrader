# Alternative EMA lengths for the current fast-EMA bounce

**Changing EMA lengths produced some higher historical success percentages,
but this study does not establish a reliable replacement for 8/24.** The
largest percentages generally involve fewer signals, and most improvements
weaken on the later six sessions. The 8/24 assumption is reasonable as a
baseline; it is not a demonstrated universal optimum.

This is a length-only experiment on the same 27 clean MESZ26 sessions used
in the earlier studies. It tests **172 fast/slow pairs**, with entry hours
06:30 inclusive to 14:00 exclusive in chart timestamps, assumed Pacific local
time. All dates have been examined before; the later period is a chronological
stability check, not a new untouched holdout.

The [complete report](../analysis_output/ema8_lengths_2026_11_11/report.md),
[all-pair results](../analysis_output/ema8_lengths_2026_11_11/grid.csv),
[selected-profile entry ledger](../analysis_output/ema8_lengths_2026_11_11/signals.csv),
[selection record](../analysis_output/ema8_lengths_2026_11_11/selection_lock.json),
[manifest and uncertainty estimates](../analysis_output/ema8_lengths_2026_11_11/manifest.json),
and [compiled-source verification](../analysis_output/ema8_lengths_2026_11_11/csharp_verification.json)
are saved. Neither indicator lengths nor production entry logic were changed.

## Conditions kept fixed

- Six-tick range bars, .25 MES tick size: six ticks are 1.5 points; twelve
  ticks are three points. These are not six/twelve-point targets.
- Entry reference is the completed signal-bar close. Only subsequent bars
  count toward success or failure.
- Two separate success definitions: +6 ticks and +12 ticks, both before
  the unchanged −12-tick failure barrier. No earlier time/bar horizon;
  unresolved at the 14:00 close remain separate and in the denominator.
- Independent overlapping entries; no position-occupancy lock and no P&L
  ranking. The classification barrier does not model actual profit-taking.
- Trend direction from current fast/slow order and directional gap at least
  four ticks. Both EMAs require a best directional three-bar slope of at
  least 39 degrees among the seven readings ending now through six bars ago.
  The angle is calculated from tick-scaled price changes, not screen geometry.
- Actual fast-EMA contact, trend-side close, matching/zero body, existing
  half-tick rounded penetration rule, and a rejection extreme extending at
  least one tick beyond both preceding bars retained.
- No EMA50, fixed preceding candle-color pattern, minimum tail, or other
  new filter. The fast EMA being bounced from changes when its length changes.
- No-RSI control and the prior frozen RSI28 rule: long RSI above three bars
  ago and above its current three-bar SMA; reverse for shorts. No RSI refitting.

Fast lengths: 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 18.
Slow lengths: 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 48, 60.
Only fast < slow pairs are tested. Slopes, gap, depth and other numerical
thresholds are unchanged even when EMA lengths change.

## Six-tick target, without RSI

| Pair | Successful signals / all signals | Success | Opportunities/day | Later six-day success |
|---|---:|---:|---:|---:|
| Current 8/24 | 1,114/1,531 | 72.76% | 56.70 | 381/547 = 69.65% |
| 10/24 | 981/1,330 | 73.76% | 49.26 | 341/488 = 69.88% |
| 8/14 | 382/502 | 76.10% | 18.59 | 112/160 = 70.00% |
| 11/24, fast-only choice | 873/1,183 | 73.80% | 43.81 | 296/421 = 70.31% |
| 8/32, slow-only choice | 948/1,294 | 73.26% | 47.93 | 321/451 = 71.18% |

The broad two-length search with a 70% selection-period volume guard chose
10/24. Its improvement is about **1.00 percentage point**, with roughly 13%
fewer opportunities across all days. Its paired day-bootstrap improvement
interval is **−0.74 to +2.69 points** overall and **−1.57 to +2.20** later.
Both include no improvement.

Allowing a 25% volume guard chose 8/14. Its overall gain of 3.33 points drops
to just 0.35 point later, while opportunities fall roughly 67% overall. Its
overall improvement interval is −0.78 to +7.09 points. This does not support
interpreting the aggregate gain as stable.

The slow-only 8/32 result is a possible small adjustment for future checking.
Its later improvement is 1.52 points, but its full-period interval still spans
zero (−0.32 to +1.24 points). These intervals do not account for multiple
testing or prior reuse of the same dates.

Among full-sample results with at least 300 signals, the highest percentage
was **7/12: 263/343 = 76.68%, 12.70 opportunities/day**. Later it scored
83/112 = 74.11%. This is a retrospective leader, not a pair selected by the
chronological protocol. It sacrifices about 78% of baseline opportunities.
With only a 40-signal floor, 18/24 scores 34/40 = 85%, illustrating how a
smaller sample can produce a much higher apparent percentage.

## Six-tick target, with frozen RSI28

The current 8/24 pair is **126/150 = 84.00%**, or 5.56 signals/day. The
chronological search chose **8/28: 101/120 = 84.17%**, or 4.44/day.
Later results are 75.93% versus 75.51%, respectively. There is no material
improvement here: the full-period difference interval is −3.30 to +4.10 points.

The retrospective leader with at least 100 RSI-confirmed signals was
**10/24: 90/105 = 85.71%, 3.89/day**; later 31/39 = 79.49%. It was not the
chronological winner. With a lower 20-signal floor, 9/16 reaches 19/21 =
90.48%; that sample is much too small to treat as an established rate.

## Twelve-tick target, with failure still twelve ticks

This companion analysis respects the user's latest target clarification.
EMA-pair selection is performed separately for the new target, rather than
assuming the six-tick winner must remain best.

| Pair / RSI | Successful signals / all signals | Success | Opportunities/day | Later six-day success |
|---|---:|---:|---:|---:|
| Current 8/24, no RSI | 833/1,531 | 54.41% | 56.70 | 278/547 = 50.82% |
| 5/24, no RSI, 70% guard | 681/1,238 | 55.01% | 45.85 | 221/443 = 49.89% |
| Current 8/24 + RSI28 | 99/150 | 66.00% | 5.56 | 28/54 = 51.85% |
| 4/24 + RSI28, fast-only choice | 120/179 | 67.04% | 6.63 | 33/60 = 55.00% |
| 8/16 + RSI28, small retrospective sample | 43/58 | 74.14% | 2.15 | 11/20 = 55.00% |

The broad chronological RSI search retained 8/24 under both volume guards.
The separate fast-only search chose 4/24. Its aggregate improvement is
1.04 points and frequency increases, but its day-bootstrap improvement
interval is **−5.07 to +5.73 points**, and the later interval is −9.49 to
+9.83. It is a hypothesis for new data, not a confirmed upgrade.

The smaller 8/16 RSI sample is worth recording because the objective is
percentage, not entry count. It achieved 16/19 = 84.21% in each of the first
two periods and 11/20 = 55% later. Its full 74.14% should not be presented as
a demonstrated ongoing 74% strategy. It did not meet the predefined
development minimum of 40 RSI-confirmed entries.

## Selection and verification

For each target and RSI configuration, the earlier 16 sessions rank pairs by
success percentage, with the Wilson lower bound as a tie-break. The top ten
eligible pairs plus the baseline are recorded; the next five sessions choose
among that shortlist. Later six-day results do not choose the pair.

Two searches retain at least 70% or 25% of baseline entries in both selection
periods. Absolute development/validation sample floors are 120/30 without RSI
and 40/10 with RSI, with eight active development days. The baseline is always
admissible. Separate fast-only and slow-only searches use the 70% guard.
Full-sample leaders and smaller samples are explicitly retrospective.

Recalculated 8/24 reproduces **all 1,531 current baseline entry identities
and their six-tick outcomes exactly**. EMA deviations from exported values
are at most 0.00000051 price points, consistent with CSV rounding. Continuous
history seeds EMAs; the first eligible entry is after 1,055 source bars,
well beyond ten times the largest tested EMA length.

The unchanged actual C# indicator, diagnostic snapshot, and readable-report
methods were compiled and replayed with alternative EMA arrays. Across 12
selected/boundary pairs, **67,241 replay bars / 201,723 classifier comparisons
had zero mismatches**. All 65 EMA-related Python tests pass, including EMA
causality, mirrored candle conditions, depth boundaries and selection ignoring
later outcomes.

```bash
python3 tools/study_ema8_lengths.py
python3 tools/check_ema8_length_replay.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

Keep production 8/24 unchanged on this evidence. For additional independent
data, 10/24 and 8/32 are modest six-tick candidates; 4/24 with frozen RSI28 is
a twelve-tick candidate. The smaller 7/12 and 8/16 populations should remain
clearly labeled exploratory. This finite grid does not establish that no
other EMA lengths or joint changes could improve the system.
