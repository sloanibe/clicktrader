# 8 EMA recovery study

Agreed for research on December 13, 2026. The baseline keeps contract count fixed. Daily loss limits remain an open question. No change to the labeler or live sizing.

## Exit rule

Once a trade has moved into profit, exit on the first completed opposite-color bar whose exit would leave that individual trade at break-even or better. For a long, check red closes. For a short, check blue closes. Ignore a losing opposite close and evaluate subsequent opposite closes. The protective stop stays active. Apply this in recovery even if the morning still shows a loss. An earlier filled daily target ends the session immediately.

For bar-based review, show the gross close price and distinguish it from an executable fill. Report whether slippage and costs would turn the trade negative. Do not count a later move after exit or assume a target was filled from the bar alone.

## Review data

Keep the user's setup decision, labeler prediction and simulated outcome separate. For each recovery candidate record the signal ID, entry time and price, side, prior session result, eligibility and reason for any skip. Keep hypothetical trades after the morning ends separate from the morning tally.

Record maximum favorable and adverse movement in ticks with timestamps and the order in which the stop and targets were reached. Track movement before each exit separately from later movement. Flag ambiguous intrabar ordering for tick replay or report both bounds. A price touch alone does not establish a fill.

## Comparisons

Start with the same chronological signal stream, seven-tick initial target and 14-tick stop. Evaluate eligibility using information available at signal time. Each simulation skips signals while its own position is open. Replay subsequent eligible signals even on days the original review ended early, marking missing decisions as unknown.

- Stop after the first loss as a control.
- Keep size fixed and compare recovery targets of 7, 14 and 21 ticks. Test a trailing exit separately after defining its activation and trail distance.
- Simulate a single capped increase from one to two contracts with an 11-tick target, then stop for the day. No further increases.
- Compare B-or-better with A-or-better recovery eligibility. Keep user and model grades distinct.
- Compare ending at net break-even with ending at the original daily goal. Test a two-consecutive-loss cutoff and a predefined daily dollar loss limit. Specify the limit and session cutoff before replay. Skip entries whose planned risk exceeds the remaining budget.

Report results after per-contract commissions and slippage, with separate fill assumptions and a common risk budget. Compare profitable mornings, recovery to break-even, recovery to goal, average daily net result, worst day, maximum drawdown, losing streaks, time in recovery and exposure after losses. Report counts and unresolved cases. Freeze rules before testing on untouched mornings.

## Replay checks

- November 10, #116 and #117 followed by #119–121. Check consecutive losses and size caps.
- November 19, #273 then #274. Check recovery under multiple exits.
- November 20, #337 then #340. The short from 7162.00 moved 11 ticks against entry before reaching 7156.50, 22 ticks favorable. A 21-tick target had one tick of clearance. Distinguish gross movement from net recovery.
- November 20 fallback with equal size and gross bar-close fills. If #340 missed the daily target, its first eligible opposite close was 7158.25 (+15 ticks), leaving +1 after #337. On #341 the first red close was a loss (-4 ticks), so skip that exit. The remaining six ticks to the daily goal were reached at 7183.00. If the target did not fill, the eligible red close at 06:48:19.980 was 7182.25 (+3 ticks), leaving +4 for the morning.

These reviewed mornings are development examples. Recovery fills and net daily outcomes remain unconfirmed.


## Reverse Martingale simulations — pending

Research only. Keep current sizing fixed. Test whether wins cluster within a morning or across mornings, using separate simulations for each.

- Across mornings, preserve the one-and-done rule and size the next morning using only prior completed session results.
- Within mornings, compare continued trading at fixed size with continued trading at variable size on identical eligible signals. Also compare both to stopping at the daily goal, so the effect of taking extra trades is visible.
- Compare fixed contracts, capped doubling, gradual increases and increases funded by realized gains. Reset after a loss. Specify the cap, profit giveback limit, treatment of flat trades and daily risk budget before replay.
- Compare net performance at matched risk and exposure, drawdowns, worst days and profit surrendered after streaks. Include costs, preserve the opposite-color exit, and check results on untouched days. Keep missing post-goal reviews distinct from skips.

## Entry timing and execution — pending

Separate signal quality from entry feasibility. Compare the signal-close baseline with delayed manual and automated entries using timestamped bid/ask or execution data. Start delay at confirmation. Measure setup duration separately. Recalculate exits from the simulated fill, record missed entries and costs, and report results by opening time and bar speed. Use observed latency distributions where available. Flag bar-only estimates as unverified.

November 25 check: #522 took 2.036 seconds from blue close to red confirmation. The following two bars reached eight favorable ticks within 1.924 seconds. #523 is an alternate if #522 was missed. Count the morning once per scenario.

## Three-bar review — November 30 at 06:42:35.672

Keep V3 frozen. Compare the strict three-bar R rule with a research-only variant retaining all conditions except the 50-bar minimum (including the shared nonnegative floor). Stratify by 50-bar clearance of at least 10, 0–9, and below zero. Keep the 30-bar minimum of 10 ticks. The user compared this example to #603. The short from 7336.50 cleared the 30-bar low by 18 ticks but missed the 50-bar low by two ticks. It crossed 7334.75 on the second bar before the opposite close. No morning tally change.

On November 2–27 the isolated gross +7/-14 replay found 10 targets and 3 stops for the strict group, 2 targets in the 0–9 group and no negative-clearance examples. November 30 motivated the hypothesis and must be excluded from independent testing of this change.
