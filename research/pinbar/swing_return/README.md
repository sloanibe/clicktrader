# First pullback wick and equal chart distances

The updated example is the November 10 blue bar at 11:08:38.420 Pacific. Entry is its close. On a long use the high of the first red bar of the pullback as the target. On a short use the low of the first blue bar. The stop mirrors the full chart distance. A 10-tick bracket has a modeled +8 or −12 tick payoff. A 20-tick bracket has a modeled +18 or −22 tick payoff.

The updated study uses wick.py and the files containing wick. The two example charts are independent of morning limits. The wick tests use the trend slopes described below and a minimum pre-pullback EMA separation of eight ticks to include both examples. Neither an EMA touch nor a minimum speed is required. Entries use three or four consecutive opposing bodies and the first trend-colored close. Both EMAs must stay in order. Morning testing stops accepting entries at 08:00 Pacific. Regular testing extends to 13:00. Both begin at 06:30. The minimum distance is varied by row. A stop plus two exit ticks must fit the remaining 32-tick daily budget. Use the original swing target on each attempt, stop at three trades or +7 cumulative, no opposite-color exit. Nonzero unknown means an incomplete replay and the displayed ticks then exclude unresolved results. No live study changed. Run wick.py before chart.py.

The remaining notes describe earlier variants, including the separate 24 EMA touch study.

# MES 7-tick swing retest study

The screenshot matches a unique 24-bar closing-price sequence on November 10, 2026. The first red close back below the 24 EMA occurred at 07:46:12.104 Pacific. The 8 was 7523.197 and the 24 was 7524.542. The prior low was 7519.25. From the 7524.25 reversal close, the 20 tick retest allows 18 ticks after the assumed exit cost. The high after entry before the target was 7527.00. The target was first crossed during the bar ending at 07:47:08.820.

## Working definition

These are research choices. From 06:30 through 07:59 Pacific, seek three or four consecutive countertrend candles between strictly trend-colored candles. Exclude dojis. Require valid seven-tick bars with three prior closes in session for the EMA slopes. At the close before the pullback, require the 8 and 24 EMA slopes in the trend direction over three bars to reach 40 and 45 degrees, respectively, using ticks per bar, and at least 10 ticks between them. Their ordering must survive through entry. The entry can have a flat 24 or an 8 pointing countertrend. Gap tests of 3 and 5 ticks appear in the summary. No additional speed threshold was assumed.

The screenshot refinement requires the original close to be trend-side of the 24 EMA, a wick or body to reach the contemporaneous 24 EMA at least once, and the first reversal bar to close back on the trend side of the 24. The target is the more extreme of the last trend bar and first pullback bar in the prior trend direction. It stays fixed through retests. Long and short are mirrored. Rows with wait 3 allow up to three additional bars to regain the 24 without an EMA crossover or prior target retest. Only wait 0 is used for the main comparison.

Entries are at the signal close. Require at least nine ticks to the swing. In chart mode stop and target are equidistant. In net mode reduce stop distance by four ticks because BOTH wins and losses incur a two-tick exit cost. Stop gaps can still exceed intended risk. Entry cost is zero. Commission and bid history are absent. The base replay has no opposite close exit. Rows marked opposite True add the original opposite-body exit only at net breakeven or better.

Each daily simulation uses the same setup throughout, stops at +7 cumulative or three attempts and requires room for the next stop within 32 ticks. Targets remain at their swings in recovery. Trades settle on subsequent bars and the exit bar may signal again. Invalid bars, breaks over 15 minutes or session end while holding mark unresolved and halt the day. Exclude summaries with unknown greater than zero from comparisons. Through requires one extra tick of travel. Exit3 charges three exit ticks. Extra_both adds one entry tick as well. The stress tests retain original levels and recheck risk eligibility.

## Files

The HTML chart shows all 111 eligible three- and four-bar examples independently, including those excluded under daily rules. It highlights the screenshot first. The exact ordering of a high and low within one bar is unknown. The independent adverse extreme includes the full exit bar. Use the trades and daily CSVs to examine the sequential strategy. Z covers 30 MESZ26 dates and U covers 32 dates of older reconstructed MESU26 ask history. Both datasets were previously studied.

Files containing touch24 describe the screenshot refinement. In the archive, tables without touch24 and comparison.csv describe the initial broader study without the 24 EMA touch requirement. All results are hypothetical before commissions. These comparisons are for discovery.

Run replay.py, checks.py, review.py, touch24.py and chart.py with the ClickTrader research environment and original local bars. No labeler files or trading settings are changed.
