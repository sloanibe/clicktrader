# RangeBar 8 Pin Bar Labeler · MESZ26 experiments

Offline study of 30 sessions from November 2 through December 11, 2026. The two November 12 examples guided the reference settings. The study does not modify the installed indicator, the V4 feedback or any order logic.

## What to review

Open **review.html** in the results folder. The chart ends at the signal close. Use the left and right arrows to review setups, then use Reveal replay to check an individual result. The two user examples are P127 (07:00:47 short) and P135 (12:20:35 long). P136 is a second pin while P135 is still active. These IDs match the seeded MESZ26 V1 feedback file. For a first pass try **First after 11**, which gives 26 examples. Review the charts before reading outcomes below.

### Candidate definition for visual review

- Use a completed seven-tick bar with the close at the high for a long or low for a short. Tail at least 5 ticks, corresponding to a 0, 1 or 2 tick body.
- Require the close at least one tick through the preceding high for a long or low for a short. The lower wick for a long must reach the previous open or come within two ticks above it. For a short the upper wick may fall at most two ticks short. Positive reach measures ticks beyond the open.
- EMA8 above EMA24 for longs, below for shorts. Both must slope in the signal direction, at least 60° and 45° respectively. Angle is the arctangent of change in ticks divided by three over the last three bars. It is independent of chart zoom.
- Require two immediately preceding bars completely clear of EMA8 on the trend side. Compare each bar with its own closing EMA. Require the pin close at least 10 ticks from EMA8. With this bar construction that leaves at least 3 ticks between the nearest wick and EMA8.
- No extra slope persistence, minimum EMA separation, expansion or speed filter. Keep elapsed time, signed expansion, separation and prior impulse as measurements. These angles measure movement per bar, not per second.

The morning example exceeded the previous open by one tick. The afternoon example missed by two. The reference rule keeps both, and the viewer can separate direct contact from near misses. On this chart, body plus tail always equals seven ticks. Changing one changes the other, so the two measurements cannot independently confirm an effect.

## Results in simulated ticks

The reference found 746 markers. Sequential replay excluded 56 overlaps. Of 690 entries, 687 resolved and three were censored. Counts below use resolved entries for averages. Independent strategy variants each replay from flat.

| Signal time, Pacific | Targets | Stops | Unresolved | Gross per resolved entry | After 1 tick of total costs |
|---|---:|---:|---:|---:|---:|
| 06:30–08:00 | 216 | 73 | 0 | +1.70 | +0.70 |
| 08:00–11:00 | 161 | 85 | 0 | −0.26 | −1.26 |
| 11:00–13:00 | 113 | 39 | 3 | +1.61 | +0.61 |
| Full session | 490 | 197 | 3 | +0.98 | −0.02 |

**Late-session evidence is mixed.** Taking only the first signal after 11 gave 16 targets, nine stops and one unresolved, for −14 ticks gross. Starting at noon gave 60 targets and 16 stops across all resolved entries, but the first noon signal per day gave 12 targets and nine stops, for −42 gross ticks. November 20 and December 9 contributed 147 of the 196 gross noon-hour ticks. Removing those two dates leaves 49 ticks over 49 resolved noon entries, exactly one tick each before costs. The first signal differs from a sequence of repeat signals. This observation is exploratory and does not establish a rule to skip the first.

**Full session.** First signal of the morning hit the target on 24/30 dates. For comparison the first automatic two-bar V4 B or better hit on 26/30 using the same exit model. Twenty days had both hit. On the four dates when the first EMA setup stopped, the first pin reached target, but two of those pins came earlier. This is a paired comparison, not a recovery strategy. Just 32 of 535 pre-11 pin positions overlapped an active V4 replay position, including three with R1. The V4 window closes at 11. The two studies are independently sequenced and do not demonstrate incremental portfolio profit.

**Prior open.** Within the reference sequence, exact contact or better averaged +1.19 ticks over 318 resolved entries, versus +0.80 on 369 near misses. The same direction held in both time splits. In the late window alone the averages were +1.53 and +1.68. Rerunning only exact contacts frees slots and produced 347 resolved trades. Track contact as a separate quality flag for review.

**Tail and trend.** PB0/PB1/PB2 averaged −0.33/+1.56/+0.97 ticks in the reference sequence. PB0 had only 86 resolved cases. The order of PB1 and PB2 changed between time splits. The short side averaged +1.40 versus +0.53 for longs. Without an open requirement, in the same trend and clearance context, PB0–2 averaged +0.96 versus +0.90 for PB5–7. This provides little evidence for a unique long-tail advantage. Raising the minimum EMA separation to eight ticks reduced the average to +0.83 and lost both user examples. Requiring expansion removed only one marker.

**Parameter search.** 324 combinations vary tail, prior-open reach, prior clear count, EMA8 and EMA24 slopes and close gap. 218 met the exploratory minimum of 200 resolved signals and 15 dates on the first 20 sessions. Ranked by first-block gross ticks per resolved signal, the top settings were 5-tick minimum tail, 60°/45° slopes, 8-tick gap, 2-tick reach tolerance and one prior clear bar. Means fell from +1.32 (902 entries) to +0.91 (307 entries) on the last ten sessions. The two-example reference averaged +0.94 then +1.11. No setting was optimized for live use. The last ten were previously inspected during exploration, so this split checks stability and is not an untouched validation set.

**Execution.** The full-session average fell to −0.18 ticks with one tick adverse entry and the bracket recentered. That experiment differs from simply deducting one tick from unchanged exits. A two-tick flat cost makes the full-session mean −1.02 and the late mean −0.39. The late gross 95% session-bootstrap interval is roughly −0.08 to +2.66 ticks. It resamples 30 dates 3,000 times and describes sample variability only. It does not adjust for multiple comparisons, serial dependence across dates or fills. The small number of sessions and clustered signals warrant a fresh contract before choosing live parameters.

## Reproduce

From ClickTrader, run the following with Python 3.10 or later. Only the standard library is needed.

```sh
python3 research/pinbar/test_study.py
python3 research/pinbar/study.py --out /tmp/pin-study
```

The study reads MESZ26_7tick_displacement_bars.csv and Ema8FeedbackV4_MESZ26.csv from /mnt/c/rangebar_diagnostics/ema8_feedback. Override the input directory with --data. The tests use the original local export. The HTML beside the Python source is a template. Open the generated HTML in the output directory.

- Input is 142,114 chart bars, 84,630 in the 06:30 inclusive to 13:00 exclusive window, using timestamps as supplied. November 26 and 27 have partial coverage. Use the chart's continuous EMAs but require four earlier bars within the session before detecting a signal. No overnight carry. Three nonstandard bars interrupt replay, including the 551-tick bar at November 5 09:30:47 and the terminal partial bars November 26 and 27. Ignore the next 120 bars after an anomaly for detection. Equal timestamps retain export order.
- Start at the signal close, use a +7 target and −14 stop and exit at the first non-losing opposite close after favorable movement. Only subsequent bars count. Range touches model fills, without queue or liquidity information. Both levels reached in one bar would be ambiguous. No qualifying opposite close occurred before a bracket exit in the reference. A new entry is allowed on the exit close. No daily profit cutoff. This explores all setups at fixed size.
- Three unresolved entries are excluded from averages. Final-bar censoring and all time labels use completed bars. No tick-level latency inference. Negative entry slippage, fixed costs, bracket-only and alternate targets/stops are separate scenarios.
- **reference.csv** contains the 746 markers and isolated replays. Use accepted=True for the sequential study. **candidates.csv** contains all aligned bars with positive directional slopes, including controls. **groups.csv** partitions the accepted reference sequence. **daily.csv** shows date concentration. **first.csv** and **first_pair.csv** cover first setups. **afternoon.csv** restarts flat for late experiments.
- **sweep.csv** changes one reference limit at a time. −999 disables the indicated condition within this data. **variants.csv** compares named alternatives, **grid.csv** ranks the joint search and **context.csv** compares wider bodies with prior-open reach disabled. **execution.csv** contains execution sensitivity. **overlap.csv** compares historical intervals against V4, taking the last same-timestamp bar as the V4 exit. These retrospective comparisons never drive entries.
- In summaries, raw is the input count for that table, taken is the non-overlapping count, mean is gross ticks per resolved trade, and after1/after2 deduct illustrative round-trip costs in ticks. The next-bar mean is directional close-to-close movement. Individual replay records use original bar indices for index and end.

## V1 follow-up on pin order

The MESZ26 V1 feedback file now uses the viewer's P numbers. **pin_order.csv** records EMA run length and pin order for the 690 non-overlapping candidates. **continuation.csv** compares the first pin in a continuous EMA alignment with repeats in the same alignment. A session boundary, an invalid bar or a change in EMA ordering starts fresh. Count all qualifying signals before overlap or display filters. This differs from choosing the first pin of the day.

First pins reached target in 401 of 552 resolved cases, averaging +1.26 gross ticks. Repeats reached target in 89 of 135 cases, averaging −0.16. Three entries were unresolved. Gross first versus repeat averages were +1.10 versus +0.27 in the first 20 sessions and +1.71 versus −1.53 in the last ten. The separation was smaller after 11:00 at +1.66 versus +1.40. This is an exploratory comparison of subsets of the same replay. It is not evidence that removing repeats will reliably improve future results. The viewer defaults to non-overlapping pins with outcomes hidden.
