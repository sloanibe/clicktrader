# First pullbacks and recovery trades

[Open the side-by-side replay](results/review.html) in a browser. The charts hide future bars until you reveal the replay. They contain previously studied dates and therefore cannot serve as an untouched blind test. The code reads historical data locally and has no order interface.

## What changed

The primary comparison keeps the original 8 and 24 EMA pullback setups, gives the first trade a fixed +7 target and a −14 or −7 stop **after costs**, then allows uncapped gains on later pullbacks only after a first loss. A useful variation takes only 8 EMA pullbacks for those later attempts. Every table uses one contract.

| Setup | First wins / traded | Recovered / first losses | +7 days / 58 | By 8 AM | Net on 56 | Nov 20 and Dec 9 | Net on 58 | Worst close |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Original entries, −7 first stop | 11/49 | 8/38 | 19 | 14 | −217 | −132 | −349 | −88 |
| Original entries, −14 first stop | 30/49 | 5/19 | 35 | 27 | +143 | −146 | −3 | −80 |
| Both then 8, −14 first stop | 30/49 | 5/19 | 35 | 27 | +180 | −120 | +60 | −63 |
| Both then 8, −28 daily budget | 30/49 | 2/19 | 32 | 27 | +69 | −43 | +26 | −28 |
| Selective 8, at most one runner | 27/34 | 0/7 | 27 | 25 | +122 | −27 | +95 | −28 |

The first three rows allow repeated attempts. That is a diagnostic comparison. Losses can accumulate well beyond the individual stop. The remaining rows illustrate two limits on later attempts. The 56-day column excludes only the two previously identified dates. All headline totals include them. [Full summary with fill stresses](results/summary.csv)

**The runner effect depends on the entry rule.** For both then 8, the 49 first trades lost 56 ticks. Allowing 8 EMA runners added 116 ticks, including 17 trades above +7 and a best trade of +30. Repeating the +7 target instead lost 7 on later trades. These portfolios took 52 and 68 subsequent trades because exits change which later signals are tradable. With the −28 budget, those same exit rules added 82 and 49. Under selective 8, just five subsequent trades contributed +4 with runners and +14 with fixed targets. [Exit controls](results/runner_control.csv)

Both then 8 made +201 on the 24 native dates outside the review pair and −21 on the 32 reconstructed dates. Its −57 on November 20 and −63 on December 9 included 22 later attempts. The lowest intraday reading was −73. Raising modeled cost by one tick per trade and resetting the brackets for the same net target and risk changed +60 to −84. Keeping the exact original fills and subtracting one tick for each of the 101 trades would instead leave −41. A full bar of entry delay changed +60 to −206. The selective version fell from +95 to +50 and −52 in the two reruns. None achieved seven ticks daily.

## What the discretionary log shows

The primary source is the single 139-entry MESZ26 seven-tick replay saved December 9 at 23:21:30. Each record matched its bar by timestamp and OHLC. There are 126 regular-session choices on eight usable days, November 2–4, 6 and 9–12. Nine choices on November 5 fall on a date with a 160-minute data gap. Four more are outside the session. Exclusion flags are in [manual.csv](results/manual.csv). Separate short replay attempts, including November 20 and December 4, are [listed separately](results/separate_logs.csv). Duplicates are identified and omitted from the chart menus. There is no matching manual entry for the December 9 morning.

- All eight first choices came immediately after two opposing bars from the most recent swing. Across the 126 choices, 99 followed exactly two opposing bars and 95 of those began directly at the swing. A bar's direction here is determined by which extreme it closed at, including flat bodies. Four first picks were nearest each EMA, inferred from the pullback extreme.
- The old breakout threshold for the nearest average would rule out seven of the eight. The original rule flagged 20 of 126 choices and none of the eight first picks. The broad local swing model flagged 84 of 126. The narrower two-bar model covered all eight first picks in sample, but fired earlier on five days. On November 2, 3, 4, 6 and 9, compare the logged first pick to the two-bar model. [First choices](results/decisions.csv) · [Signal overlap](results/overlap.csv)
- Within similar two-bar opportunities, 93/97 logged setups vs 247/364 unlogged ones started directly at the swing. Median EMA separation was 8.54 vs 4.55 ticks. The swing extended a median 22.67 vs 17.20 ticks from the 24 EMA at the swing. The comparison window ends at each day's last logged choice and excludes intervals inside recorded trades. An unlogged signal may have gone unseen. [Pattern table](results/patterns.csv)
- Replaying the eight recorded first entries under common assumptions gave 7/8 winners and +35 with the −14 net stop, 6/8 and +28 with −7. The original mechanical first entries returned 5/8 and −7 under the wider stop. These eight days include a single recorded first loss. They tell us very little about discretionary recovery.
- The 118 later clicks include entries after winners, and the manual log itself contains several exit modes. In [isolated replays](results/isolated_entries.csv) the fixed target averaged +3.26 and the runner +2.58, with a largest runner of +50. These hypothetical positions can overlap. They do not constitute a daily strategy.
- November 20's separate manual long at 06:35:19 reached +7 in the replay. Its swing was 13 ticks below the earlier range high. The original rule required at least five ticks above it, and first entered at 06:45:57 for −14. The December 9 mechanical long at 06:35:03 also followed three bars down from a local swing with 19 ticks of pullback depth. It lost 14. This is a reason to compare the underlying choices without assuming the manual rule would have avoided both dates. [Review entries](results/exceptions.csv)

## Reproduction and assumptions

- The 32 MESU26 dates were reconstructed separately from second-resolution ask data. The 26 MESZ26 dates use the native export. These are different periods and different feeds. The archived session filters, warmup of 120 bars and direction conventions come from [the earlier session study](../../tools/mes_session_study.py). The original run is checked against 113 saved trade times and results before new tests. Its −63 ticks used different target, stop and fee accounting.
- First signals are accepted from 06:30 up to 11:00 Pacific. Later signals are eligible until 13:00, or 10:00 on November 27. Positions use the session boundary bar for liquidation. No overlapping positions, scaling or immediate reversal on an exit signal. A win ends the first trade phase. After a loss, stop when a closed trade brings the total to at least +7 or the risk rule prevents the next attempt. The by-8 count uses the recorded exit bar boundary, with no interpolation.
- Enter at the next bar open. Two ticks of spread allowance and one fee tick per round trip are modeling assumptions. A net +7 target requires a +10 chart move, and net risks of 14 and 7 allow 11 and 4 adverse chart ticks. The [distance audit](results/distances.csv) tests net stops from 7 to 16 and literal chart brackets. A chart +7/−7 gave 20 first targets in 49 attempts and −210 ticks after costs. Use the first_targets column for chart brackets, since +4 net does not meet the net goal.
- Runners start at −14 net. After a nine-tick advance, the stop protects two ticks on the chart, equivalent to −1 after the fee. The first opposing candle body closing in profit after the spread triggers an exit at the following open. Index j records the decision boundary, fill_bar records the bar supplying that price. A seven-tick bar cannot establish every intrabar price sequence. Stops take priority over targets, adverse opening gaps fill at the open, and newly raised protection is checked against the close. Exact order queue position, slippage and bid/ask paths are unknown.
- The open policy allows any number of eligible follow-ups. The budget policy declines another full stop if it could take planned daily P&L below −28. Gaps can still exceed that budget. The two policy allows at most one follow-up. The remaining policy in [protection.csv](results/protection.csv) can reduce runner risk when only 7–13 ticks remain.
- The original 8 EMA rule requires two opposing bars, at least six ticks of separation, both slopes at least 40° in the legacy calculation, an 11-bar run on the trend side of the 24 EMA and a swing at least 21 ticks beyond the earlier range. The 24 EMA rule uses a five-tick breakout and checks the path and slope into the deeper retracement. Selective 8 allows two or three opposing bars and a 30° minimum, retains the 21-tick breakout and 11-bar run, and requires the most recent 20 bar intervals to take at most five minutes. The exact gates are in the legacy signal and Rule functions.
- The exploratory models in [entries.py](entries.py) use past chart features. The Extra Trees model estimates recorded choice frequency in the opportunity pool. It leaves each logged day out of its own training. All eight logged days train the scores for dates outside the log, including earlier reconstructed dates. Those earlier predictions are retrospective. The chart rules and variant selection used observations from these sessions. A future, unseen sample is needed to assess them fairly.

From the repository root, use the existing research environment or install [its pinned dependencies](../seven/requirements.txt). The native file and main manual path are defined in [context.py](context.py). The archived ledger and separate replay logs must be available to regenerate the files.

```bash
source research/seven/.venv/bin/activate
mkdir -p research/pullback_runs/cache
node tools/mes_ask_ranges.cjs /mnt/c/Users/Mark/Desktop/tick_data/MESU26-Tick-Ask.csv research/pullback_runs/cache/jun
node tools/mes_ask_ranges.cjs ~/tick_data/MESU26-Tick-Ask-2.csv research/pullback_runs/cache/aug
for module in entries replay focused protection distances controls review
do
    python -m research.pullback_runs."$module" || break
done
python -m unittest research.pullback_runs.test_replay tests.test_mes_session_study
```

[Detailed scenarios](results/focused.csv) · [Daily records](results/focused_daily.csv) · [Individual trades](results/focused_trades.csv) · [Progress log](results/progress.log)
