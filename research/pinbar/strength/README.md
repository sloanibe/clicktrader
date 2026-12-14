# Swing retest research

The review runs offline. Open index.html and choose a contract and rule. Each ledger starts from the first eligible signal per session independently. Overlapping trades between rules must never be summed. All figures are per contract in ticks before commissions.

## Reproduce

Run the Python files in research/pinbar/strength in this order with Python 3 and NumPy.

1. compare.py builds the 378 combinations and rolling tests. Each of 21 strength rules uses 9 room bands and 2 bar counts. The 24 EMA guard and 8/24 ordering always apply. The ranking requires 70% coverage. The score weights base results twice as much as either adverse entry or target confirmation, reserves one tick per trade, adds four times wins minus four times losses and penalizes missed dates by two ticks each. Unresolved entries count as stops for ranking only.
2. check.py compares ADX variations. decision.py audits the shortlisted entries with an independent ADX and boundary check, then tests single changes to the rules. variants.py adds delayed and interrupted setups. location.py compares wick distances from each bar's own 24 EMA and audits the strict touch ledger. A negative distance indicates penetration.
3. report.py optionally takes a destination directory. Run against the original snapshots. The HTML narrative describes this dataset.

Local source data required for regeneration are the MESZ26_7tick_displacement_bars.csv under the DATA path in study.py and MESU26-Tick-Ask.npz and MESU26-Tick-Ask-2.npz under research/seven/cache. The archive includes results, code and cropped chart windows. It omits full source feeds.

## Conventions

Z covers 30 MESZ26 sessions. U uses 32 discovery dates from coverage.csv. Data are seven-tick ask bars. Times are Pacific. MESU26 has different density and second-resolution timestamps. Directional slopes are atan of ticks per bar over three bars in degrees. Measure strength before the pullback. ADX is Wilder-smoothed. The sign of the DI spread must agree. For fresh highs, the most recent two-left and two-right confirmed high within 60 same-date bars must be exceeded by at least a tick, including all intervening highs. Reverse for lows. A wick touching the 24 EMA includes crossing it. Use the current closed bar's EMA.

Each signal enters at the close. Start scoring with the next bar and freeze the original target. Stop on the first boundary reached. Gaps through a stop use the adverse open. End tracking at invalid bars, gaps above 15 minutes, date changes or 13:00. The open column counts unresolved trades, which are excluded from realized metrics. No open entries in the five displayed first-trade ledgers. Each regular exit costs two ticks. The extra column reserves one more tick. Entry and through change fill or target confirmation by one tick. Both and stress in summary tables include both changes and the third cost tick. Row-level both_net excludes the third tick. Old means a matched +7/−14 bracket. This differs from running the existing morning strategy.

First means first eligible entry. AM ends entries before 08:00. All means non-overlapping entries. Plan allows up to three trades, quitting after +7 and blocking a trade if its modeled full loss would take the day below −32. Earlier and later split Z 20/10 and U 16/16. Drawdown uses closed trades. These are exploratory comparisons after many trials. Test fixed rules on unseen bid and ask data before drawing conclusions.
