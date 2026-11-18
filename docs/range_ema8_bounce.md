# RangeEMA8Bounce — preceding-pattern relaxation

Subsequent [failure-distance research](ema8_failure_distance_study_2026_11_11.md)
compares smaller adverse-price classification barriers. It does not change this
indicator's entries or implement a trading stop.

Subsequent [minimum-tail testing](ema8_tail_filter_study_2026_11_11.md) found no
convincing improvement from a minimum rejection-tail requirement. No tail-size
filter was added; the implementation below remains the current baseline.

Implemented November 11, 2026 at the user's request. `RangeEMA8Bounce.cs` no
longer requires two trend-colored candles followed by exactly two countertrend
candles before the signal. The preceding candle pattern is unrestricted.

The change also removes that pattern gate from shallow touches below one tick.
It does not make a one-tick near miss qualify: actual contact with EMA8 is
still required. The old two-bar pattern remains informational in audit/report
text, clearly labeled as informational, rather than an acceptance condition.

`RangeBarDiagnostic.cs` was updated in both the exported `Ema8Bounce` snapshot
and the readable per-bar report so they continue to match the display indicator.
The prior pattern helper remains for informational reporting. Other diagnostic
signal families and the live `RangeBarTrading` detector were not changed.

## Conditions retained

- Direction follows current EMA8/EMA24 order; only those EMAs affect entries.
- Current gap at least four ticks and at least half the completed bar's range.
- Best directional three-bar slope in the recent seven readings at least 39°
  for both EMA8 and EMA24.
- Signal bar actually intersects EMA8 and closes on its trend side.
- Trend-colored or zero-body signal candle.
- Penetration uses the original half-tick rounding and 4.5-tick cap, with actual
  shallow contacts below one tick also allowed.
- Signal rejection extreme extends at least one tick beyond both preceding
  lows for a long, or both preceding highs for a short.
- All display timing, drawing, audit directory and other inputs are retained.
- No new time-of-day filter or profit-taking/position-management rule added.

The nine-tick gap and optimized slope/shape candidates from prior research were
not applied. This implementation changes only preceding-pattern acceptance and
the corresponding diagnostic text.

## Historical verification

Same six-tick MESZ26 export, 27 clean sessions, independent signal evaluation,
and 06:30–14:00 Pacific/chart-time research window. Reaching +6 ticks before
−12 ticks classifies success; those levels are not assumed actual exits.

| Entry rules | Signals | Signals/day | Success percentage |
|---|---:|---:|---:|
| Before: strict preceding pattern | 469 | 17.37 | 72.92% |
| After: unrestricted preceding pattern | 1,531 | 56.70 | 72.76% |

The later six-day segment was 72.19% before and 69.65% after. All dates were
previously examined; the aggregate similarity is not a promised future rate.
The user authorized the broader pattern after reviewing these tradeoffs.

Validation replay extracted and compiled the actual production methods from
the indicator, diagnostic snapshot, and diagnostic readable report. All three
agreed with the exact researched `pattern=any` reference on **11,285 candidate
bars / 33,855 comparisons**, with zero mismatches. Both full source files also
compiled against the installed MultiCharts SDK assemblies.

Reproduce:

```bash
python3 tools/check_ema8_pattern_relaxation.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

The [verification record](../analysis_output/ema8_pattern_relaxation_2026_11_11/verification.json)
stores current source/data hashes, compilation checks and comparison counts.
The adjacent `summary.csv` records before/after classifications by period.

The files were compiled for validation only. Reimport/recompile
`RangeEMA8Bounce.cs` and `RangeBarDiagnostic.cs` in MultiCharts and recalculate
the chart to activate the changed display and export rules. Generate a new
diagnostic export for research using the newly broadened signals; previous
exports and research results retain their original historical definitions.
