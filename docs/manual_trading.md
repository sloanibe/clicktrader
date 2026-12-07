# Manual Trading indicator

`ManualTrading.cs` is a MultiCharts .NET chart-side manual trade simulator. It draws and tallies hypothetical trades and never submits broker orders.

## Install and enter

Compile `ManualTrading.cs` as the **ManualTrading** indicator and add it to the ordinary range-bar price series. Hold **Up** and left-click a completed bar for a long, or **Down** and left-click for a short. The assumed entry is the clicked bar's exact closing price. Direction remains your manual choice.

`Contracts` defaults to one. Set it to the simulated position size. `RoundTripCostDollars` is an optional cost for the whole trade, deducted once after scaling gross P&L by Contracts.

Only one simulated position may be open at a time. Within a session, enter clicks in chronological bar order. Overlapping, forming-bar, and wrong-data-series entries are rejected with a chart message. An earlier-session insertion is also rejected if its exit would alter a session already marked with later entries. This preserves those entries' original P&L mode and realized fills.

Left-click a marked entry bar to delete just that simulated trade. The simulator updates the running P&L and CSV using the remaining trades' recorded fills. It removes supported drawing objects with an anchor on that bar, including an arrow added by the click's drawing tool. Session Navigator's day breaks stay visible.

On your simulation chart, hold **F12** and **left-click** to clear all ManualTrading marks and the chart's trendlines, text, arrows, and rectangles. This includes drawings added by hand and drawing objects created by studies. Session Navigator's day-break lines and date labels stay visible. The shortcut discards any open simulated trade and resets the indicator's P&L for all sessions to zero. You can immediately mark a new trade on any completed bar. For other drawing types, use the chart's **Remove All Drawings** command, which also removes Session Navigator markers.

## Annotations

- The **horizontal entry arrow** points right at the left edge of the entry candle, at the entry price.
- The **horizontal exit arrow** points left at the right edge of the exit candle, at the assumed fill price. Both arrows are **dark blue for longs** and **red for shorts**.
- A dashed connector joins entry to exit: green for a nonnegative price result in the trade direction, red for a price loss. Labels separately include the configured cost.
- An open trade shows a red dashed line at the effective working stop. That line disappears on exit.
- After closing, bold **black** labels show `Trade` dollar P&L and the running session `Total`. Long labels are above the exit bar's high; short labels are below its low. They are centered on the exit bar and offset outside the tail.

The custom chart renderer uses each bar's exact chart index for horizontal placement, so bars sharing a timestamp remain separate. Arrow positions update as you scroll and zoom. Open trades have no realized dollar label.

## Exit rules

The simulator fixes the exit mode using its own realized day P&L at entry.

- **Zero P&L or less than one range banked in profit** places a one-range limit at the simulated fill plus one range for a long or minus one range for a short. The banked threshold is the dollar value of one range at the configured size after round-trip costs.
- **Negative P&L or at least one range banked in profit** lets the trade run from entry. The profit exit is the first completed opposite-color bar that leaves the trade profitable after the two-tick spread estimate and before configured fees. A long exits on a red close and a short exits on a blue close. The simulated fill is the bar's close adjusted for the spread. The protective stop can still trigger intrabar.
- **All trades** use a protective stop two ranges behind the best estimated exit quote since entry. The starting exit quote includes the two-tick spread estimate, so the initial stop is two ranges plus two ticks from the entry fill. The stop tightens as the best quote improves and is capped at the entry price so the profit rules govern while the estimated exit remains profitable. On a 7-tick chart, a best realizable profit of 5 ticks gives a stop at a 9-tick loss. This rule replaces the fixed stop override and automatic one-range break-even settings in ManualTrading.

Set `RangeSizeTicks` to match an explicit range on the live signal. At zero,
the simulator uses the latest measurable completed bar at entry. Run longs on
the ask chart and shorts on the bid chart. The simulator estimates the exit
quote two ticks below the ask or two ticks above the bid. A seven-tick target
therefore requires nine ticks of favorable chart movement and fills at a
seven-tick gain before fees. A stop can fill at a worse estimated quote on a
gap or a tick that trades through it.

Historical bars have no tick sequence. After evaluating the open, existing
stops take priority when both a stop and a target are touched in a snapshot.
The favorable extreme can then tighten the stop for the close and later
prices. A new stop is not triggered by the same bar's adverse extreme because
the order of those extremes is unknown. Live updates evaluate each observed
price against the working stop and tighten it when the best quote improves.

## Dollars and sessions

`Trade = round(direction × (exitFill − entry) × Bars.Info.BigPointValue × Contracts − RoundTripCostDollars, 2)`.

`Total` accumulates closed Trade values in exit-bar order, with entry-bar order breaking ties. Symbol point value comes from the platform configuration; unavailable values display N/A. Entry-mode selection excludes exits later than the selected entry bar. Simulated fills and configured costs feed the balance before the next entry's mode is chosen.

The session boundary remains **midnight chart time** by default, controlled by `SessionStartHour` and `SessionStartMinute`. Results belong to the session of the **exit**, using the simulator's own trades. A position crossing the boundary retains its original exit mode and stop, then tallies into its exit session. There is no automatic session-end flatten.

Historical clicks replay subsequent completed bar snapshots immediately. An unresolved trade continues on new chart updates. Full recalculation, reload, or removal clears manual marks and closes out the export for that run. Adding a later entry preserves the assumed fills already recorded for previous trades.

## Export trades for analysis

ManualTrading automatically saves accepted trades to `C:\rangebar_diagnostics\manual_trades`. Set `TradeExportDirectory` to use another folder, or leave it blank to disable export. MultiCharts Output prints the CSV path when the first trade is saved.

Each simulation run gets its own `ManualTrades_*.csv`. The file has one row per trade and updates as trades are accepted or closed, including historical clicks that replay directly to an exit. It records the contract, direction, entry bar and OHLC, entry and exit prices and times, exit reason, gross ticks per contract, and net dollars after configured costs. F12 preserves the previous run's file and marks its open trade as `Discarded`, with no exit fill or realized P&L.

For analysis of the chart conditions around each trade, pair the trade CSV with a RangeBarDiagnostic CSV from the same chart and time range. The diagnostic's **Alt+A + left-click** shortcut exports the full chart. The trade CSV includes chart-time timestamps and entry-bar OHLC to help align the files when range bars share a timestamp. `EntryBarIndex` and `ExitBarIndex` are zero-based chart indexes.

## Verification

Run:

```bash
python3 tools/check_manual_trading.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'
```

The harness exercises the production exit methods and chart renderer. It covers
both directions, all P&L modes, spread-adjusted limit fills, protective gap
fills, two-range givebacks, and profitable opposite-color closes in live calculation and historical replay.
