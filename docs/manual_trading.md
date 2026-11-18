# Manual Trading indicator

`ManualTrading.cs` is a MultiCharts .NET chart-side manual trade simulator. It draws and tallies hypothetical trades and never submits broker orders. Its annotations and profit-taking follow `RenkoManualTrading.cs`. Its protective stop is two chart ranges plus one tick from entry.

## Install and enter

Compile `ManualTrading.cs` as the **ManualTrading** indicator and add it to the ordinary range-bar price series. Hold **Up** and left-click a completed bar for a long, or **Down** and left-click for a short. The assumed entry is the clicked bar's exact closing price. Direction remains your manual choice.

For the automatic **two-ranges-plus-one-tick** protective stop, set **ProtectiveStopLossTicks = 0**. Existing chart instances can retain earlier input values after recompilation. `Contracts` defaults to one; set it to the simulated position size. The existing `RoundTripCostDollars` input remains an optional cost for the whole trade, deducted once after scaling gross P&L by Contracts.

Only one simulated position may be open at a time. Within a session, enter clicks in chronological bar order. Duplicate, overlapping, forming-bar, and wrong-data-series entries are rejected with a chart message. An earlier-session insertion is also rejected if its exit would alter a session already marked with later entries; this preserves those entries' original P&L mode and realized fills. Plain clicks do not remove trades in this indicator.

## Annotations

- A **white horizontal entry arrow** points right at the left edge of the entry candle, at the entry price.
- A **white horizontal exit arrow** points left at the right edge of the exit candle, at the assumed fill price, including any color-exit slippage.
- A dashed connector joins entry to exit: green for a nonnegative price result in the trade direction, red for a price loss. Labels separately include the configured cost.
- An open trade shows a red dashed protective-stop line. That line disappears on exit.
- After closing, bold **black** labels show `Trade` dollar P&L and the running session `Total`. Long labels are above the exit bar's high; short labels are below its low. They are centered on the exit bar and offset outside the tail.

The custom chart renderer uses each bar's exact chart index for horizontal placement, so bars sharing a timestamp remain separate. Arrows are drawn with white geometric shapes; their positions redraw with scrolling and zooming. Open trades have no realized dollar label.

## Exit rules

Select **TakeOneBarProfitWhenFlat** in the indicator inputs. It defaults to
**true**, retaining the existing early-profit behavior. Here, "flat" means zero
realized session P&L, within half a cent. Set it to **false** to let every trade
run under the profitable opposite-color close rule, regardless of session P&L.
The protective stop remains active in both settings.

The exit mode is fixed from the option and realized session net P&L available
**at entry**:

| TakeOneBarProfitWhenFlat | Realized session P&L | Profit-taking rule |
|---|---|---|
| true | Zero, within half a cent | Target one full chart range from entry, on a price touch |
| true | Positive or negative | First later completed opposite-color bar whose close is profitable relative to entry |
| false | Any amount, including zero | First later completed opposite-color bar whose close is profitable relative to entry |

The range size comes from the most common positive high-low range among the entry bar and up to 19 preceding completed bars. Ties favor the most recent size. It is locked at entry, without reading later or forming bars. A four-tick chart therefore uses a four-tick target in the zero-P&L mode; an eight-tick chart uses eight ticks. An early opposite-color close does not exit target mode.

The default protective-stop distance is **two full chart ranges plus one instrument tick, measured from the entry price**:

```text
stopTicks = max(2 × inferredRangeTicks + 1, ProtectiveStopLossTicks)
longStop  = entryPrice − stopTicks × tickSize
shortStop = entryPrice + stopTicks × tickSize
```

It remains active in every session-P&L mode. The entry candle's tail does not determine this distance. `ProtectiveStopLossTicks > 0` can widen the automatic distance but cannot tighten it. Keep it at zero for the automatic rule. The Output entry message reports the inferred range, actual stop distance, and contract count.

| Range per bar | Stop distance from entry | Gross MES loss at exact stop, one contract |
|---|---|---|
| 4 ticks / 1 point | 9 ticks / 2.25 points | $11.25 |
| 8 ticks / 2 points | 17 ticks / 4.25 points | $21.25 |
| 16 ticks / 4 points | 33 ticks / 8.25 points | $41.25 |

For MES, each 0.25-point tick is $1.25 per contract ([CME product overview](https://www.cmegroup.com/education/courses/micro-e-mini-futures/micro-e-mini-futures-products-overview)). A $10 range at one contract is therefore two points, rather than four. These stop amounts precede costs and any worse gap/overshoot fill. The simulator uses the chart's actual instrument tick size, point value, inferred range and configured quantity, rather than hard-coding a dollar stop.


For a long, the opposite-color bar closes below its open; for a short, above its open. Dojis, same-color bars, and opposite-color closes at a loss or break-even keep the trade open. The running-mode color-exit condition matches the actual `RangeBarTradingV3` signal: profitability is checked before slippage and costs, using the existing one-millionth-of-a-tick tolerance. A losing trade may recover and exit on a later profitable opposite-color close. A forming bar can touch the stop or target, but cannot trigger a color exit.

**Color exits apply exactly two ticks of adverse slippage:**

- Long fill = opposite-color close **minus two ticks**.
- Short fill = opposite-color close **plus two ticks**.

A close one tick in profit therefore becomes a one-tick loss after slippage. Exit arrows, connectors, Trade dollars, and subsequent session P&L mode use the adjusted fill. The two-tick amount is fixed in instrument ticks, independent of chart range size.

Targets fill at the target price. Stops fill at the stop, or at a worse opening/latest price if the market gaps or trades through it; there is no additional blanket two-tick deduction on targets or stops. On completed historical bars touching both target and stop, the stop takes priority because OHLC cannot establish intrabar order. A historical color-exit bar touching the stop also exits at the stop first. On incoming live updates, the latest price is checked, including the first tick of a new bar. These are assumed simulation fills.

## Dollars and sessions

`Trade = round(direction × (exitFill − entry) × Bars.Info.BigPointValue × Contracts − RoundTripCostDollars, 2)`.

`Total` accumulates closed Trade values in exit-bar order, with entry-bar order breaking ties. Symbol point value comes from the platform configuration; unavailable values display N/A. Entry-mode selection excludes exits later than the selected entry bar. Both winning and losing color exits include slippage in the realized balance before the next entry's mode is chosen.

The session boundary remains **06:30 chart time** by default, controlled by `SessionStartHour` and `SessionStartMinute`. Results belong to the session of the **exit**, matching RenkoManualTrading's realized-day accounting. A position crossing the boundary retains its original exit mode and stop, then tallies into its exit session. There is no automatic session-end flatten.

Historical clicks replay subsequent completed bar snapshots immediately. An unresolved trade continues on new chart updates. Full recalculation, reload, or removal clears manual marks; entries are not persisted. Adding a later entry preserves the assumed fills already recorded for previous trades.

## Verification

Run:

```bash
python3 tools/check_manual_trading.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'
```

The harness extracts the actual ManualTrading production methods and chart renderer. It also compares running-mode color-exit decisions directly against the production RangeBarTrading signal across long/short, forming/completed bars, profitable/break-even/losing closes, and dojis. It checks ManualTrading's range-based stop distances separately, then compares completed-bar exit mechanics against the actual RenkoManualTrading production exit methods with the same supplied stop across long/short, multiple chart ranges, positive/negative/zero session P&L, and randomized OHLC paths. Regression cases verify that a $7.50 adverse move on an eight-tick MES range stays open, two full adverse ranges stay open, and the additional tick exits at a $21.25 gross loss on one contract. Additional checks cover marginal-profit slippage, target/stop/gap priority, partial bars and first live ticks, duplicate closes, costs/quantity, exit-session totals, future-data exclusion, and bars sharing timestamps. The actual renderer is also exercised on bitmaps to check white arrow geometry, zoomed placement, black labels outside the exit tails, and active-stop removal.

Option checks cover both settings for long/short and negative/zero/positive
session P&L: target fills when enabled at zero, running beyond one-range profit
when disabled, subsequent color-exit slippage, retained protective stops, and
mode selection fixed per entry.

**13,047 assertions passed**, and the complete indicator compiled against the installed MultiCharts.NET assemblies. Scrolling, live chart rendering, and keyboard/mouse event integration still need a chart check in MultiCharts.
