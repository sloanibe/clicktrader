# Shift-click trade projection

In `RangeBarTrading.cs`, Shift+Left Click stages a manual entry at the projected range-bar completion price, matching pin-bar entries. A 4-tick buy entry is the live low plus 4 ticks; a sell entry is the live high minus 4 ticks. `ShiftProjectionRequireOneTickConfirmation` defaults to `false` and applies to both manual and pin-bar entries on all range sizes. When `true`, buy entries add one tick above the boundary and sell entries subtract one tick below it. Entry guides and projected stop/target guides use the resulting entry price. The entry line stays green. A gray dashed guide shows the protective stop two ranges plus two ticks against the entry. When the one-range target applies, another gray dashed guide shows its price. Both guides follow the projected entry.

Starting a valid Shift entry explicitly disarms automatic pin-bar and EMA entries, including the 24 EMA bounce watch. The HUD shows `MANUAL | SHIFT ENTRY BUY/SELL`. A second Shift-click cancels all tracked working orders owned by this strategy and flattens its position, including when the entry has already filled or the broker sees the fill before the signal does. The chart stays in kill mode to handle a fill racing the cancellation and shows `UNARMED` once flat. Expiration or invalidation also leaves automation unarmed. Control-click is required to arm the 24 EMA bounce watch again.

Shift entry stop orders use the recorded name `manual`; pin-bar entries use
`pin bar`. `RangeBar-TradeHistory` uses the entry's recorded name for `M` or `P`
labels on both endpoints. Existing unnamed/shared-name history keeps `T` labels.

Shift and pin-bar trades latch the realized session P&L category at entry. Zero P&L, or a positive balance smaller than the dollar value of one range at the strategy's entry size, receives a one-range limit target. The category stays fixed through the trade and is independent of F4.

With a realized session loss or at least one range banked in profit, the first completed opposite-color bar
after entry triggers a market exit if its close remains profitable relative to
the actual average fill after the two-tick spread estimate and before fees.
For longs this is a red close on the ask chart. For shorts it is a blue close on
the bid chart. MultiCharts submits the market exit on the next tick under IOG.
The fill can differ from the simulated close. The native protective stop remains
active until the position closes.

When the entry fills, the projected guides are removed and the solid trade-control lines use the actual average fill price. Shift and pin-bar trades use the same two-range drawdown rule as ManualTrading in either session P&L mode.

Verify both long and short entries in MultiCharts with realized session P&L below, at, and above zero. Confirm moving previews, fill-based stops and targets, a market exit triggered by the first profitable opposite-color close when letting the trade run, protective-stop execution, and preview cleanup on cancellation or fill. `python3 tools/check_four_tick_pinbar.py` exercises the production projection and session-profit helpers with recorded broker and drawing calls.

## Automatic range and stop settings

`RangeSizeTicks` defaults to `0`, which measures completed chart bars. Before a valid measurement is available, projections and entries wait and the HUD shows `WAITING FOR RANGE`. A positive `RangeSizeTicks` overrides the measured size. For EMA entries, a positive `ProtectiveStopLossTicks` can tighten the initial stop. Its default of `0` uses two ranges plus two ticks.

For Shift and pin entries, the native stop starts `(2 × range ticks) + 2` ticks from the actual average fill. On subsequent chart ticks it trails the best estimated exit quote by two ranges, using the range size at entry. Longs estimate the bid by subtracting two ticks from the ask chart price. Shorts add two ticks to the bid chart price. On a 7-tick chart, a 7-tick favorable move corresponds to a 5-tick realizable gain and a stop 9 ticks behind the fill. The stop can tighten up to break-even. The solid red line and HUD show the working stop price. Native execution can fill beyond the stop price.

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

## EMA automatic break-even and manual override

`AutoProtectiveStopOn1BarProfit` applies to EMA bounce trades and is enabled by
default. The live quote-side chart price must move one full chart range
plus two spread ticks in favor from the actual average fill. On a seven-tick
chart, a long triggers at fill plus nine ask ticks and a short at fill minus
nine bid ticks.

At the trigger, the protective stop tightens to fill minus two ticks for a long,
or fill plus two ticks for a short. This fixed two-tick allowance represents the
assumed spread cost; "break-even" therefore permits a two-tick loss before fees
and execution slippage. No bar-close or additional-tick confirmation is required.
Tighter stops stay tighter, and a subsequent retracement cannot undo promotion.
Current chart price is used, so an earlier high/low before the fill cannot trigger
promotion. Recovering one range from an adverse extreme without reaching one
range of favorable movement from the fill does not qualify.

A dashed orange line labeled `BREAK-EVEN LEVEL (-2T)` appears once the
position moves one full range plus two spread ticks in its favor. It stays visible on a retracement
and shows the two-tick-loss level. The solid red line shows the active stop,
which can be tighter.

A deliberate click on the stop can tighten it to the two-tick loss level for
any entry setup. The manual action can also be used before the automatic
trigger and preserves a tighter stop.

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
The freshly loaded realized P&L is latched before entry submission to choose
the trade's exit mode. An active trade keeps its entry-time category.
At midnight a new local-calendar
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
