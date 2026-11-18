# RangeEMA8Bounce optimization record — November 11, 2026

**Objective correction:** the user subsequently clarified that classification
success percentage, not profit, is the objective. See the superseding
[signal-quality study](ema8_signal_quality_2026_11_11.md). Profit-based rankings
below are retained only as a record of the earlier experiment.

The research run is complete. **No indicator entry rules were changed by this
experiment.** The broader signals find many more target wins, but the selected
candidate did not improve final-test results after an illustrative one-tick
round-trip cost. Retain the current rules pending stronger evidence.

The [complete generated report](../analysis_output/ema8_optimization_2026_11_11/report.md)
and [manifest](../analysis_output/ema8_optimization_2026_11_11/manifest.json)
are the detailed record. The manifest stores data/code hashes, candidate rules,
chronological splits, selection policy, session assumptions, and exclusions.

## Agreed definition used

- MESZ26 chart export has **6-tick bars (1.5 points)**, not six-point bars.
- Enter at the completed signal bar's close; target +6 ticks; stop -12 ticks.
- Only enter from **06:30 inclusive to 14:00 exclusive**, using chart timestamps
  as Pacific local time. No evening positions. Pre-06:30 bars supply indicator
  and candle context, but are not simulated entries.
- No bar-count horizon. Close an unresolved position at the final observed
  price before 14:00. The export lacks explicit timezone/session metadata;
  daily 14:00–15:00 gaps support the Pacific-time assumption. A fixed UTC−8
  interpretation across daylight-saving dates has not been established.
- Use only the **8 and 24 EMAs** as signal criteria. The old 50 EMA values were
  used only to audit reconstruction of the old exported flags, never as input
  to the new rule search.
- Primary simulation permits one position at a time, with reentry at the close
  of an exit bar. Independent overlapping signals are reported separately.

The earlier export's 5-tick target, 10-tick stop, and 12-bar outcome labels were
ignored. Outcomes were recalculated from subsequent OHLC bars. Close-price
entries are reference fills, not observed executions. Costs of 0, 1, and 2
ticks per round trip are sensitivity assumptions, not actual account fees.

## Search and final test

From 78,214 source bars, 27 days passed completeness/data-quality checks.
Development: 16 days, October 1–22. Validation: five days, October 23–November 2.
Final test: six days, November 3–11. Missing-data days and the unfinished latest
session were excluded; details are in `session_audit.csv`.

Tested 2,592 core parameter combinations and 1,944 candle/context refinements.
Conditions included EMA gap, recent/current slopes, penetration, near touches,
pullback candle count and color, fresh-low/high requirements, rejection tails,
close recovery, directional efficiency, and broad intraday windows. Selection
used development/validation; the final test did not choose thresholds.

| Six-day final test, one position | Current 8/24-only baseline | Validation-selected broader candidate |
|---|---:|---:|
| Trades | 168 | 1,300 |
| Full-target wins | 122 | 918 |
| Full-target wins per day | 20.33 | 153.00 |
| Target rate | 72.62% | 70.62% |
| Stop losses | 45 | 379 |
| Session-close exits | 1 | 3 |
| Gross ticks | +189 | +949 |
| Net ticks, one-tick cost/trade | +21 | −351 |
| Net ticks, two-tick cost/trade | −147 | −1,651 |

The highest-count unconstrained candidate reached 206.67 targets/day in the
final test, but lost 391 ticks after the one-tick cost assumption. More winning
trades alone did not establish a better trading approach.

## Changes investigated and suggestions

The selected broader research candidate kept actual EMA8 contact, a trend-side
close, and a trend-colored or zero-body signal candle. It reduced 8/24 gap to
1.5 ticks and both best recent slope thresholds to 20 degrees; allowed 0–4.5
ticks of penetration; and removed the exact preceding four-color pattern and
fresh-extreme requirement. It did not require a minimum rejection tail.
Its artifact label is `recommended`, meaning **selected for final evaluation**,
not a recommendation to deploy it.

- **Pullback pattern:** relaxing the exact two-trend/two-countertrend sequence
  is the main opportunity-expansion hypothesis. In isolation it increased
  test target wins from 20.33 to 58.17/day but reduced net ticks from +21 to −222
  after one tick/trade. It needs additional discrimination before adoption.
- **Tail sizes:** requiring at least a two-tick rejection tail on the existing
  baseline reduced test targets to 6.83/day and net ticks to −29. This pass does
  not support that blanket tail-size filter. Other shapes remain hypotheses.
- **Fresh extreme:** removing the extra tick below/above the prior two bars
  made no difference under the original strict pattern in this dataset. Do not
  interpret this as proof it is redundant for other candle patterns.
- **Gap alone:** lowering the gap to 1.5 ticks produced 22.17 targets/day and
  +24 net ticks in the final test, versus 20.33 and +21. This small descriptive
  difference did not justify selecting a new rule; development net was slightly
  worse. It remains a modest hypothesis for fresh data.
- **Slope/depth alone:** lower slope thresholds and deeper penetration each
  increased entries but reduced final-test net results after costs.
- **Costs matter:** a +6/−12 trade needs a 66.67% target rate to break even before
  costs, 72.22% at one tick cost, or 77.78% at two ticks, excluding close exits.
  Neither baseline nor broad candidate is established as robust to actual costs.

Do not keep tuning against these six final-test days and call them untouched.
Next evidence should be fresh sessions and matching MESZ26 tick/execution data.
No matching tick file was found in the inspected tick/export directories.
Volume and order-flow conditions were not tested because the export lacks them.

## Review concrete additional signals

Examples from the final test, selected sequentially by the broader candidate
but absent from baseline independent signals. All are longs; times are chart
time on November 3, 2026. These examples illustrate both added wins and losses,
not a rule for selecting winners after the event.

| Signal time | Chart bar ID | Entry | Result |
|---|---:|---:|---|
| 06:30:21.280 | 43911 | 7581.50 | +6-tick target |
| 06:30:57.012 | 43921 | 7582.50 | +6-tick target |
| 06:31:14.704 | 43925 | 7584.75 | −12-tick stop |
| 06:32:37.452 | 43947 | 7586.25 | −12-tick stop |

The [trade ledger](../analysis_output/ema8_optimization_2026_11_11/trades.csv)
contains exact entry/exit bars, sequential membership, features and outcomes.
Bar IDs can shift if the loaded chart history changes; use timestamps and price
as well when checking visually.

## Reproduce and verify

```bash
python3 -m unittest discover -s tests -p test_optimize_ema8_bounce.py
python3 tools/optimize_ema8_bounce.py \
  --diagnostic /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-11-11_171436.csv \
  --output analysis_output/ema8_optimization_2026_11_11
```

Tests cover long/short exits, no entry-bar fills, no 12-bar limit, session
boundaries, opening gaps, ambiguous dual touches, entry hours, sequential
positions and rounding. The legacy-flag audit reproduced 357 old exported
signals in the research candidate universe with zero mismatches.

Additional artifacts include per-day results, all development combinations,
nearby-parameter descriptions, walk-forward checks, and independent signal
failure/shape breakdowns. They are research results, not modified chart signals.

## Follow-up: first 2.5 hours only

At the user's request, reran the **current baseline**, with no parameter search,
allowing entries only 06:30–09:00 Pacific/chart time. Trades already open at
09:00 retain the same +6/−12 exits and can run until 14:00. This reuses the
previously examined sessions; there is no new untouched test dataset.

Across all 27 clean days:

| Metric | 06:30–14:00 | 06:30–09:00 |
|---|---:|---:|
| Trades | 467 | 239 |
| Targets/day | 12.63 | 6.63 |
| Target rate | 73.02% | 74.90% |
| Gross ticks | +573 | +354 |
| Net ticks at one-tick round-trip cost | +106 | +115 |
| Net ticks at two-tick round-trip cost | −361 | −124 |
| Worst day, net ticks at one-tick cost | −68 | −24 |

The original six-day test segment improved from +21 to +65 ticks net at one
tick/trade, with target rate rising from 72.62% to 75.73%. However, development
net fell from +144 to +103; the gain was not consistent across periods.
The all-day paired bootstrap interval for added mean net ticks/day is
−7.44 to +8.74, spanning zero. This is an exploratory risk/frequency tradeoff,
not an established improvement. Fewer entries account for much of the
cost-adjusted change; gross ticks and targets per day both decrease.

Full [morning comparison](../analysis_output/ema8_first_2_5_hours_2026_11_11/report.md),
daily results, trade ledger, and manifest are saved separately. Reproduce with
`python3 tools/compare_ema8_entry_hours.py`. No indicator code was changed.
