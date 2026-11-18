# RangeEMA24Bounce

Visual-only indicator using close-based 8 and 24 EMAs. Signals are evaluated
only when a range bar completes. `ShowDisplay` controls purple up arrows for
longs, two ticks below the signal bar's low, and down arrows for shorts, two
ticks above its high, plus `24` labels. Arrows appear at signal completion and
are anchored by bar number so bars sharing timestamps remain distinguishable.
There is no point/circle plot or wait for the following bar.

## Signal rules

All lookback windows include the completed signal bar. Each EMA slope reading
is `atan2(EMA[back] - EMA[back + 3], 3 * tickSize)` in degrees. The indicator
averages five such angles for the 24 EMA and checks for at least one qualifying
angle among the last seven readings for the 8 EMA. It does not calculate a single
five-bar endpoint angle.
Separation is the average absolute 8/24 distance in ticks over those same bars.
Ten completed fast EMA values and eight completed slow EMA values are required for these calculations.

A bullish signal requires:

- At least one 8 EMA slope of +18 degrees or more within the last seven bars.
- Five-bar average 24 EMA slope at least +20 degrees.
- Five-bar average separation at least three ticks, reduced to two ticks
  when the signal bar's current 8 EMA slope is at least +20 degrees.
- Current 8 EMA above the 24 EMA.
- Signal range intersects the current 24 EMA or comes within one tick of it.
- Signal close strictly above the current 24 EMA.
- Bullish body: signal close strictly above its open.

Bearish signals reverse direction: at least one 8 EMA slope at most -18 degrees
in the last seven bars and a five-bar average 24 EMA slope at most -20 degrees,
current 8 below 24, intersection or a near touch within one tick, and signal close
strictly below the current EMA and strictly below its open (bearish body).
The bearish average-separation minimum is reduced from three to two ticks only
when the current 8 EMA slope is at most -20 degrees.

Zero-body bars are excluded. There is no 50 EMA filter, mandatory individual-bar
slope minimum, or virtual-trade lock. Each qualifying bar can
produce a signal. EMA conditions establish the trend; contact and a directional
close identify its bounce. There are no separate preceding-bar price conditions
or required preceding candle patterns. Completed-bar OHLC does not reconstruct
the exact intrabar path.

`RangeBarDiagnostic` retains its earlier bounce rules. Its exported slope and
separation measurements remain useful, but its `Ema24Bounce` flag does not
represent this updated indicator.

## RangeBarTrading signal

The signal's 24 EMA bounce mode uses the same qualification engine.
Ctrl+left-click enables and arms this setup for the chart's side (Ask buys,
Bid sells), switches off the pin-bar and 8 EMA setups, and replaces any pending
manual entry. The HUD shows `ARMED | 24 EMA WATCH BUY/SELL` while waiting.
A second Ctrl+left-click disarms and cancels any pending entry; another click
re-arms it. During an open position, Ctrl-click immediately invokes the same
cancel-and-flatten path as Esc/F12: it disarms automation, clears pending entry
state, requests cancellation of all tracked working strategy orders, and sends
a market close for the broker-reported side (falling back to the signal side
when broker position data is unavailable). Kill mode continues requesting the
close on live updates until the position is confirmed flat. A broker-reported
fill also triggers this behavior before the signal has reflected that fill.

Arming can happen before a qualifying setup or EMA warmup; entry qualification
still requires the complete indicator rules. F2-click continues to toggle the
24 EMA setup's enabled state. The older 50 EMA fan, best-slope, current slow-slope,
and current-gap filters do not apply to this setup.

Entry timing remains a stop at the projected bounce-bar completion. The signal
computes the close-based 8/24 EMAs at that proposed completion price, then
checks the indicator's slope, average separation, touch, close-side, and strict
body rules against the projected bar. Actual price must have reached the
one-tick EMA contact zone before an entry candidate becomes actionable.
Qualification is refreshed on each update, and a pending 24 EMA order is
cancelled if it stops qualifying. Arming, chart-side routing, and existing
trade management still govern execution.

The projected entry also carries gray dashed exit guides. The stop is the
same protective distance used at fill: at least nine ticks and at least two
chart ranges plus one tick; a wider `ProtectiveStopLossTicks` setting is honored.
In F4's `5T PROFIT` mode, the target is five ticks beyond the projected entry.
In `LET RUN` mode (the default), there is no fixed target guide. This uses the
EMA profit setting, independent of the pin/manual session-P&L target rule.
Both guides move with the projected entry, are refreshed immediately when F4
changes mode, and are cleared with the setup on invalidation, disarm, chart
switch, or fill. Actual trade-control lines then use the actual fill price.

The indicator itself continues to mark completed bars only. A projected entry
can fill before bar-close confirmation, so intrabar fills and historical arrows
are not guaranteed to correspond one for one. The checks below verify rule
parity, completed-range-bar decisions, and the live staging/cancellation gates;
they do not submit orders or install either study on a live chart.

## Validation

Run production-rule and signal integration checks and optionally compile both studies against
installed MultiCharts assemblies:

```sh
python3 tools/check_range_ema24_bounce.py --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'
```

Import/recompile the updated `RangeEMA24Bounce.cs` in MultiCharts and recalculate
the chart to see the new signals. Import/recompile `RangeBarTrading.cs` as well to apply the signal update. No
live chart installation is performed by the validation command.
