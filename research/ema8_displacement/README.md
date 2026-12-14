# MESZ26 · Displacement and bar count

November 2–December 11, 2026 · 30 chart mornings · 142,114 seven-tick chart bars including warm-up and out-of-window bars. This is an exploratory replay. The installed V3 rules and human feedback were unchanged. The model's first signal can differ from the user's first discretionary trade.

## Decision

Retain count and measure displacement alongside it. Keep the current V3 first-trade selection while reviewing the two groups below on fresh data. The additions increased opportunities once all trades were considered. They did not improve first-trade results. The downside of the broad rule was particularly clear for the first qualifying entry of the morning.

| Replay | Non-overlapping signals | Targets | Stops | Unresolved | Gross ticks per resolved trade | First targets / active mornings |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Two bars with common trend filter | 418 | 297 | 121 | 0 | 0.92 | 25/29 |
| At least 7 ticks of displacement with same filter | 1,142 | 799 | 342 | 1 | 0.71 | 22/30 |
| Either with same filter | 1,173 | 821 | 351 | 1 | 0.71 | 22/30 |
| Two bars plus selective additions with same filter | 523 | 381 | 142 | 0 | 1.30 | 25/29 |
| Original V3 | 524 | 373 | 151 | 0 | 0.95 | 26/30 |
| V3 plus additional one- and three-bar signals ≥7 ticks | 1,273 | 894 | 378 | 1 | 0.76 | 21/30 |
| V3 plus selective additions | 629 | 457 | 172 | 0 | 1.26 | 26/30 |

The last three rows test extensions of the installed V3 rules. The first four control for the same strong-trend criteria across counts. A seven-tick cutoff uses one full range bar as a reference. Counts above three did not survive the common trend screen. Zero-countertrend-bar setups were outside the question tested here.

## What qualified

For new signals require both EMAs moving in trend on each pullback bar and the flip, three-bar slopes at least 40° and 45° respectively, separation at least eight ticks and a 30-bar breakout of at least ten ticks. Use V3's same directional flip, opening structure, prior five bars entirely on the trend side of the 24 EMA including confirmation, and 8 EMA proximity (within one tick to 5.5 ticks of penetration) and trend-side close. For all four matched screens, allow a weak 50-bar breakout, to include the 06:42:35 example. The 30-bar comparison uses the V3 swing extreme across the preceding 14 bars versus the 30-bar window ending ten bars before confirmation. Inputs stop at the confirmation close. Entry is hypothetical at that close. Shorts and longs mirror each other.

- The anchor is the final trend-bar close immediately before the countertrend run. Close displacement is the greatest countertrend move to a pullback close. Wick displacement uses highs for shorts and lows for longs before confirmation. Full displacement includes the confirmation wick. Closing and pre-confirmation wick distances almost always coincide on this chart. Full displacement carries more information.
- Swing displacement uses the largest move from a trend extreme to a countertrend extreme on a later bar, starting at the first pullback bar. This avoids assuming the order of two extremes within one bar. Gap reached is full displacement divided by the distance from the anchor to the 8 EMA at that anchor. It is a fixed reference, distinct from penetration of the moving EMA.
- **R1** is a one-bar candidate covering at least 125% of the original gap. **R3** is a three-bar candidate with at least ten ticks of full displacement. These names are local to this report. All original V3 A+, A and B candidates stay eligible. The proposed thresholds were explored on this contract. Neither has been prospectively validated.

## Why keep both measurements

Under the common trend filter there were 1,635 candidate setups before overlap suppression. Among one-bar signals, 79/103 reached target when the gap ratio was at least 125%, versus 740/1,082 resolved below it. The estimated difference was 8.3 percentage points (approximate 95% interval +0.7 to +15.3 using 5,000 paired whole-morning bootstrap samples). This interval does not adjust for trying multiple thresholds. For shorts alone it was 45/61 versus 413/588. The ratio partly reflects the starting distance and depth of the EMA touch.

Two-bar signals with at least ten ticks of displacement reached target 189/260 times versus 109/159 for smaller moves. The difference was +4.1 points (interval −2.9 to +10.5). In the last ten mornings it reversed to 36/51 versus 32/44. Three-bar signals at ten or more ticks were 20/24 across just 12 days, including 8/11 shorts. Only three smaller three-bar examples survived the filter.

In the original V3 pool, B setups reached target 141/200 times at ten ticks or more versus 40/61 below. A setups were 67/92 versus 35/53. A+ setups were 44/57 versus 46/61. Preserve the existing grade and attach displacement as a review feature. The results do not establish a universal point at which B should become A.

A ridge logistic model trained on the first 20 mornings scored a Brier loss of 0.20866 on the last ten using EMA context, 0.20844 with bar count added, 0.20858 with displacement instead, and 0.20816 with both. Lower is better. The differences are small. Context includes slopes, separation, minimum 8 EMA step, compression and direction. Count uses one- and three-bar indicators. Displacement uses full, close, swing and gap ratio. Inputs are standardized using training data. These individual-signal scores allow overlaps and exclude unresolved signals. The November 30 examples motivated the study, and late outcomes were inspected during exploration. The split is a chronological stability check, not an untouched test.

## Reconciling the headline numbers

Of 127 extra candidate bars, 22 occurred while another simulated position was open. The remaining 105 added 84 targets and 21 stops and displaced no V3 entries. R1 contributed 64/81 and R3 contributed 20/24. Shorts contributed 43/59 (+77 gross ticks) and longs 41/46 (+217). The first 20 mornings added 65/81 and the last ten added 19/24. Seven first signals changed, with one improvement and one deterioration. V3 and the selective extension had 10/10 and 9/10 first targets respectively in the final ten mornings. After excluding November 30 the figures were 9/9 and 8/9. The full-sample paired first-trade difference was zero with a bootstrap interval of roughly −10 to +10 percentage points.

The one-bar example at 06:51:44 on November 30 traveled 11 ticks but retraced only 77.6% of its starting gap. It won in replay and falls outside R1. Comparable 10–12 tick one-bar moves produced 170/247 targets. #603 traveled only four ticks and stays A under V3. The 06:42:35 three-bar example traveled ten ticks and qualifies for R3. All three crossed the simulated target.

## Execution limits

Use confirmation-close entry, +7 target, −14 stop, first nonlosing opposite close after favorable movement, and the 06:30–11:00 chart window. The V3 engine resolves target and stop before bar closes. On full seven-tick range bars a nonlosing opposite close generally implies the seven-tick target was already touched. Re-entry can occur on a closing bar that resolved a prior position. Signal-to-exit time uses the close timestamp, not a tick fill time. One selective result had a next bar with the same timestamp. Twelve added results resolved within two seconds. Exposure after a loss, recovery and position scaling were not modeled.

Gross replay assumes a fill at touch. At one tick of round-trip friction the original V3 all-trades total becomes −27 ticks and the selective total +162. At two ticks these become −551 and −467. The selective shorts alone generated +287 gross over 332 trades, or −45 after one tick per trade. The incremental short trades alone produced +18 ticks after one tick each. Cost scenarios are illustrative and do not reconstruct spreads, queue position, latency or commissions.

## Reproduce

Run `python3 study.py /tmp/disp30/results` here with Python 3.10+ and the .NET SDK. It reads the exported MESZ26_7tick_displacement_bars.csv and Ema8Feedback_MESZ26.csv from the Windows feedback directory and extracts the platform-independent rules from RangeBarEma8Labeler.cs. Use the V3 snapshot and matching chart indices. The replay checks entry grades and exit timestamps against existing V3 feedback. No orders or feedback writes occur.

- index.html is the offline interactive viewer. Outcomes start hidden on individual charts.
- candidates.csv contains all measured candidates before the common filter. Use base for the matched pool and the sequence flags for replay. review.csv contains the 127 R1/R3 proposals including overlap flags.
- strategies.csv and daily.csv compare chronological policies. Each means sequentially trade every eligible opportunity. First means one per morning. Day and side filters restart the replay. net_1 and net_2 subtract hypothetical total ticks per trade.
- grades.csv and strata.csv compare individual candidates before overlap suppression. In strata.csv bars=0 means all counts, low is inclusive and below exclusive. The final open-ended band uses 10000.
- changed_first.csv, uncertainty.csv and prediction.csv contain the paired comparisons, whole-day intervals in proportions and out-of-time model scores.
