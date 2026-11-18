# Stochastic versus RSI confirmation for the current EMA8 bounce

**A standard Stochastic crossover produced a promising, very selective
historical result: 50/55 successful entries (90.91%), versus 126/150 (84.00%)
with the earlier RSI28 rule. This does not yet establish superiority to RSI.**
It offers only 2.04 opportunities per day, compared with RSI28's 5.56, and
the uncertainty interval for their percentage difference includes zero.
The larger-sample Stochastic choices generally did not beat RSI's percentages.

The final user correction controls this entire study: **success +6 ticks
before failure −12 ticks**. No eight- or twelve-tick success target is used
in the results or in selecting parameters. Six ticks are 1.5 MES points and
twelve ticks are three points. This is entry-quality classification, not a
simulation of the user's actual profit-taking strategy or daily P&L.

## Main comparison

Same 27 clean MESZ26 sessions, entries from 06:30 inclusive through 14:00
exclusive in chart timestamps, assumed Pacific local time. Current 8/24 EMA
bounce rules stay fixed, including the relaxed preceding candle pattern,
four-tick gap, existing slope/depth/new-extreme requirements and no EMA50.
No EMA-length optimization is used in this experiment.

| Confirmation | Successes / signals | Success | Opportunities/day | Later six-day success |
|---|---:|---:|---:|---:|
| Current EMA8 bounce, no confirmation | 1,114/1,531 | 72.76% | 56.70 | 381/547 = 69.65% |
| Previous RSI28 rule | 126/150 | 84.00% | 5.56 | 41/54 = 75.93% |
| Previous RSI7 practical rule | 310/386 | 80.31% | 14.30 | 111/144 = 77.08% |
| Standard slow Stochastic 14/3/3 crossover | **50/55** | **90.91%** | **2.04** | **19/21 = 90.48%** |
| Sample-guarded Stochastic choice: fast 28/1/3, K on trend side of D | 686/914 | 75.05% | 33.85 | 249/345 = 72.17% |
| RSI half-frequency choice | 726/972 | 74.69% | 36.00 | 258/362 = 71.27% |
| Selective Stochastic choice: slow 5/3/3, recovery with level cap | 102/130 | 78.46% | 4.81 | 31/43 = 72.09% |

All signals are evaluated independently from the signal-bar close using
subsequent bars. There is no earlier time/bar horizon or position-occupancy
restriction. Unresolved at the daily close remain separate and in the primary
denominator. The unconfirmed baseline has 409 failures and eight unresolved;
the crossover has five failures and no unresolved signals.

## The promising crossover condition

Use full/slow **Stochastic(14,3,3)** with simple averaging:

1. Raw %K is 100 times the close's position between the trailing 14-bar low
   and high, including the signal bar.
2. Slow %K is a three-bar SMA of raw %K.
3. Slow %D is a three-bar SMA of slow %K.

An entry must already pass all existing EMA8 bounce rules. Then:

- **Long:** previous slow K <= previous slow D, and current slow K > current
  slow D.
- **Short:** previous slow K >= previous slow D, and current slow K < current
  slow D.

This is a fresh crossing event on the signal bar, rather than simply staying
above/below D. There is **no oversold-20/overbought-80 requirement** and no
additional Stochastic level threshold. It is therefore distinct from a
platform alert that also requires a crossover inside an extreme zone.

| Period | Successes / signals | Success |
|---|---:|---:|
| Earlier 16 development days | 22/25 | 88.00% |
| Next five validation days | 9/9 | 100.00% |
| Later six check days | 19/21 | 90.48% |
| All 27 days | 50/55 | 90.91% |

Longs were 28/32 = 87.50%; shorts 22/23 = 95.65%. Signals occurred on 21 of
27 sessions. There are about 63% fewer entries than RSI28 and 96% fewer than
the unconfirmed baseline. Average frequency is not a guaranteed daily count.

The crossover's observed advantage over RSI28 is **6.91 percentage points**.
Its paired day-bootstrap 95% interval is **−2.03 to +15.63 points** overall,
and −6.09 to +30.00 later. Its descriptive Wilson interval for the standalone
success rate is roughly 80.4%–96.1%. These estimates do not correct for the
complete indicator search or repeated use of these dates.

The standard 14/3/3 crossover was a fixed conventional comparator specified
before results were examined. It is not the winner of the sample-guarded
search: 25 development and nine validation entries fall below its 60/20
minimums. Its favorable percentage is recorded because percentage is the
primary objective, but it needs additional independent observations before
being treated as a reliable 90% filter.

## What the broader search found

Tested 8,304 Stochastic rules across lookbacks 5, 7, 9, 14, 21 and 28 and
K/D smoothing pairs 1/3, 3/3, 5/3 and 3/5. Families include directional level
bands, recovery over one/three/five bars, K versus D, fresh K/D crosses,
level crossbacks, dip/reclaim and turns. Long/short conditions are mirrored.

The exact original RSI search was also replayed: all 10,284 RSI candidates
and the same chronological selection policy. It reproduced every prior RSI
profile's selected rule, including RSI28 and RSI7, without changing them.
The two indicator search spaces differ, so this is not a proof that one
entire indicator family is intrinsically superior.

Both searches use the earlier 16 sessions to select percentage profiles
with at least 60/120 signals on eight days, half/three-quarter frequency
profiles, and a Wilson lower-bound profile. The next five sessions choose
among those fixed candidates, requiring 20 signals on three days. Later
outcomes do not choose parameters. All these dates were previously studied;
the later check is not a fresh untouched holdout.

The validation-selected Stochastic rule was **fast 28/1/3, K>D for longs,
K<D for shorts**, without a fresh-cross or level requirement. It improved
over the unconfirmed baseline from 72.76% to 75.05%, retaining 914 entries.
It did not match the more selective RSI28/RSI7 percentages.

At roughly comparable broader frequency, Stochastic's 75.05% at 33.85/day
is close to RSI's 74.69% at 36.00/day. The difference interval is −1.55 to
+2.32 points. The RSI comparator here is RSI7 aligned >=60 and increasing
at least two points over one bar, not the more selective RSI28 comparator.

At selective frequency, Stochastic 5/3/3 with aligned K <=70 and K higher
than the preceding bar scored 78.46% at 4.81/day. RSI28 scored 84.00% at
5.56/day. Stochastic therefore did not generally improve percentage at a
similar frequency in the larger-sample profiles.

The fixed intersection of RSI28 with the selected **fast 28/1/3 K/D-side
filter** scored 108/128 = 84.38%, 4.74/day, versus RSI28 alone at 84.00%,
5.56/day. That modest gain does not justify an extra filter on this evidence.
This intersection is not the 14/3/3 fresh-crossover condition, and no joint
RSI/Stochastic parameter search was run.

## Verification and saved artifacts

The calculation uses only available highs, lows and closes. Fast Stochastic
uses one-bar K smoothing; slow/full uses the specified SMA smoothing. A
zero-width price window returns neutral 50, although valid six-tick source
windows are not flat. A 1e-10 tolerance rejects floating-point momentum noise.
Formula sources: [Fidelity fast Stochastic](https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/fast-stochastic)
and [slow Stochastic](https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/slow-stochastic).

Installed MultiCharts fast/slow Stochastic studies were inspected: their
defaults are 14,3,3 with smoothingtype1. The research SMA formula is explicit;
underlying native Function.Stochastic values were not executed point-for-point,
so native chart-value parity is not claimed. Verify that before implementation.

- All 1,531 current EMA8 baseline entries and the frozen RSI signal identities
  were checked; the original RSI rule selections were exactly reproduced.
- Independent direct-window Stochastic checks at all 1,531 entries for all
  24 configurations matched to better than 1e-9 oscillator points.
- An independent source-bar audit reproduced all 55 crossover memberships
  across the complete 1,531-entry baseline and all 1,531 first-touch outcome
  paths. All 96 summary rows and 10,325 ledger records reconcile.
- All 74 EMA-related Python tests pass, including known smoothing values,
  causal windows, reflected long/short conditions, threshold behavior and
  selection that ignores later outcomes.

Saved [generated report](../analysis_output/ema8_stochastic_2026_11_11/report.md),
[summary](../analysis_output/ema8_stochastic_2026_11_11/summary.csv),
[exact entry ledger](../analysis_output/ema8_stochastic_2026_11_11/signals.csv),
[features](../analysis_output/ema8_stochastic_2026_11_11/features.csv),
[selection record](../analysis_output/ema8_stochastic_2026_11_11/selection_lock.json),
[manifest](../analysis_output/ema8_stochastic_2026_11_11/manifest.json), and
[verification](../analysis_output/ema8_stochastic_2026_11_11/verification.json).
Daily and direction summaries, RSI/Stochastic overlap groups, and both
development scans are in the same directory. The entry ledger includes the
profile's raw K/D and preceding K/D for the Stochastic rules, making individual
crossover confirmations reviewable against their source bars.

```bash
python3 tools/study_ema8_stochastic.py
python3 tools/check_ema8_stochastic_study.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

**Suggested next research candidate:** freeze the standard 14/3/3 crossover
and compare it with the frozen RSI28 and RSI7 rules on additional sessions.
Keep chart indicators unchanged pending that check. No production indicator
or trading code was modified by this study.
