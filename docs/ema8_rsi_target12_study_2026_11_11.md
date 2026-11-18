# EMA8 with the previous best RSI setting: success raised to 12 ticks

The user clarified the units: **raise success from six to twelve ticks**, not
to twelve full range bars. Failure remains **twelve ticks**. Twelve ticks are
three MES price points, or two six-tick range bars.

This test freezes the earlier EMA8 RSI study's highest-percentage,
validation-selected **RSI28** setting. RSI7 is included as a secondary frozen
comparator and no-RSI entries as a control. No RSI or entry parameters were
reoptimized for the new target. No indicator or exit source was changed.

The [full report](../analysis_output/ema8_rsi_target12_2026_11_11/report.md),
[manifest](../analysis_output/ema8_rsi_target12_2026_11_11/manifest.json), and
[classification transitions](../analysis_output/ema8_rsi_target12_2026_11_11/transitions.csv)
are saved with exact signal and per-day records.

## Frozen assumptions

- Current loosened EMA8, four-tick minimum EMA8/EMA24 gap, no fixed preceding
  candle pattern, no minimum rejection tail and no EMA50 criterion.
- Original current entry slopes, contact, depth and fresh-extreme gates fixed.
- Same 27 clean MESZ26 sessions, 06:30–14:00 chart timestamps assumed Pacific
  local time; same incomplete/corrupt-session exclusions.
- Entry reference is signal close. Process subsequent bars until +target ticks,
  −12 ticks or the 14:00 session close; no earlier bar-count/time limit.
- Independent overlapping entries. Success levels classify entry quality and
  do not cap profit in the user's actual profit-taking strategy.
- Unresolved-at-close cases stay in the primary denominator and are shown
  separately; closing price displacement is recorded in the ledger.

## Primary result: RSI28

The frozen RSI28 rule requires long RSI above its value three bars earlier and
above its own current three-bar simple average. Shorts reverse both conditions.
There is no extra 50/60/70 level threshold.

| Classification | +6 success / −12 failure | +12 success / −12 failure |
|---|---:|---:|
| Signal entries | 150 | 150 |
| Successful signals | 126 | **99** |
| Failures | 24 | **50** |
| Unresolved at session close | 0 | **1** |
| Success percentage | 84.00% | **66.00%** |
| Opportunities/day | 5.56 | 5.56 |

Of the 126 entries that reached +6 ticks first, **99 (78.57%) also reached +12
before −12**. Twenty-six eventually reached the failure barrier before +12;
one remained unresolved at close. That unresolved long on October 12 closed
one tick above its entry, so it is not mislabeled as a full failure or target
success.

The larger target reduces classified success by 18 percentage points without
changing which opportunities are accepted. The paired day-bootstrap interval
for that change is approximately −23.42 to −12.70 points. No artificial exit at
+6 ticks was applied to the larger-target paths.

## Chronological consistency

| RSI28 period | Original +6 target | New +12 target |
|---|---:|---:|
| Earlier 16 development days | 55/62 = 88.71% | 44/62 = **70.97%** |
| Five validation days | 30/34 = 88.24% | 27/34 = **79.41%** |
| Latest six check days | 41/54 = 75.93% | 28/54 = **51.85%** |

The latest segment is substantially weaker than the full-sample 66% average.
All these dates were already examined in earlier studies; this is not a new
untouched holdout. The old RSI winner cannot be assumed optimal for the new
success definition.

## Controls and RSI7 comparator

| Entry conditions | +6 target success | +12 target success | Opportunities/day | Latest +12 success |
|---|---:|---:|---:|---:|
| Current EMA8, no RSI | 72.76% | **54.41%** | 56.70 | 50.82% |
| Prior RSI7 practical candidate | 80.31% | **60.10%** | 14.30 | 57.64% |
| Prior RSI28 validation winner | 84.00% | **66.00%** | 5.56 | 51.85% |

The RSI7 candidate remains long RSI≥60 and above its three-bar RSI average,
or short RSI≤40 and below that average. Its entries and thresholds were also
frozen. It scored 232/386 at the larger target, with 151 failures and three
unresolved cases.

RSI28 outperformed the larger-target no-RSI control in the full sample, but
its latest six-day advantage was only about one percentage point. The later
paired improvement interval is −3.93 to +8.96 points, spanning zero. Fresh
evidence is needed before treating the 66% full-sample result as dependable.

## Verification and reproduction

```bash
python3 tools/compare_ema8_rsi_success_targets.py --target-ticks 12
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

- Entry identities exactly match the previous saved RSI populations: 1,531
  no-RSI, 150 RSI28, and 386 RSI7 signals.
- Recomputed +6 outcomes match the prior labels and classification bar indices.
- New target-success sets are subsets of the old success sets for every profile.
- Only subsequent bars are evaluated; no classification crosses session close.
- Sixty tests passed, including preserving a twelve-tick target past an earlier
  six-tick touch, old success becoming a later failure, and unresolved close.
- Current source/data hashes match the previous compiled entry verification.

This study reports the requested **frozen-RSI, new-target comparison**. It
does not refit an RSI setting for twelve-tick success or model actual exits,
commissions, slippage, or position occupancy.
