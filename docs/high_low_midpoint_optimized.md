# HighLowMidpointOptimized

[Self-contained indicator source](../HighLowMidpointOptimized.cs).

Three price-chart lines: an adaptive high EMA (blue), an adaptive low EMA
(red), and a fixed-period EMA of `(High + Low) / 2` (black). Defaults are
**8 / 8 / 24**. The midpoint period remains fixed at the value you choose;
the channel periods adjust around their anchor values.

This is a causal experimental optimizer of channel encounters, not an
optimizer of trading profit. The replay evidence below does **not** establish
a consistent advantage over fixed 8/8/24. The files are ready for chart review;
live visual behavior has not been verified inside a running chart.

## Install and compare

1. Create a new indicator named **HighLowMidpointOptimized** in PowerLanguage
   .NET Editor and replace its source with the entire source file above.
2. Compile and add it to the ordinary range-bar chart on the symbol's scale.
3. Start with `HighEMALength = 8`, `LowEMALength = 8`, and
   `MidpointEMALength = 24`.
4. Compare a second instance with `EnableAdaptation = false`. This gives the
   same study's fixed 8/8/24 baseline.
5. Optionally enable `ShowPullbackMarkers` for completed-bar rejection dots
   and `PrintAdaptationChanges` for effective periods and next targets in
   the PowerLanguage output window. Dots identify channel rejections, not
   automatic orders or a confirmed profitable setup.

Changing inputs deliberately recalculates history under the new configuration.
The no-repainting guarantee concerns sequential calculation with unchanged
inputs and unchanged source bars, not comparisons across different settings.

## How adaptation works

Seven fixed candidate channel speeds run in parallel. With the defaults their
high/low periods are **4, 6, 8, 10, 12, 14, 16**. Custom multiplier bounds
are evenly sampled in seven steps, with the exact anchor multiplier `1`
included if necessary. High and low periods share one multiplier, preserving
their configured relationship; each effective period is floored at one.

The midpoint EMA supplies trend direction. Its prior completed slope is
measured over three bars in units of a 20-period EMA of bar ranges, per bar.
Prior-close directional efficiency is net movement divided by summed absolute
movement over twelve bars. Direction is neutral when either filter fails.
No adaptation observations are created until warmup completes: the larger of
three times the midpoint period, three times the slowest candidate period,
and the slope/efficiency history requirements. Defaults require 72 completed
bars before the next bar becomes eligible.

A long encounter requires the preceding close to be at or above the
**preceding completed upper boundary**. A desirable rejection has its low
inside that previously known channel, is bullish, and closes back above the
upper boundary. A low below the lower boundary is a deep encounter and is
penalized even if the close recovers. Shorts mirror this logic. We distinguish
an extreme inside the channel from a bar that simply crosses the whole band.
This prior-boundary rule can differ from an apparent contact with the current
bar's moving channel lines.

For each candidate, encounters are spaced at least `OutcomeBars` apart to
avoid treating every adjacent bar as a separate opportunity. Long and short
statistics are maintained separately. Each encounter's scale is the average
range already available at the time of contact, and its reference price is
the contact bar's close.

After the contact, the next three completed bars are examined chronologically
for a one-range favorable move or a one-range adverse move. The first barrier
hit decides the result. If both occur in one OHLC bar, the adverse result wins
because the intrabar ordering is unknown. Every result waits for the **full
three-bar window** before entering the optimizer, including early winners,
early losses, and deep encounters. A contact's own high/low never determines
its subsequent outcome.

Rolling utility over the last 400 completed bars is:

```text
+1.00  favorable barrier reached first
-1.00  adverse barrier reached first, including ambiguous double hits
-0.25  neither barrier reached before the outcome window expired
-0.50  deep encounter through the far channel boundary
```

Candidates need at least eight matured observations in the current direction,
with at least 50% favorable outcomes across all of their matured encounters.
A new speed must beat both the incumbent and the fixed anchor by the switch
margin. The fixed anchor is also allowed to replace an inferior incumbent.
Low evidence or neutral direction returns the target to the anchor. Target
changes are spaced at least twelve bars apart. A multiplier EMA with period
eight gradually moves the **actual displayed channel's** smoothing speed
toward the selected target. It does not jump to the candidate's past values.

Consequently the displayed channel is a smoothly adapting EMA; it is not
identical to any fixed candidate during a transition. The separate replay
evaluation measures that actual displayed channel, including this difference.

On perfectly uniform range bars with matching high/low periods, the channel's
width stays equal to one bar's range, even while the common period adapts:
`EMA(High) - EMA(Low) = EMA(High - Low)`. Period adaptation changes lag and
placement in that case, rather than independently controlling width. Unequal
periods or varying bar ranges change this relationship.

## Strict real-time sequence

For bar `t`:

1. Trend context, candidate scores and active smoothing periods come from
   bars already completed before `t`.
2. Each tick previews the high/low/midpoint lines from the same committed
   state. Repeated ticks do not advance EMA history or train the optimizer.
3. At the close, the lines are committed once. Previously pending outcomes
   may mature, and the current encounter may enter the pending queue.
4. A new speed learned at this close affects bar `t+1` onward. The period used
   for `t` cannot change retroactively.

For a touch at bar 100 and an outcome horizon of three, bars 101, 102 and 103
must all close before its result becomes usable. The earliest affected
channel bar is 104. No earlier plot point is rewritten. Duplicate close
notifications are idempotent; backwards history requires a fresh calculation.
Different bars with identical timestamps remain separate range bars.

A gap greater than 60 minutes or a missing bar number resets EMA seeds,
learning, pending observations and warmup. `ResetGapMinutes = 0` disables the
time-gap reset; missing bar numbers still reset. Outcomes are not carried
across those resets. Current-bar lines move as highs/lows develop; rejection
dots appear only at the completed close.

With unequal high/low periods, the raw EMAs can cross. The plotted channel
uses their maximum as its upper boundary and minimum as its lower boundary.

## Inputs

| Input | Default | Meaning |
|---|---:|---|
| `HighEMALength` | 8 | High EMA anchor period |
| `LowEMALength` | 8 | Low EMA anchor period |
| `MidpointEMALength` | 24 | Fixed midpoint EMA period |
| `EnableAdaptation` | true | False gives fixed anchor EMAs |
| `MinimumPeriodMultiplier` | 0.5 | Fast candidate bound |
| `MaximumPeriodMultiplier` | 2 | Slow candidate bound |
| `OptimizationLookbackBars` | 400 | Rolling matured-evidence window |
| `OutcomeBars` | 3 | Full post-contact evaluation window and encounter spacing |
| `FavorableMoveRanges` | 1 | Favorable barrier distance |
| `AdverseMoveRanges` | 1 | Adverse barrier distance |
| `MinimumObservations` | 8 | Matured samples required per candidate/direction |
| `MinimumSuccessRate` | 0.5 | Favorable fraction required, including deep/unresolved encounters |
| `SwitchMargin` | 0.01 | Required utility-per-window-bar advantage; 4 utility points with window 400 |
| `MinimumHoldBars` | 12 | Minimum spacing between target changes |
| `AdaptationSmoothingBars` | 8 | Gradual effective-period adjustment |
| `TrendSlopeBars` | 3 | Completed midpoint slope lookback |
| `MinimumMidpointSlopeRanges` | 0.03 | Minimum absolute slope, average ranges per bar |
| `EfficiencyLookbackBars` | 12 | Prior-close net/path movement lookback |
| `MinimumEfficiency` | 0.2 | Minimum directional efficiency, 0..1 |
| `ResetGapMinutes` | 60 | Reset threshold; 0 disables time-gap resets |
| `ShowPullbackMarkers` | false | Completed rejection dots |
| `PrintAdaptationChanges` | false | Current effective periods and next targets in output window |

## Replay findings

The production engine was replayed chronologically over **52,890 MESU26 bars**
(August 2–September 11, 2026) and **146,558 MYMU26 bars** (August 10–September 16,
2026). Only raw OHLC, timestamps and bar numbers were read; exported EMAs,
signal flags and forward-outcome columns were ignored. The exports primarily
contain five-tick range bars, with some residual/gap bars; their actual OHLC
was retained rather than replaced with idealized uniform bars. Source clock
conventions were retained without timezone
conversion. This is previously used research data, not a new untouched holdout.

The following is the later chronological segment, starting August 24. All
comparisons use the same trend context, full outcome windows and encounter
spacing. “Favorable” means the one-range favorable barrier was reached before
the one-range adverse barrier within three following bars; it is not a trade
win rate. Inside-contact counts exclude deep penetrations.

| Dataset / channel | Inside contacts | Favorable fraction | Favorable / 1,000 ready bars | Deep encounters | Utility |
|---|---:|---:|---:|---:|---:|
| MES adaptive | 813 | 51.54% | 16.39 | 2.98% | 51.50 |
| MES fixed 8 | 809 | 52.04% | 16.47 | 2.88% | 59.25 |
| MES fixed 4 | 546 | 52.20% | 11.15 | 5.54% | 31.25 |
| MES fixed 16 | 572 | 51.57% | 11.54 | 3.70% | 40.00 |
| MYM adaptive | 2,962 | 55.71% | 16.49 | 7.41% | 341.00 |
| MYM fixed 8 | 3,005 | 55.08% | 16.54 | 7.20% | 313.75 |
| MYM fixed 4 | 2,259 | 57.15% | 12.91 | 9.20% | 285.00 |
| MYM fixed 16 | 2,214 | 56.50% | 12.51 | 7.01% | 281.75 |

The adaptive version modestly improved the MYM utility/precision proxy but
did not increase favorable-encounter density; fixed 8 did slightly better on
the later MES segment. Faster does not automatically mean more useful
contacts: fixed 4 had substantially fewer inside encounters in these exports.
The optimizer usually retained the anchor. Mean effective periods in the
later segments were 8.10 (MES) and 8.15 (MYM).

These differences do not establish statistical significance or executable
profitability. Encounters are not independent trades; no fills, spread,
commissions, slippage or intrabar trading sequence have been simulated.
Further evaluation should preserve these defaults and use fresh sessions
rather than repeatedly tuning against these same exports.

Machine-readable counts and source hashes are in
[adaptive_channel_comparison.json](../analysis_output/adaptive_channel_comparison.json).
The [long](../analysis_output/adaptive_channel_long_preview.png) and
[short](../analysis_output/adaptive_channel_short_preview.png) previews show
the first qualifying adaptation after August 24 in each direction, including
what happened afterward. Example selection did not inspect future outcomes.
They deliberately do not imply that a directional selection predicts the
next move.

## Reproduce

```bash
python3 tools/check_high_low_midpoint_optimized.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'

python3 tools/check_high_low_midpoint_optimized.py \
  --replay /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-09-13_122732.csv \
  --output /tmp/adaptive_channel_mes.csv

python3 tools/check_high_low_midpoint_optimized.py \
  --replay /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-09-19_161814.csv \
  --output /tmp/adaptive_channel_mym.csv

python3 tools/analyze_adaptive_channel.py \
  /tmp/adaptive_channel_mes.csv /tmp/adaptive_channel_mym.csv \
  --source-data \
    /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-09-13_122732.csv \
    /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-09-19_161814.csv \
  --output analysis_output/adaptive_channel_comparison.json

# Requires matplotlib; saved PNG and SVG use the actual replayed channel.
python3 tools/plot_adaptive_channel.py /tmp/adaptive_channel_mes.csv \
  analysis_output/adaptive_channel_long_preview.png --direction long
python3 tools/plot_adaptive_channel.py /tmp/adaptive_channel_mes.csv \
  analysis_output/adaptive_channel_short_preview.png --direction short
```

The check script executes the actual production engine in an isolated C#
harness. Checks cover fixed EMA arithmetic, high/low symmetry, bounded periods,
following-bar-only learning, full outcome maturation, first-passage scoring,
selection hysteresis and anchor fallback, unchanged historical prefixes,
repeated tick previews, duplicate closes, gap resets and identical-timestamp
bars. It passed **190,276 assertions** and the full study compiled against the
installed MultiCharts assemblies. Chart rendering and platform live-event
delivery still require visual verification after importing the indicator.
