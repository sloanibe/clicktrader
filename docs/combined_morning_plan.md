# Combined EMA and pin bar morning replay

The combined RangeBarEma8PinBarLabeler runs two independent paper replays alongside the original marker analysis. It submits no orders. The chart uses completed bars and the chart clock. The study used a seven-tick MES ask chart on Pacific time, with entries from 06:30 until just before 08:00. Open positions can finish later that morning.

## MESZ26 one-and-done baseline

From November 2 through December 11, 2026, 14 of 30 chart sessions (46.7%) reached the daily goal on the first simulated trade. All 14 reached the full +12 tick target. November 3 and November 26 had no entry, so the one-and-done rate among active mornings was 14 of 28 (50.0%). Nine mornings took two trades and five took three. Of the 14 mornings that went into recovery, 12 reached the daily goal. These counts come from the main replay in MorningPlan_MESZ26.csv.

## Read the chart

- **E1 A+ Open +12** identifies the original E1 signal, its grade and its net target. Targets do not reveal the outcome. Existing E and P numbers can have gaps because the chart hides skipped markers.
- **R2** and **R3** after the grade indicate the second and third entries that morning. Their targets bring the running day to +7. For example, after a −16 tick stop, the next target is +23. A scratch leaves +7 to earn. A signal on an exit bar can qualify.
- The lower-left **Morning SIM** summary counts all selected entries, mornings that reached +7 divided by mornings entered, and total realized ticks before commissions. An open or unresolved position contributes no estimated profit.
- Enable **ShowSkipped** to see every candidate and a reason. WaitEMA means a pin came before an eligible EMA. Breakout and Separation indicate failed thresholds. Goal, TradeLimit, RiskLimit, Overlap and Unresolved explain why the replay stopped or waited. Research identifies extra setup types outside the default test.
- **ShowTiming** adds trigger seconds when reliable. A **test14** tag indicates an alternate opening target in the comparison only. The main target remains +12. Six consecutive durations must be positive and within the same morning for this comparison.
- Disable **UseMorningPlan** to restore the earlier runner or fixed view. UseRunnerExit and TargetTicks apply to that legacy replay. StopTicks applies to both modes. Changing detector inputs or the session can change the candidate list.

## Paper rules

The first entry must be an A+, A or B EMA pullback whose breakout clears each of the 30, 50 and 100 bar windows by at least 10 ticks. If still below +7 after an exit, an eligible EMA or PB1/PB2 pin can enter with at least 10 ticks of directional EMA separation. Original setup and first-pin filters still apply. Fixed size, one position, up to three trades. An entry needs room for a full stop within a 32 tick loss budget. Gaps can exceed this budget.

Assume entry at the signal close with no entry cost and charge two ticks on every exit. A +12 target requires 14 chart ticks. The default 14 tick chart stop costs 16 ticks, or more on a gap. The first opposite-colored body closing at net breakeven or better exits the trade. A doji remains neutral. A data interruption during an open trade marks it unresolved and halts that morning. The alternate replay uses +14 when the trigger lasted at least as long as the immediately preceding pullback bar. It tracks its own position, recovery and exits. No pace threshold blocks entry.

## Data and verification

The feedback file retains all markers, grades, notes and original runner or fixed replay fields. The separate file MorningPlan_MESZ26.csv in the same feedback folder contains the new decisions and results. Prior2Sec and Prior1Sec give consecutive bar intervals before the trigger. PbSec and ImpSec are the two-bar pullback and preceding three-bar impulse on standard E setups. Test columns describe the independent alternative. All targets and returns are ticks before commissions. Historical ask prices omit actual bid fills and latency.

Run `python3 tests/test_combined_morning.py` in ClickTrader with the .NET SDK. The test runs boundary cases and, when local fixtures are present, checks all 489 candidate decisions and both trade ledgers from the November 2 through December 11 MESZ26 study. The results reuse the development sample. The prior contract was unprofitable under both rules.
