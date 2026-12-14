# MES pullbacks and 8 EMA runners

[Open the interactive comparison](results/index.html) · [Compare sizes](results/comparison.csv) · [View the 7-tick ledger](results/ledger.csv)

November 20 and December 9, 2026 are [set aside](results/set_aside.csv) before session signals or trades are generated. Every score in the new report excludes both dates. They remain available in the earlier study for a later review. These results describe a selected, previously inspected sample. The exclusion followed examination of the losses, so these scores cannot estimate performance over an unfiltered sequence of future days.

## Matched results

All figures are simulated net ticks. Both EMA setups qualify for the first +7/−14 trade. After a loss the 8 EMA qualifies for open-ended follow-ups. Setup distances and slope thresholds here scale with the chart range. The EMA lengths stay at 8 and 24 bars.

| Range | 32 reconstructed dates | 24 native dates | Total over 56 | Target days | By 8 AM |
|---|---:|---:|---:|---:|---:|
| 7 | −21 | +201 | +180 | 35 | 27 |
| 8 | 0 | −71 | −71 | 32 | 27 |
| 9 | −137 | −10 | −147 | 21 | 18 |
| 10 | −176 | Unavailable | — | 6 of 32 | 4 of 32 |

The original seven-tick rule made −28 on first trades and +208 on follow-ups. Nine sessions had no trades. Of 17 first losses, six had no subsequent setup and five recovered to +7. Taking another fixed seven ticks instead finished at +21 overall. The difference in favor of runners was +159, including +88 from November 19 alone. [Day-level comparison](results/paired.csv) · [Removing influential days](results/influence.csv)

On November 19 two 30-tick runners turned a cumulative −42 into +18. The day was down 50 at its low. A −28 planned risk budget prevented that recovery and another on November 25. Across all retained dates the budget reduced the original total from +180 to +69. Worst daily close and maximum intraday exposure are distinct.

### Entry and exit options

- Requiring a body in the trade direction on the first confirmation bar, and two preceding bodies in the opposite direction, finished at +200 over 46 traded dates. It changed six first decisions. The net gain of 20 over the original disappears without August 24, when it added 21. This filter allows a longer pullback if the original 24 EMA setup permits it.
- Keeping that entry rule and protecting the daily +7 after reaching +10 including open P&L produced +191 and 37 target days. This locks a floor in the simulation and lets the upside continue. Only November 10 and November 30 changed. One extra target day is weak evidence.
- Requiring the 20 bar intervals into the first signal to take at most three minutes produced +226, with just 29 active days and 26 target days. It traded 23 of 24 native dates and six of 32 reconstructed dates. The pace rule heavily favors one period.
- A one-tick worse entry reduced the original total to +2. A full bar of delay gave −92. The original approach has no daily risk limit beyond the stop on each trade. These results warrant an unseen paper test before drawing conclusions about execution.

[69 runner variants](results/runner.csv) · [First-entry screens](results/filters.csv) · [Different chart sizes for first and later trades](results/mixed.csv) · [Selected policies](results/policies.csv) · [Daily paths](results/days.csv)

### Method

All clocks are Pacific. A single contract enters at the next open after a completed signal from 6:30 AM to before 11 AM. The original signal is in [mes_session_study.py](../../tools/mes_session_study.py). Scaling expresses chart distances and EMA slopes in seven-tick equivalents before applying its rules. Fixed geometry retains the original numerical tick thresholds. The optional one-bar goal uses a first target of one chart range, risk of two ranges and daily goal of one range.

After a first loss, accept only fresh 8 EMA signals until the session boundary or a closed daily total of at least +7. The runner stop starts at −14 net and moves to +2 chart ticks after a nine-tick advance. Exit at the next open after an opposing candle body closes in profit after spread. The regular session ends at 1 PM, or 10 AM on November 27. The session boundary bar provides the final exit. The daily budget check reserves room for another full stop. Actual gaps could exceed planned risk.

Fills assume two ticks for spread plus one fee tick. A +7/−14 result requires +10/−11 chart ticks. Stops have priority, with adverse gaps filled at the open. On a bar that raises a stop, the base case checks the close against the new level. The adverse sequence stress also tests that bar's earlier range against the new level. One extra fee with unchanged chart orders can end a first target at +6, below the daily goal. The separate extra-cost stress moves both brackets to retain the original net distances. Quote-level checks use the actual confirming ask, subsequent ask updates and stop overshoot on reconstructed days. Asks alone cannot establish two-sided executable fills.

The 32 earlier MESU26 dates use 125,111,402 historical ask updates, with the new bar starting one tick beyond the old range. Quote continuity was checked directly on the five slow 10-tick dates with more than 15 minutes between bar closes. The 24 later MESZ26 dates use exported chart bars. Contract, period and data source change together. The extra December 10 nine-tick session and other native widths are in [unmatched.csv](results/unmatched.csv) only. [Coverage](results/coverage.csv) · [Quote checks](results/ask_check.csv) · [Full bar-size grid](results/sizes.csv)

### Reproduce

From the repository root, use the existing environment or the [pinned packages](../seven/requirements.txt). Historical quotes and native paths are in build.py and data.py. The previous focused trade ledger is required for the 77-trade reconciliation. The first command after activation builds local caches from raw quotes.

```bash
source research/seven/.venv/bin/activate
python -m research.ema_runners.build
python -m research.ema_runners.run
python -m unittest research.ema_runners.test_study research.pullback_runs.test_replay tests.test_mes_session_study
```
