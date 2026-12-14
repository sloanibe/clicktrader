# Seven net ticks on MES

December 12, 2026 · Historical simulations · One contract · Pacific time

[Open the interactive report](results/review.html) · [Read the trade ledger](results/trade_review.csv) · [View the running log](results/progress.log)

**The evidence supports further paper testing only.** The best historical fit reached +7 on 58 complete mornings. Both trades on November 5 stopped out before that session’s data gap, so it was already down 52 ticks at 6:36:44 AM. Count that resolved nonholiday morning and the result is **58 of 59, +354 ticks**. October 30 shows one further loss of 26 ticks before its record ends. The remaining outcome is unknown. These totals use the full-sample fit, including its search bias.

## How the experiment was separated

I evaluated opportunity labels for both sides of every eligible discovery bar. There were 17,249 signal times, including overlapping hypothetical opportunities. With a 10-tick chart target and 14-tick stop, fading each bar won 60.2% and averaged −2.55 net ticks per trade. Following it won 57.1% and averaged −3.30. Daily replays allow only one open position.

| Stage | Source | Mornings | Use |
|---|---|---:|---|
| Discovery | MESU26 ask updates, June 29–July 2 and August 4–September 11 | 32 | Generate candidates |
| Validation | MESZ26 native range bars, November 2–18 | 12 | Select and freeze candidates |
| Reserved comparison | MESZ26 native range bars, November 19–December 9 | 14 | Score frozen choices |
| Historical fit | All rows above | 58 | Explore whether an exact match exists after the comparison |

The reserved block was withheld within this run. Dates had appeared in earlier project work. No later full-session sample remains untouched for the compression fade. The switch from rebuilt asks to native charts also changes the contract and the distribution of bar speeds. Every eligible morning counts, including a day with no entry.

I read only instrument, index, timestamp and prices from the chart export. I rebuilt seven-tick bars from 125,111,402 ask updates, closing on a break beyond the box and opening the next chart bar one tick outside it. Price jumps can produce synthetic opens and multiple bars at one timestamp. The chart export has no matching bid and ask sequence. Quote times are second-resolution, native chart timestamps have milliseconds, and timestamps are assumed Pacific. The study uses the [CME MES tick increment](https://www.cmegroup.com/articles/faqs/micro-e-mini-equity-index-futures-frequently-asked-questions.html) of 0.25 points. Costs are modeling assumptions.

[Coverage](results/coverage.csv) records exclusions decided before searching. The October 30 export breaks off around 6:36. November 5 jumps from 6:50 to 9:30. September 7 and November 26 were [cash-market holidays](https://www.nyse.com/markets/hours-calendars). November 27 uses a 10 AM close and 9:50 cutoff. The December 11 excerpt only covers approximately 7:38–7:44 and lacks the open. Two additional checks are reported separately. A single older May 4 bid-only file produced +7 assuming Pacific timestamps, and a Thanksgiving excerpt reached +7 after 9 AM. Neither belongs to the comparison.

## Results before fitting on all days

[Scorecard](results/scorecard.csv) · [Daily results](results/daily.csv) · [Trade records](results/trades.csv) · [Validation rankings](results/validation.csv)

The first search covered 1,698,810 replays across 14 rule families, 4,488 model settings and 46,272 vote, opening-range and regime alternatives. Counts include correlated variants. Entries use only completed bars. The grids include EMA, SMA, weighted and Hull averages, close or midpoint, trend efficiency, swing depth, pace, normalized stretch, failed breakouts, compression, opening moves, retracements and opposite-direction controls. Model forecasts use ridge regression, boosted trees, randomized trees and their mean, with equal session weighting. Five four-day forward blocks start after 12 training mornings. Validation used discovery data for training. The last model fit used the preceding 44 mornings.

The rule search rewards goal days, early finishes and net ticks while penalizing inactivity, loss size, uncertainty and churn. Validation caps the upside contribution at seven ticks and weights base, stricter limit and one-bar-delay performance 60/25/15. The primary was the highest-scoring non-ML rule with at least nine active validation days. Additional comparisons were selected separately. The log records the file hash before test evaluation.

| Frozen strategy | +7 days out of 14 | By 8 AM | First wins | Total net ticks | Worst day |
|---|---:|---:|---:|---:|---:|
| Slowing pullback, primary | 10 | 9 | 10 | −54 | −31 |
| 48-bar breakout | 12 | 12 | 9 | −12 | −48 |
| Average model | 10 | 10 | 8 | −138 | −52 |
| Rule vote | 12 | 12 | 9 | −12 | −48 |
| Opening range fade | 12 | 12 | 12 | +22 | −31 |
| Directional switch | 13 | 13 | 8 | +29 | −62 |
| Follow first bar | 11 | 11 | 11 | −16 | −31 |
| Fade first bar | 8 | 8 | 8 | −130 | −31 |

The directional switch looks at the last 12 completed observations of the six-bar price change multiplied by the direction of the bar six bars earlier. If the mean exceeds +1.5 ticks it fades the current direction, and below −1.5 it follows. It needs two or more bars in the current direction. It uses a 28-tick stop, a 10-tick target, then skips four bars after a loss and uses a 41-tick target. The 62-tick budget allows two full stops. The comparison result depends heavily on five successful recoveries. Requiring one tick through the target reduced +29 to −40, and only 22 of 81 [nearby configurations](results/neighbors.csv) were profitable in this block.

A control used the same eligible triggers but enumerated the four equally likely choices of long or short on attempts one and two, allowing each path its own exit time. Across the 14 fixed paths of market prices, random directions averaged 11.5 goal days and matched or exceeded 13 days with probability 23.4%. This is a conditional benchmark, not a significance test adjusted for rule selection. The [opening range fade](results/other_locked.json) fades a close beyond the first three minutes’ high or low by more than one eighth of the opening range. It lost 30 ticks on validation and 16 ticks on the reserved block under a one-bar delay.

## Compression fade found after the reserved comparison

[Entry and exit data](results/fitted_trades.csv) · [Daily path](results/fitted_days.csv) · [Excluded periods](results/partial_trades.csv) · [Parameter checks](results/fitted_neighbors.csv)

The subsequent 6,546,334 replays reused all 58 mornings. Four configurations, all with the same entry rule, achieved the historical goal. Two stops and two budget choices explain the four. Each configuration was allowed to trade chronologically until +7 net, exhaustion of its risk or trade limit, or the end of its window. No date lookup or size increase was used. Extensive selection on these outcomes can generate a perfect historical result by chance. See [Bailey et al. on backtest overfitting](https://escholarship.org/uc/item/4w1110bb).

1. Compare the highest high minus the lowest low of the prior 10 bars with the prior 48 bars. Exclude the signal bar. The short width must be at most 35% of the longer width.
2. Set direction to +1 for a close at the bar high and −1 for a close at the low. Require a high close at or above the 95% level of the short box, or a low close at or below the 5% level. Skip runs over five consecutive same-direction bars, counting the signal bar.
3. Multiply the 48-bar net close change by direction and divide by the sum of absolute close changes over those 48 steps. Require at least −0.25.
4. Fade the direction on the next chart open. Initial chart target is 10 ticks and stop is 23. Deduct two ticks of spread and one of fees per round trip. A target nets +7. One stop costs 26.
5. Skip 12 full bars following a stop. Take the next qualifying signal at the same size with a 36-tick target and 23-tick stop. End at +7 or −52. Entry signals start at 6:30 and end before 11 AM. Stop priority, worse opening gap fills for stops, target touches at limit, and exit on the first completed bar at or after 1 PM if still open. The standard risk budget of 63 precludes a third trade. Simulation lows include adverse intrabar ranges, which can overstate the excursion before a target fill.

Fifty first trades won. Eight stopped out and subsequently recovered. Fifty-five mornings finished by 7 AM and all 58 by 7:26:24. The worst intraday modeled dip was 51 ticks on August 20. The 26 complete native chart mornings accounted for 24 first wins, two recoveries and +182 net ticks. All results in this section include selection on the outcome.

| Diagnostic on 58 fitted sessions | +7 days | Net ticks |
|---|---:|---:|
| Original fit | 58 | +406 |
| No second attempt | 50 | +142 |
| Require one tick through a target | 57 | +347 |
| Delay by one complete bar | 54 | +170 |
| One additional tick of cost and one through | 56 | +284 |
| Begin at 6:45 AM | 50 | −66 |
| Change 35% width threshold alone to 30% | 50 | −40 |

All 66 trades were reproduced by a separate loop using integer comparisons. The [raw quote cross-check](results/quote_audit.csv) replaces synthetic opens with recorded asks and charges stop overshoot. It reached 32/32 at target touch and 31/32 with a one-tick trade-through. Waiting until the next stamped second produced the same counts. These are ask-only proxies. On November 23 the native signal-to-exit bar timestamps are 84 ms apart. Actual fills, queue position and manual reaction time are unknown. Requiring the first completed bar at least one second later before entering on native data yielded 24/26 and +64 ticks.

Of 6,561 nearby settings, 5,226 were profitable on the fitted data, median +121 ticks. These settings share many entries. A separate [repeat-signal check](results/repeat_signals.csv) evaluated every non-overlapping occurrence with the same 10/23 bracket regardless of daily goal. The 2,349 occurrences after the first each day averaged −2.26 net ticks. The observed advantage is concentrated near the open. [NFA describes the limits of hypothetical fills](https://www.nfa.futures.org/rulebooksql/rules.aspx?RuleID=9025&Section=9).

## Reproduce and paper score

The [standalone scorer](paper.py) needs only Python 3. It reads one chronological MES RangeBarDiagnostics CSV using Pacific time. It evaluates the fixed compression rule and the stricter one-tick-through variant without optimizing. It prints a blank result for unresolved partials and flags coverage breaks. Default dates start after December 11. Use one export per contract and review holidays separately. The script neither connects to a broker nor submits orders.

```bash
cd research/seven
python3 paper.py /path/to/new_7_tick_export.csv
python3 paper.py /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-12-09_235306.csv --after 2026-10-29
```

For full reproduction, use a separate copy of this directory to preserve the recorded selections. Python 3.14 was used. Local input paths are in `prepare.py` and the optional May bid check in `tape.py`. Raw data and the virtual environment stay out of version control. Cache entries for ask data are keyed by filename, so use an empty cache when changing exports. Console milestones are appended to `results/progress.log`.

```bash
source .venv/bin/activate
python -m pip install -r requirements.txt
export OPENBLAS_NUM_THREADS=1 OMP_NUM_THREADS=3 NUMBA_NUM_THREADS=6
for step in prepare engine search learned validate alternative evaluate robustness laboratory verify tape challenge report; do
  python "$step.py" || exit 1
done
python -m unittest -v test_seven.py
```

Data fields ending in time or goal use seconds from midnight Pacific. A negative goal means no hit. Raw trade prices are quarter-point integers in tick units. The [combined review ledger](results/trade_review.csv) uses chart prices and formatted times. The lock files store policies in the order target, stop, trade cap, risk budget, cooldown bars, holding limit in bars and entry window in minutes. A zero target means remaining deficit plus costs up to 42 chart ticks. A zero holding limit allows the position to continue to the session close.
