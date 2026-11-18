# 2-sec Momentum

Standalone MultiCharts.NET indicator for **ordinary two-second MES candles**.
Source: [`TwoSecondMomentum.cs`](../TwoSecondMomentum.cs).
PowerLanguage .NET class/study name: **TwoSecondMomentum**; main plot label:
**2-sec Momentum (ticks/bar)**.

Use the separate six-price-point range chart to decide direction and pullback
location. This study identifies a local rally/dip, its loss of velocity, and
a subsequent price-confirmed turn. Range-bar size is not a time interval and
does not determine this study's lookback. It does not read the range chart or
place orders. Defaults are initial engineering settings, not optimized entries.

## Install

1. In PowerLanguage .NET Editor, create a C# **Indicator** named
   `TwoSecondMomentum`. Replace the generated source with the entire
   `TwoSecondMomentum.cs` file and compile. There are no supporting C# files.
2. Add it to the ordinary **two-second candlestick chart**, in a separate
   subchart. The study rejects non-two-second and non-regular chart resolutions,
   including native Heikin Ashi and range bars. No Data2 is needed.
3. Keep **Update on Every Tick** enabled to see the muted live preview. The
   attribute supplies that default; verify the chart's study setting.
4. Choose `SignalDirection = -1` for short timing, `1` for long timing, or `0`
   for both. Both is the default. The direction choice is manual; it does not
   synchronize with the other chart.
5. Keep `RequirePriceConfirmation = true` initially. Alerts require both
   `EnableTimingAlerts = true` and the platform's indicator Alerts setting.

The oscillator plots remain in their pane. Drawing arrows and amber warning
dots explicitly target the symbol/price pane. Placement and alert delivery
still need verification inside a running MultiCharts chart.

## Read the display

- Blue line: smoothed signed velocity in **instrument ticks per two-second
  bar**. This is neither a probability nor a bounded overbought/oversold scale.
- Histogram: green for positive velocity holding/rising, red for negative
  velocity holding/falling, amber when either direction loses speed. Histogram
  color alone does not mean a rally/dip has qualified.
- Amber dot above price: a qualified upward pullback has slowed substantially.
  Amber below price is the mirrored downward-pullback warning. Matching dots
  appear on the velocity line. Warnings are completed-bar events, not arrows.
- Red down arrow: a qualified rally has stalled, velocity has become negative
  enough, and price has closed strictly below the previous candle's low.
- Green up arrow: the mirrored dip-to-upward-turn conditions.
- Green/red threshold lines: positive/negative turn thresholds. Each freezes
  for its own tracked setup; while idle it follows the current range baseline.
- Slate gray line/histogram: the forming candle's provisional velocity. It may
  reverse before close and cannot create a warning, arrow, or alert.

A sharp reversal can warn and print an arrow on the same completed candle.
An amber dot does not require the next candle to reverse, and many warnings
will not lead to an arrow. If the rally regains speed above its stall boundary,
the stalled state clears; another substantial slowdown can produce a new dot.

## Calculation

Use ordinary OHLC. With defaults:

```text
rawVelocity = (close - close[3]) / 3
velocity    = EMA(rawVelocity, 2)
plot        = velocity / instrumentTickSize

TR          = max(high - low, abs(high - previousClose), abs(low - previousClose))
baseline    = max(tickSize, mean(TR of the preceding 20 completed candles))
```

The current candle is excluded from its own baseline. Velocity is never divided
by a changing volatility measure: a baseline change cannot itself create a
velocity slowdown. Three bars span six seconds only on contiguous data.

The EMA is seeded from the first complete velocity window. Plots and setup
evaluation wait until the prior baseline is full and at least
`SmoothingLength` complete velocity samples have accumulated. With defaults,
this is normally bar 21, approximately 40 seconds after the first source bar.
The EMA seed can affect readings near the start of loaded history.

## Short setup state sequence

1. After warmup, velocity must transition from nonpositive to positive to
   start tracking a rally. A chart loaded halfway through a rally waits for a
   fresh positive episode. Capture the preceding range baseline as `setupScale`.
   The initial anchor is the lowest close in the preceding `VelocityBars`
   candles and the current candle. Track the lowest subsequent close, highest
   close, highest price, and peak positive velocity during this episode.
2. Qualify once both conditions hold while velocity remains positive:

   ```text
   highestClose - anchor >= max(MinimumExcursionTicks * tickSize,
                               ExcursionRangeMultiple * setupScale)
   peakVelocity          >= max(MinimumImpulseTicks * tickSize,
                               ImpulseRangeMultiple * setupScale)
   ```

   A positive episode that ends before qualification is discarded.
3. On a later completed candle, warn when velocity is falling and is at or below
   `peakVelocity * StallFraction`. A warning tracks weakness relative to this
   rally's own peak. No fixed stochastic overbought zone is required.
4. Once stalled, confirm a short when:

   ```text
   velocity <= -max(MinimumTurnTicks * tickSize,
                    TurnRangeMultiple * setupScale)
   close < previousLow                 # when RequirePriceConfirmation = true
   ```

   The price break and velocity condition must hold on the same completed bar.
   Price confirmation may arrive after the first negative-velocity reading.
5. Consume the setup after one arrow. A new positive-velocity episode and a new
   qualifying rally are needed for another short. Long rules are symmetric.

Setup thresholds use the scale captured at tracking start, including after
qualification and warning. A setup expires when more than `SetupExpiryBars`
candles have elapsed since its last new closing extreme. Fresh closing highs
refresh an upward rally's expiration. Expired state cannot restart within the
same still-positive velocity episode. Expiration therefore limits stationary
and delayed turns without limiting the duration of a progressing rally.

Disabling price confirmation tests a more responsive velocity-only arrow; it
still requires a prior qualified rally, stall, and opposite velocity threshold.
It is a separate trigger variant, not an established improvement.

## Inputs

| Input | Default | Purpose |
|---|---:|---|
| VelocityBars | 3 | Net-change window; three 2-second steps = six seconds |
| SmoothingLength | 2 | EMA period applied to velocity |
| BaselineBars | 20 | Prior completed true-range baseline |
| MinimumExcursionTicks | 4 | Absolute rally/dip size floor; one MES point |
| ExcursionRangeMultiple | 1.5 | Volatility-relative excursion floor |
| MinimumImpulseTicks | 0.5 | Absolute peak velocity floor, ticks per bar |
| ImpulseRangeMultiple | 0.25 | Volatility-relative peak velocity floor |
| StallFraction | 0.5 | Warn at half peak velocity or below, while weakening |
| MinimumTurnTicks | 0.25 | Absolute opposite velocity floor, ticks per bar |
| TurnRangeMultiple | 0.1 | Volatility-relative opposite velocity floor |
| SetupExpiryBars | 12 | Maximum candles without a fresh closing extreme |
| RequirePriceConfirmation | true | Require previous-low/high break at the close |
| SignalDirection | 0 | -1 shorts, 1 longs, 0 both |
| ShowLivePreview | true | Show muted provisional velocity |
| ShowPriceArrows | true | Draw confirmed arrows on the price pane |
| ShowPriceWarnings | true | Draw amber warning dots on the price pane |
| MarkerOffsetTicks | 2 | Arrow distance outside the signal candle |
| MaximumPriceMarkers | 1000 | Retain latest price drawings, dots and arrows combined |
| EnableTimingAlerts | false | Allow completed-turn alerts |

Velocity floors may be fractional ticks because they describe average movement
per bar, not an order price. Tick size comes from the chart's instrument settings.
Marker retention affects price drawings only; historical oscillator plots keep
their events. Recalculation deletes this instance's retained drawings and
reconstructs them from the loaded history.

## Completed bars and gaps

All setup transitions use completed candles. Each forming-bar preview is
calculated from the last completed state; repeated ticks cannot compound the
EMA or advance the setup. Duplicate close callbacks preserve that candle's
plots without duplicating price drawings or alert calls.

Any departure from consecutive two-second timestamps, or a skipped bar number,
clears velocity, baseline, and setups and requires fresh warmup. No missing
candles are invented. Backward timestamps, including clock/session changes,
also rewarm. Previewing a gap cannot mutate the committed state.

Arrows are placed on the confirmation candle, without backdating to the peak.
For identical source history and settings, completed results are fixed. Data
corrections, changed history/seeds, or inputs can change a full recalculation.
Platform alert settings govern historical/last-bar alert delivery; an engine
duplicate close cannot issue a second alert.

## Validation

Run the production-engine tests and full platform compilation:

```bash
python3 tools/check_two_second_momentum.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'
```

The harness compiles the engine extracted directly from the indicator source.
It tests mirrored rallies/dips, warnings before reversal, abrupt reversals,
price-confirmation and velocity-only variants, excursion and impulse floors,
frozen setup thresholds, expiry/rearming, direction filters, flat input,
velocity/EMA arithmetic, duplicate closes, intrabar independence, missing bars,
backward timestamps, and invalid inputs. Platform compilation checks the full
study's API calls, including cross-pane drawing overloads; it does not validate
the actual chart rendering or alert delivery.

On October 24, 2026, **3,335 checks passed** and the entire indicator compiled
against the installed MultiCharts.NET assemblies. A separate recorded-input
calculation check used 626,235 MESU26 **ask quotes**, forming 3,600 ordinary
two-second candles from June 29, 2026, 09:00–11:00 in the source file's
unverified clock. Defaults produced 74 short turns, 77 long turns, and 290
warning events. These are calculation counts with no range-chart eligibility
filter, fills, or outcome assessment; the source is quotes, not trade prices.

Reproduce that calculation check using the existing tick aggregation tool:

```bash
python3 tools/prepare_slingshot_tick_bars.py \
  /mnt/c/Users/mark/Desktop/tick_data/MESU26-Tick-Ask.csv \
  /tmp/two_second_momentum_ask_2s.csv --source-kind ask \
  --start 2026-06-29T09:00:00 --end 2026-06-29T11:00:00
python3 tools/check_two_second_momentum.py \
  --replay /tmp/two_second_momentum_ask_2s.csv \
  --output /tmp/two_second_momentum_ask_replay.csv
```

Optional ordinary-OHLC replay (MES tick size 0.25):

```bash
python3 tools/check_two_second_momentum.py \
  --replay /path/to/ordinary_two_second.csv \
  --output /tmp/two_second_momentum_replay.csv
```

Input headers are `Time,Open,High,Low,Close` or
`Time,RawOpen,RawHigh,RawLow,RawClose`; HA-only columns are rejected. Replay
outputs every candle, event, and the extreme-to-signal-close retreat in ticks.
This is a calculation check, not a synchronized range-chart backtest.

Before treating the arrows as useful entries, compare fixed settings on fresh,
prequalified six-point range-chart pullbacks. Measure confirmation delay in
price points, false turns, and executable outcomes with costs. This version
does not establish those results or choose a stop/target.
