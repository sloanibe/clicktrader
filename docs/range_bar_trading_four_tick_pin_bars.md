# Legacy 4-tick pin-bar watch

Ctrl+left-click now arms/disarms the [24 EMA bounce strategy](range_ema24_bounce.md#rangebartrading-signal).
It switches off pin-bar and 8 EMA setups when arming. F1-click still toggles
the general pin-bar setup. The dedicated four-tick projection engine is retained
internally, but no longer has a Ctrl-click activation path.

The remaining notes describe that legacy four-tick engine. Its permitted
chart sides are Ask buys and Bid sells, with strict 8/24 EMA ordering.

It operates independently of the F1/F2/F3 setup switches and does
not apply the legacy PB slope or minimum EMA-separation filters. It does
require strict live EMA ordering: 8 > 24 for buys, and 8 < 24 for
sells. The 50 EMA filter is temporarily disabled for this legacy watch.
Equal EMAs fail this rule. The immediately preceding range bar must
not have the opposite color: bullish or doji for buys, bearish or doji for
sells. Both checks run on every update and use the same cancellation path as
an invalid tail, leaving the watch armed. EMA bounce entries are suppressed
while this dedicated watch is active.

A forming lower-tail buy setup projects an entry at the current low plus
4 ticks. A forming upper-tail sell setup projects an entry at the current
high minus 4 ticks. The projection appears when the tail reaches 3 ticks
from the open (1-tick body), and moves to the open if it reaches 4 ticks
(0-tick body). Its label is `PB1 BUY/SELL` or `PB0 BUY/SELL`.

On every update, the tail must stay within the preceding bar's low for buys
or high for sells, and on the permitted side of the live 8 EMA. Exact contact
is allowed; penetration is rejected, with only numerical roundoff tolerance.
The opposite extreme must fit inside the projected bar. A completed bar must
close at the projected reversal boundary, rather than at the tail.

An invalid setup removes both projection guides and cancels its pending
entry. The watch stays armed for subsequent valid setups. Unfilled entries
expire when their bar changes. A confirmed entry fill consumes the armed
state. Entries use the signal's existing native stop-order submission and
protective-stop settings. A moving dashed stop preview uses that same distance before entry.

General pin-bar entries also recheck live shape, EMA, trend, and continuation
conditions on every update after qualification. If those conditions fail, the
working entry stop is cancelled before its local state and guides are cleared.
The armed direction persists so a later valid setup can stage automatically.

Pin-bar entry stop orders are recorded under the name `pin bar`. Manual Shift
entries are recorded as `manual`. The history indicator uses those entry names
for matching `P`/`M` labels; the entry cancellation and emergency paths recognize
both names as strategy orders.

Pin and Shift entries share a session-P&L profit rule: zero or positive P&L at fill gets a target one active chart range from the actual fill (4 ticks on 4-tick bars, 6 ticks on 6-tick bars, and so on). Negative P&L waits for a completed opposite-color close that is strictly profitable relative to the actual average fill (before costs and execution slippage). Losing and break-even opposite-color closes stay open until the protective stop or a later profitable opposite-color close. No recovery trailing stop is submitted. The protective loss stop remains active, including any automatic promotion to two ticks of permitted loss after one full range of favorable movement and while a color-close market exit awaits its fill, and the entry-time P&L category stays fixed for the trade.

All RangeBarTrading setups place a protective stop two range bars plus two
ticks from the actual average fill, regardless of session P&L. Four-tick
range bars use a ten-tick protective stop. The extra two ticks allow for the
typical bid-ask spread; they do not measure live spread. Positive explicit
stop settings may tighten this distance but cannot widen it. Break-even and
profitable trails may tighten normally. The legacy EMA opposite-color trail
retains its nine-tick minimum losing distance, with the separate protective
stop still active. This measures price movement, not elapsed bars. Stop
execution can slip beyond the stop price. Manual break-even clicks and
emergency flatten remain immediate overrides.

The active range must be 4 ticks, from the range input or completed-bar
measurement. Otherwise the watch remains armed with a HUD message explaining
that it requires a 4-tick range, and stages no pin entry.

Validation: `python3 tools/check_four_tick_pinbar.py` compiles the production
projection methods into a harness with recorded drawing/cancellation calls.
It covers both directions, changing tails, boundary contact, penetration,
invalid shapes, completed bars, continued watching after invalidation, the
two-range-plus-two-tick protective cap, legacy trailing loss boundary, and profitable trailing exits.
