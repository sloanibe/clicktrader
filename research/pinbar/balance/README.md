# MESZ26 morning study · 30 chart sessions

Open index.html in a local browser. The first page summarizes the proposed rule. Select a date to examine its trades. Expand “Show all combined markers” to read the reason for each decision under the proposed baseline. The marker IDs come from RangeBarEma8PinBarLabeler, not the standalone EMA or pin studies.

## Decision for paper testing

Use the combined marker engine's default signal definitions. Only enter from 06:30 until before 08:00 Pacific. Start with the earliest E signal with Box100Ticks of at least 10. The opening trade has a 12 tick net target. After any exit, if daily profit is below 7 ticks, allow the next E or P whose unrounded EMA separation is at least 10 ticks. All later targets bring the daily balance to 7. On every trade take the first opposite-colored close at or above net breakeven. A doji is neutral. Fixed size, one position. Stop 14 chart ticks away, at most three trades and require room for another full stop above or exactly at a −32 tick balance. No time-delta gate. On a no-signal day remain flat.

Net means after modeled slippage and before commissions. A 2 tick exit charge applies even on stops, zero on entry. Price checks start on the next bar. The bar containing a stop or target is identified, not the exact instant of a fill. Gaps through a stop are allowed. An exit can free a position for a new entry at the closing price of the same bar. None of the 47 selected entries reused an exit bar. The projected maximum loss budget cannot guarantee actual fills. Any realized balance reaching 7 ends the day.

The 30 dates span Nov 2–Dec 11, 2026. No combined marker on Nov 26. On Nov 3 the only available EMA setup cleared the range by two ticks. Nov 16 finished at −9 and Nov 20 at −1. The rest ended at +7 or +12. These observations are in sample. Both older history and rolling selection checks argue against treating the fitted success rate as predictive.

## Data and comparisons

- Z_selected.csv contains 47 simulated trades. decisions.csv accounts for all 489 original automatic markers, including ones the chart replay hid as overlaps. First-stage Box100Ticks is also the minimum of the 30, 50 and 100 box distances because their endpoints match. It uses the recent 14-bar swing versus bars 110 to 11 before the trigger. Second-stage separation is the absolute EMA gap at close.
- Z_daily, Z_trades and Z_benchmarks cover full paths and alternative assumptions. Z_features records measurements at the close, prior to the trade. Z_events was generated from the actual C# engine. U files use the same detector, with no reused Z IDs, on 32 MESU26 rebuilt ask dates between June and September. Earlier data has one-second resolution and different market conditions. The EMA calculation continued across each raw file, including non-selected dates, with a fresh seed per file.
- opening=break10, exit=12, recovery=sep10, limit=3x32 identifies the proposed set in search.csv. Our baseline for the same risk limits is all,7,all,3x32. Recovery pin_v2 restricts existing combined pins to at least 4 ticks air and a directional 24 EMA slope of 55°, and keeps the regular combined EMA markers. It does not add standalone V2 pins.
- A target number in exit.csv is the opening target in net ticks. Runner waits for a non-losing opposite close or stop. Protect raises the stop to +7 net from the next bar after a close strictly beyond that level. Protect14 adds a +14 net target. For conflicting intrabar levels in that exploratory variant a decisive open takes priority, otherwise the less favorable outcome wins. Follow, clean and two only extend a still-open target after one or two complete bars. Engine.py contains the exact predicates.
- Pace is the elapsed time between the signal close and six bars earlier. Directional efficiency is the six-bar net close change in the trade direction divided by the sum of absolute close changes. Pullback ratio uses the two pullback bars before the trigger divided by the preceding three-bar impulse time. Tiny denominators are floored at one millisecond. Opening and later timing gates were tested separately and together. Timing inputs are absent from the chosen rule.
- A goal day finishes at +7 or higher. One means first trade at or above +7. After_fee deducts an extra tick per completed trade without changing order routing. Worst is the lowest finish. Low and dd use realized balances. None includes intra-trade heat. First20 and remaining are not independent test sets.
- Search used 24,480 combinations and required activity on 90% of all dates, or training dates for rolling runs. Compute net minus one illustrative fee tick per trade plus seven points per goal day. Average this across base with half weight and through, entry1 and exit3 each with one sixth. Subtract three points for each extra non-default opening or recovery filter and for a conditional exit. Further penalize an opening pace/efficiency disjunction and a recovery pace/efficiency or A-or-pin disjunction. Scale penalties by the training fraction. Break ties in favor of simpler rules, smaller entry limits, then menu order. This is an analyst-selected ranking. Score is not P&L. preferences.csv changes those weights. Closely correlated variants share the same history.
- Walk_forward reselects on the first 10, 15, 20 and 25 dates, then scores the next five with no parameter changes inside the block. Its fixed7 comparison uses the prior five-entry / 32-tick baseline. Omitted_folds reselects on the complement of each five-session or one-session block, including later dates. These checks evaluate the selection procedure. Neither is an independent forward test of the final rule. The prior contract also appeared in previous experiments.
- Paired resamples 20,000 sets of entire days conditional on fixed rules, with no correction for model search. Nearby is a separate local sweep. Missed omits one selected entry per run. Mixed repeats the same contract 1,000 times per cell, randomly dropping signals and drawing entry, exit and target-through stresses independently for each attempted trade. It checks risk using expected costs before entry. These are hypothetical stress levels, not empirically observed probabilities.
- Every test uses only ask-chart data. The native chart's next open was one tick beyond each signal close. This motivates entry1, but neither price is an observed order fill. A matching bid history, fees and actual latency are missing.

## Reproduction

Source is in research/pinbar/balance in ClickTrader. The archive includes a snapshot under source with the original relative paths. Proprietary input files are excluded. The local WSL run needs the hashed exports, original Seven caches, coverage.csv, Python with NumPy and a .NET SDK. The source includes a textual snapshot of the combined labeler only for offline engine reconstruction. No indicator deployment is necessary.

From the ClickTrader project root, use the following commands with the existing local inputs. Search writes a disposable cache.npy next to the scripts. Results go into analysis_output/mesz26_balance. The HTML narrative describes this data snapshot.

```bash
sha256sum -c analysis_output/mesz26_balance/inputs.sha256
PYTHON="$PWD/research/seven/.venv/bin/python"
for step in prepare search diagnostics verify report
do
    "$PYTHON" "research/pinbar/balance/$step.py" || exit 1
done
```

For background on model selection and simulated execution, see [Bailey et al. on backtest overfitting](https://escholarship.org/uc/item/4w1110bb) and [NFA guidance on hypothetical performance](https://www.nfa.futures.org/rulebooksql/rules.aspx?RuleID=9025&Section=9).
