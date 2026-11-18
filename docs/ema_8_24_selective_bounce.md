# RangeBar-8–24 EMA Selective Bounce

Display-only MultiCharts .NET indicator. Source:
[RangeBarEMA824SelectiveBounce.cs](../RangeBarEMA824SelectiveBounce.cs).

It plots close-based EMA8 in green and EMA24 in purple across the chart,
including outside the signal window. Lines update on live bars; arrows are
created only when a signal bar completes.

## Signals

Both setups use **06:45 inclusive through 14:00 exclusive**, in the chart's
timezone. Use the chart/Pacific timestamps used in the research. Every
qualifying completed six-tick bar is marked; there is no first-trade/day
limit or virtual-position lock.

- Green arrow, `8`: current baseline EMA8 bounce plus current EMA8/EMA24
  separation of at least **11 ticks**, current directional three-bar EMA8 slope
  **at least 40°**, and Wilder RSI(28) **≥60 long / ≤40 short**.
- Purple arrow, `24`: current baseline EMA24 bounce plus current **three-bar**
  EMA24 slope of at least **30° in the trade direction**. The original
  five-reading-average 20° slow-slope requirement remains. The current directional
  three-bar EMA8 slope must also be **at least 40°**. RSI does not filter EMA24.
- Orange arrow, `8+24`: if both setups qualify on the same bar, draw one
  shared marker. The default 11-tick gap on six-tick bars normally prevents
  this overlap; it is handled if the gap input is deliberately reduced.

Long arrows appear two ticks below the signal low; shorts two ticks above
the high. Labels are four ticks outside the bar. Bar-number anchoring keeps
signals distinct when multiple range bars share a timestamp. Repeated close
callbacks do not duplicate the same bar's drawings.

### Baseline gates retained

EMA8: current 8/24 order; both EMAs have a directional three-bar slope of 39°
or more among readings ending now through six bars ago; actual contact with
EMA8; trend-side close; matching or zero body; the existing half-tick-rounded
penetration rule (shallow 0–1 ticks accepted, otherwise rounded 1–4.5 ticks);
and a rejection extreme at least one tick beyond both previous extremes.
The additional current 11-tick gap retains the original minimum-gap gates.

EMA24: current 8/24 order; best recent seven-reading EMA8 three-bar slope
at least 18°; five-reading-average EMA24 three-bar slope at least 20°; average
absolute 8/24 separation over five bars at least 3 ticks, reduced to 2 only if
the current EMA8 three-bar slope is at least 20°; contact or a one-tick near
touch of EMA24; strict trend-side close and strict directional body. Add
the current EMA24 three-bar minimum 30°.

Short rules mirror long rules. The slope angle is
`atan2(EMA[now] - EMA[three bars ago], 3 * tickSize)` in degrees, rather than
the literal angle on the screen. RSI confirms the EMA8 source only. No EMA50,
Stochastic, or ADX criterion is used. There are no order-placement or exit-management calls.

## Inputs

| Input | Default | Meaning |
|---|---:|---|
| ShowDisplay | true | Both lines and signal markers visible |
| ShowEMALines | true | Show the two EMA overlays while retaining markers |
| StartTime | 645 | Common HHmm signal start for both setups |
| EndTime | 1400 | Common HHmm exclusive cutoff |
| Minimum8SeparationTicks | 11 | Current gap minimum; cannot go below baseline 4 |
| Minimum24SlopeDegrees | 30 | Current three-bar EMA24 slope minimum |
| MinimumCurrent8SlopeDegrees | 40 | Current directional three-bar EMA8 slope minimum for both sources |
| Use8RsiFilter | true | Require RSI confirmation on EMA8 signals |
| RsiLength | 28 | Close-based Wilder RSI period |
| Minimum8DirectionalRsi | 60 | Long RSI minimum; short maximum is 100 minus this input |

EMA lengths remain 8/24. Signals require six-tick completed bars and sufficient
history for ten EMA readings. RSI is seeded with the first 28 completed close
changes and then uses Wilder smoothing across all hours. It advances only once
per completed bar, including when lines/markers are hidden; it resets on chart
recalculation. EMA8 waits for RSI readiness while the filter is enabled. EMA24
qualification does not depend on RSI readiness. It is a confirming value, not an
additional RSI plot. For MES, six ticks are 1.5 points. Timestamps
are used directly, without an automatic timezone conversion.

## Import / setup

1. Open PowerLanguage .NET Editor and create a new **C# Indicator** for
   **RangeBar-8-24 EMA Selective Bounce**. If the editor requires an identifier-style
   study name, use **RangeBarEMA824SelectiveBounce**, matching the source class.
2. Replace the generated code with the entire supplied source and compile.
3. Add the new indicator to the MES six-tick range chart, using the symbol's
   price scale. Leave the default inputs for the agreed 06:45–14:00 version.
4. If updating an existing study, explicitly confirm the four new inputs above;
   existing chart input values may persist. Update RangeBarDiagnostic as well
   using its matching `Selective824` inputs.
5. Recalculate the chart. Both EMA lines and historical closed-bar signals
   should appear. Existing separate bounce studies can remain separate.

Set `Use8RsiFilter=false` for the slope-only comparison. To reproduce the
previous selective rules, also set `MinimumCurrent8SlopeDegrees=-90`.

The supplied file is compiled for validation; it has not been registered or
attached to a live chart automatically. A Windows desktop source copy and
setup instructions are provided for import.

## Relation to first-trade research

This is a new all-signals display variant: the 24 setup starts 06:45 rather
than 07:00, and later qualifying signals are also marked. The previous 26/27
first-daily result does not describe the success rate of all these arrows.
The frozen daily-validation protocol and the existing separate 8/24 indicators
are unchanged. The current selective indicator implements the locked candidate
from the [recent-weighted recalibration](selective824_recalibration_2026_11_12.md).
The filters are fixed inputs, not a live daily optimizer. Its historical minimum
of one signal per usable day does not force a trade or guarantee future coverage.

## Validation

```bash
python3 tools/check_ema824_selective_bounce.py
```

The checks execute the actual indicator against display stubs to exercise
line visibility, live-bar suppression, close-only arrows, repeated callbacks,
same-timestamp bars, multiple same-day signals, source labels and cleanup.
The full study is also compiled against the installed MultiCharts SDK.

The actual study passes 50 indicator/engine checks and 78,214 replay comparisons
against the original baseline rules plus current-slope and independently computed
Wilder RSI confirmation. Both this study and the standalone diagnostic compile
against the installed SDK.

The latest export supplies another 80,902 diagnostic-versus-chart comparisons,
with zero mismatches. The implemented arrows reproduce all 212 selected signals
on the 27 clean pre-November-12 sessions and all nine locked signals in the
excluded day's partial export. See [implementation verification](../analysis_output/selective824_recalibration_2026_11_12/implementation_verification.json)
and [indicator checks](../analysis_output/ema824_selective_bounce_updated_2026_11_12/verification.json).
These are signal-parity checks; they do not establish a future win rate.
