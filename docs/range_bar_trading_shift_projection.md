# Shift-click trade projection

In `RangeBarTrading.cs`, Shift+Left Click stages a manual entry at the projected range-bar completion price, matching pin-bar entries. A 4-tick buy entry is the live low plus 4 ticks; a sell entry is the live high minus 4 ticks. `ShiftProjectionRequireOneTickConfirmation` defaults to `false` and applies to both manual and pin-bar entries on all range sizes. When `true`, buy entries add one tick above the boundary and sell entries subtract one tick below it. Entry guides and projected stop/target guides use the resulting entry price. The entry line stays green; a gray dashed guide shows the protective stop two ranges plus two ticks against the entry. When shared session P&L is zero or positive, another gray dashed guide shows a profit target one active chart range from entry in the trade direction. When session P&L is negative, the fixed target guide is removed. Both guides follow the projected entry.

Starting a valid Shift entry explicitly disarms automatic pin-bar and EMA entries, including the 24 EMA bounce watch. The HUD shows `MANUAL | SHIFT ENTRY BUY/SELL`. A second Shift-click cancels all tracked working orders owned by this strategy and flattens its position, including when the entry has already filled or the broker sees the fill before the signal does. The chart stays in kill mode to handle a fill racing the cancellation and shows `UNARMED` once flat. Expiration or invalidation also leaves automation unarmed. Control-click is required to arm the 24 EMA bounce watch again.

Shift entry stop orders use the recorded name `manual`; pin-bar entries use
`pin bar`. `RangeBar-TradeHistory` uses the entry's recorded name for `M` or `P`
labels on both endpoints. Existing unnamed/shared-name history keeps `T` labels.

Shift and pin-bar trades latch the session P&L category at entry. Zero or positive P&L receives a one-range limit target (4 ticks on 4-tick bars, 6 ticks on 6-tick bars, and 8 ticks on 8-tick bars); negative P&L receives no fixed target and takes profit on a completed opposite-color close. This category stays fixed through the trade and is independent of F4.

Recovery color exits require a completed bearish close for longs or bullish close for shorts, strictly profitable relative to the actual average fill. Break-even and losing opposite-color closes do not trigger a color exit; the active protective stop remains in place, including any two-tick-loss break-even promotion; a later profitable opposite-color close can still exit. Forming bars, dojis, and same-color bars cannot trigger the color exit. Profitability uses price before fees and execution slippage. The entry bar cannot trigger a color exit. Recovery evaluates real-time completed bars even when the next chart bar already exists. It submits one dedicated `ColorCloseLong` or `ColorCloseShort` market exit request and keeps the protective stop active until flat. In intrabar mode the market order is sent on the next tick; the qualifying bar-close price is not a guaranteed fill price. `RECOVERY CLOSE CHECK` output records the side, entry price, bar open/close, and eligibility state to diagnose missed or delayed exits. There is no recovery trailing stop or five-tick activation requirement. Automatic break-even promotion is enabled in recovery as well as nonnegative sessions, and manual stop adjustments remain available.

When the entry fills, the projected guides are removed and the solid trade-control lines use the actual average fill price. With `ProtectiveStopLossTicks = 0`, the protective stop is two ranges plus two ticks for all setups; a positive value may tighten that distance, but cannot widen it. This limit applies to every setup and both trade directions, independently of session P&L.

Verify both long and short entries in MultiCharts with session P&L below, at, and above zero. Confirm moving previews, fill-based stop and target levels, no fixed target in negative P&L, profitable completed opposite-color exits in recovery, no color exit at a loss or break-even, and protective-stop execution, and preview cleanup on cancellation or fill. `python3 tools/check_four_tick_pinbar.py` exercises the production projection and session-profit helpers with recorded broker/drawing calls.

## Automatic range and stop settings

`RangeSizeTicks` and `ProtectiveStopLossTicks` both default to `0`. Automatic range mode measures completed chart bars, excluding the partial forming bar. Before a valid measurement is available, projections and entries wait and the HUD shows `WAITING FOR RANGE`. A positive `RangeSizeTicks` overrides the measured size; a positive `ProtectiveStopLossTicks` can tighten the automatic stop distance but is capped at two ranges plus two ticks. Existing chart instances may retain saved input values: set both to zero to enable automatic mode.

The automatic protective stop is placed `(2 × range ticks) + 2` ticks from the actual average fill price, below a long and above a short. The extra two ticks are a fixed allowance for the typical bid-ask spread, not a live spread measurement. Range sizes of 4, 6, 7, and 8 ticks therefore produce stops of 10, 14, 16, and 18 ticks. Stops are price-triggered; market execution may fill beyond the stop price. The projected stop guide uses the same distance from the projected entry.

Entry remains price-triggered. A long Shift entry on a 6-tick ask chart is a buy stop six ticks above the forming bar's low. It does not wait for the bar's displayed color to change. Shorts mirror this six ticks below the forming high. Verify these levels, the actual fill-based stop, startup without a completed bar, and explicit overrides in MultiCharts.

## Click feedback on bid and ask charts

Control-click and Shift-click check the event modifier, the live Windows modifier, and the physical key state. Both restore the HUD if it was hidden. Control-click selects and arms the 24 EMA bounce strategy for the chart's configured side even before a qualifying setup appears; entry lines appear only when a setup qualifies. Shift-click keeps the existing EMA gate: ask buys require EMA8 above EMA24, and bid sells require EMA8 below EMA24. A rejected Shift-click now displays the reason in the HUD for five seconds (EMA gate, unknown range, or an already open position). Control-click with an open position immediately disarms the signal, requests cancellation of tracked working strategy orders, and sends an emergency market close. This also applies when the broker reports a fill before the signal reflects it; kill mode continues the close request until flat.

For chart verification, confirm that `RangeBarTradingV3` is applied and enabled on each chart, with `IsAskChart = true` for ask and `false` for bid. Confirm the HUD's chart role, Control-click's armed status before qualification, and Shift-click's projection or blocked reason on each side. These checks require MultiCharts; the local harness verifies modifier decoding and accepted/rejected entry paths with broker calls recorded rather than transmitted.

## Pin-bar invalidation

Both pin-bar modes reject a buy pin whose live or projected low falls below the
immediately preceding bar's low, and reject a sell pin whose live or projected
high exceeds the preceding bar's high. Equal extremes are allowed. The legacy
mode also rejects unsupported pin shapes and completed bars that did not close
at the projected reversal boundary. Each evaluation clears the old candidate
before checking the current setup. Invalidation cancels a pending pin entry and
clears its preview while preserving the armed direction. The next bar is checked
against its own immediately preceding bar, including an invalidated pin.

## Automatic break-even from the actual fill

`AutoProtectiveStopOn1BarProfit` is enabled by default for all setups, including
manual, pin-bar, and EMA bounce trades, regardless of whether day P&L is negative,
zero, or positive. The live quote-side chart price must move one full chart range
in favor from the actual average fill. On a seven-tick chart, a long triggers at
fill plus seven ticks and a short at fill minus seven ticks. The trigger uses
ask-chart movement for longs and bid-chart movement for shorts; it does not add
the spread to those seven ticks or require seven ticks of executable profit.

At the trigger, the protective stop tightens to fill minus two ticks for a long,
or fill plus two ticks for a short. This fixed two-tick allowance represents the
assumed spread cost; "break-even" therefore permits a two-tick loss before fees
and execution slippage. No bar-close or additional-tick confirmation is required.
Tighter stops stay tighter, and a subsequent retracement cannot undo promotion.
Current chart price is used, so an earlier high/low before the fill cannot trigger
promotion. Recovering one range from an adverse extreme without reaching one
range of favorable movement from the fill does not qualify.

Existing profit targets and opposite-color profit exits remain active. Turning
the setting off disables automatic promotion. A deliberate click on the stop
uses the same two-tick loss allowance and does not require the favorable-move
trigger. Existing charts retain saved inputs, so verify that
`AutoProtectiveStopOn1BarProfit` is true after reloading the signal.

## Persisted day P&L and the live position

The HUD's `Day PnL` is today's history-based realized profit plus live open
profit. Realized P&L is matched from confirmed entry/exit fills by durable trade
ID, including quantity-weighted partial exits, and assigned to each exit's local
calendar date. Earlier daily files are included to find overnight entries.
Unmatched exits do not invent profits. The calculation deduplicates fills and
combines ask/bid and range scopes for the same broker profile, account, instrument,
and history stream. Different accounts or instruments remain separate.
Price-point results are converted to currency using the chart instrument's
`BigPointValue`; history-based realized totals are before fees. The `Open` amount
comes from MultiCharts' current position `OpenProfit`, refreshed on live chart
calculations. The same realized base is counted once across chart instances;
duplicate instances of one quote-side/range scope do not double-count open P&L.
The HUD shows `Day PnL`, `Realized`, and `Open` separately.

Signal reloads restore the saved realized total. The background worker loads
and refreshes the history snapshot (normally every 500 ms, also invalidated by
fills); chart/order threads perform no file I/O or waits. Until the initial or
post-fill snapshot is current, the HUD shows `LOADING HISTORY` alongside the
live open amount, and a new entry waits rather than assuming zero day P&L.
The freshly loaded total is latched before entry submission so existing positive
versus negative day-P&L trade-management rules use the persisted base. An active
trade keeps its entry-time category as before. At midnight a new local-calendar
day starts; overnight exits are credited when realized, and live open profit
continues to update. Deleting history removes the realized baseline it contained;
only recorded fills can restore that baseline.

## Deliberate stop/target clicks

Plain left-click activates the protective-stop or profit-target control only
within one quarter of a tick of the visible line's price and inside its actual
short horizontal segment. Time and absolute bar bounds both apply, including
when multiple range bars share a timestamp. Clicks elsewhere at the same price,
on another data stream, or on an absent/stale control do nothing. Clicking the
stop moves it toward entry with two ticks of permitted loss; target
selection still uses a second click to choose its new price. Ordinary panning
outside the short controls no longer activates them through the former five-tick
price band. Automatic break-even logic is independent of chart clicks.
