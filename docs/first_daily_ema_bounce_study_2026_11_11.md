# First trade of the day: selective EMA8 and EMA24 bounce simulation

**A fixed combination of separately selected EMA8/EMA24 waiting rules won
26 of 27 first daily entries (96.30%) in this sample.** A more selective,
retrospectively highlighted EMA8/Stochastic variant won 21/21 traded days,
skipping six sessions. These are promising research candidates, not established
96% or 100% forward probabilities. There are only 27 daily outcomes and many
policies were examined on dates already used for earlier research.

An expanding-window day-by-day optimizer was much weaker: 13/17 wins versus
14/17 for the unfiltered first signal over the same 17 dates. That result
matters when judging the much stronger fitted fixed-rule results.

## What was simulated

- Current baseline `RangeEMA8Bounce` and `RangeEMA24Bounce`, with all original
  entry gates retained. The 8 EMA baseline is the current relaxed-pattern
  version, not the old strict four-candle-pattern version.
- MESZ26, the same 27 clean six-tick-range sessions and source exclusions.
  Entry eligibility is 06:30 inclusive to 14:00 exclusive in chart timestamps,
  assumed Pacific local time. Some policies wait longer or stop entry earlier.
- Enter at the close of the **first qualifying signal** under the policy.
  No subsequent entries that session, whether the first wins, loses or remains
  unresolved. If nothing qualifies, explicitly record a no-trade day.
- Success is +6 ticks before −12 ticks using subsequent bars only, through
  daily close. Unresolved daily-close entries remain in the trade denominator.
  Skipped days are excluded from that denominator and reported separately.
- Same-bar/same-direction 8 and24 signals count once. Bar IDs order events
  when timestamps are equal. No future candidates or future outcomes are used
  to decide which signal is first.
- No P&L, number-of-winners, actual exit-strategy or position-occupancy ranking.
  Six ticks are 1.5 MES points; twelve ticks are three points.

The reconstructed baselines contain 1,531 EMA8 signals and 1,768 EMA24 signals,
with63 shared bars: **3,236 unique opportunities**. The first-trade limit
reduces that to at most27 entries, even before additional quality filters.

## Main results

| First-entry policy | Wins / traded days | Failures | Unresolved | Success | Skipped days /27 | Later six-session result |
|---|---:|---:|---:|---:|---:|---:|
| First unfiltered signal from either baseline | 20/27 | 7 | 0 | **74.07%** | 0 | 5/6 |
| First baseline EMA8 signal only | 19/27 | 8 | 0 | 70.37% | 0 | 5/6 |
| First baseline EMA24 signal only | 19/27 | 8 | 0 | 70.37% | 0 | 5/6 |
| Prior RSI28 on8 / RSI5 recovery-cap on24 | 23/27 | 4 | 0 | **85.19%** | 0 | 4/6 |
| Stochastic crossover on8 / prior RSI5 on24 | 23/27 | 3 | 1 | 85.19% | 0 | 5/6 |
| EMA8/Stochastic crossover only, from06:30 | 20/21 | 1 | 0 | **95.24%** | 6 | 5/5, one skipped |
| Separately selected EMA8 waiting rule only | 25/26 | 1 | 0 | **96.15%** | 1 | 5/6 |
| Separately selected EMA24 waiting rule only | 24/26 | 2 | 0 | **92.31%** | 1 | 5/6 |
| **Combined separately selected waiting rules** | **26/27** | **1** | **0** | **96.30%** | **0** | **6/6** |
| EMA8/Stochastic after06:45, retrospective highlight | **21/21** | **0** | **0** | **100% observed** | **6** | **5/5, one skipped** |

Percentages in this table refer specifically to the first daily entry. They
must not be substituted for the earlier all-signal rates or interpreted as
net daily profit. No actual profit-taking strategy is modeled.

## Combined waiting-rule candidate: 26/27

Keep every baseline condition for each indicator and add these requirements:

**EMA8 leg:**

1. Start accepting entries at **06:45**, through14:00 exclusive.
2. Require current EMA8/EMA24 separation **at least11 ticks** in the existing
   trend direction. This is the current gap, not an average gap.

**EMA24 leg:**

1. Start accepting entries at **07:00**, through14:00 exclusive.
2. Require the **current three-bar EMA24 angle >=30° in the trade direction**.
   For shorts the signed angle must be <=−30°.
3. The original five-reading-average20° slope requirement remains part of
   the baseline. This candidate uses the earlier current-three-bar slope
   finding, not the single-bar-only replacement tested in the last study.

**Take whichever leg qualifies first and stop entering for the day.** There
is no requirement that both indicators signal together. The two legs retain
their different start times. No RSI, ADX or Stochastic filter is required for
this particular combined candidate, even though they were included elsewhere
in the search.

The individual leg rules were selected on development and validation data
before combining their first-event streams. Their derived union did not
retune thresholds or pick a better later signal after a day's result.

| Period | First-entry wins / trades |
|---|---:|
| Earlier16 development sessions | 15/16 |
| Next5 validation sessions | 5/5 |
| Later6 check sessions | 6/6 |
| All27 sessions | **26/27** |

Nineteen first entries came from EMA8 and eight from EMA24. Sixteen entries
were long and eleven short. Median entry time was about **07:11**; the observed
range was06:45:21–09:56:35. The only failure was an EMA24 long on **October9,
bar11348**, entered09:56:35.660 and classified at the failure barrier on
bar11355. All exact entries, including that failure, are in the saved ledger.

The descriptive Wilson interval for26/27 is roughly **81.7%–99.3%**. The
paired day-bootstrap improvement interval over the baseline is +3.70 to
+40.74 percentage points overall and0 to+50 later. These intervals do not
account for the extensive selection/repeated-data process and cannot establish
a dependable96% future win rate.

## Most selective highlight: first EMA8/Stochastic after06:45

Use the baseline EMA8 bounce plus **slow/full Stochastic(14,3,3)** with simple
averaging. Long requires a fresh K cross above D on the completed signal bar;
short requires a fresh cross below. No20/80 level condition applies. Accept
entries only from06:45 through14:00 exclusive, and take the first one per day.
EMA24 entries are disabled in this variant.

It scored12/12 in development,4/4 in validation and5/5 later: **21/21 overall**.
It skipped October9,12,13,14,23 and November3. Median entry time was about07:26.

**This is explicitly retrospective.** It stood out when the complete fixed
policy grid was reviewed across all dates; it was not the source-only rule
selected by the chronological procedure. It did not influence those frozen
choices or the walk-forward test. The standalone Wilson lower bound for21/21
is about84.5%, before accounting for model selection; zero observed failures
does not imply zero future failure risk.

For a concrete example of the timing effect, the06:30-start Stochastic rule
lost its first entry on October15 at06:40:09.668, bar16341. The06:45-start rule
waited for a later qualifying crossover that day at07:00:45.440, bar16533,
which succeeded. The start cutoff is fixed; the policy never looks ahead to
that later winner when deciding whether to reject the earlier signal.

## How selection was done

The predeclared library contains25 EMA8 filters and20 EMA24 filters. They
combine prior RSI rules, the selective Stochastic crossover, ADX9/ADX14,
extra EMA8 gaps, current EMA24 slope minima, tail checks, intersections and
two-of-three confirmations. Some cross-indicator transfers are new hypotheses.
All remain additional gates on current baseline entries; EMA lengths and
baseline detectors do not change.

Five entry windows were tested:06:30–14:00,06:30–09:00,06:30–10:00,
06:45–14:00 and07:00–14:00. Policies can enable either/both sources, take
the first from their union, or—in a small predefined subset—require same-bar
agreement. This produces **2,515 searched policies**. Two derived combinations
merge separately selected source legs at two evidence tiers; they selected
the same rules and therefore have identical results.

For the combined grid, development coverage minimums were14/11/8/6 of16 days,
with validation minimums4/3/3/2 of5 days. Within each tier, rank development
first-trade percentage, tie-break by Wilson lower bound and simpler rules,
and retain the top five distinct development entry schedules plus baseline.
Validation chooses among that frozen shortlist. Source-only choices use8/3
or6/2 day minimums. Later six-session outcomes do not select these rules.

The flat combined-grid shortlist procedures actually retained the unfiltered
baseline: the strongest development schedules did not beat it in validation.
The26/27 candidate came from a **different, explicitly recorded construction**:
select each leg separately, then merge those two waiting streams. Do not
describe the flat grid as independently confirming the derived combination.

`retrospective_frontier.csv` also records full-sample maxima at10/15/20/24/27
traded-day minimums. These are hindsight descriptions only, kept separate
from chronological selections and walk-forward predictions.

## Expanding-window check: an important limitation

After the initial ten sessions, an operational optimizer selected a policy
before each new session using only previous completed sessions. It required
at least six prior trades and either70% or50% historical day coverage.

| Procedure over the same later17 dates | Wins / trades | Skipped days |
|---|---:|---:|
| First unfiltered combined signal | **14/17 = 82.35%** | 0 |
| Re-select daily,70% coverage | 13/17 = 76.47% | 0 |
| Re-select daily,50% coverage | 13/17 = 76.47% | 0 |

Thus **continually choosing the best-looking past policy did not improve
first-trade performance** here. The fixed candidate's all27 result includes
its fitting dates; it cannot be interpreted as an equivalent live17-day
record before its calibration was complete. Furthermore, the filter library
itself came from earlier studies on these same dates. Even this expanding
test is not a fully independent assessment of a newly invented strategy.

## Verification and saved records

- Baseline signals reconstructed from current source logic, with1531 EMA8
  and1768 EMA24 identities and their expected +6/−12 outcomes.
- Prior RSI8/RSI24, EMA8 Stochastic and EMA8 ADX research identities reproduced.
- Independent RSI signed/absolute-change, direct-window Stochastic and
  smoothed-sum ADX reference math checked **29,124 primitive decisions**.
- Independent source paths checked for all3,236 unique events.
- Every one of **67,959 policy/day schedules** checked for the earliest
  eligible entry, including each leg's separate window and same-bar deduplication.
- All540 reported trade/no-trade rows,34 walk-forward choices and83 summary
  rows reconciled. At most one entry per profile/day; no mismatches.
- All107 EMA-related Python tests pass, including first-event causality,
  unresolved/skipped denominators, duplicate timestamps, source windows and
  selection that cannot read current/future-day outcomes.

Saved [generated report](../analysis_output/first_daily_ema_bounce_2026_11_11/report.md),
[summary](../analysis_output/first_daily_ema_bounce_2026_11_11/summary.csv),
[daily side-by-side comparison](../analysis_output/first_daily_ema_bounce_2026_11_11/daily_comparison.csv),
[exact first-trade ledger](../analysis_output/first_daily_ema_bounce_2026_11_11/trades.csv),
[all trade/no-trade days](../analysis_output/first_daily_ema_bounce_2026_11_11/daily.csv),
[selection lock](../analysis_output/first_daily_ema_bounce_2026_11_11/selection_lock.json),
[policy definitions](../analysis_output/first_daily_ema_bounce_2026_11_11/policies.csv),
[walk-forward choices](../analysis_output/first_daily_ema_bounce_2026_11_11/walkforward_daily.csv),
[manifest](../analysis_output/first_daily_ema_bounce_2026_11_11/manifest.json), and
[verification](../analysis_output/first_daily_ema_bounce_2026_11_11/verification.json).
All schedules, primitive flags, development scores and the clearly marked
retrospective frontier are alongside them.

```bash
python3 tools/study_first_daily_ema_bounce.py
python3 tools/check_first_daily_ema_bounce.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

The useful next step is to freeze the26/27 combined candidate and the
selective Stochastic timing hypothesis for additional sessions, keeping the
baseline as control. More searching on these27 days cannot establish the
future first-trade probability. No production indicator or trading code was
changed by this study.
