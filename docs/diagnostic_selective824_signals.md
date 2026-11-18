# Selective 8–24 bounce signals in RangeBarDiagnostic

[RangeBarDiagnostic.cs](../RangeBarDiagnostic.cs) now includes the signals from
[RangeBar-8-24 EMA Selective Bounce](ema_8_24_selective_bounce.md) in single-bar
inspection, selected-range reports, and full-chart CSV/Markdown exports.

The diagnostic recomputes the indicator's exact completed-bar rules from the
same chart bars and close-based EMAs. It does not scrape drawing objects or
read another indicator instance. Its embedded rule engine is identical to the
selective indicator's engine; the checker enforces this equality. The diagnostic
still compiles as a standalone study.

## Matching chart settings

Use the same chart, loaded history, timezone, and these matching inputs:

| Diagnostic input | Selective indicator input | Default |
|---|---|---:|
| Selective824StartTime | StartTime | 645 |
| Selective824EndTime | EndTime | 1400 |
| Selective824Minimum8SeparationTicks | Minimum8SeparationTicks | 11 |
| Selective824Minimum24SlopeDegrees | Minimum24SlopeDegrees | 30 |
| Selective824MinimumCurrent8SlopeDegrees | MinimumCurrent8SlopeDegrees | 40 |
| Selective824Use8RsiFilter | Use8RsiFilter | true |
| Selective824RsiLength | RsiLength | 28 |
| Selective824Minimum8DirectionalRsi | Minimum8DirectionalRsi | 60 |

Both sources start at 06:45 inclusive, and stop at 14:00 exclusive. Signals
require completed six-tick bars and the full baseline filters. There is no
first-trade/day limit. Both setups require current directional three-bar EMA8
slope ≥40°. EMA8 additionally requires Wilder RSI(28) ≥60 for long signals or
≤40 for shorts; EMA24 has no RSI requirement. EMA50 is not a selective-signal criterion. Display
visibility settings do not change qualification; the diagnostic records qualifying
signals even if the selective indicator display has been hidden.

## Added CSV columns

These columns are appended after the existing columns, preserving their order.

| Column | Meaning |
|---|---|
| Selective824Signal | 0 = none; +1/-1 = EMA8 long/short; +2/-2 = EMA24 long/short; +3/-3 = both long/short |
| Selective824Direction | +1 long, -1 short, 0 none |
| Selective824Sources | 8, 24, 8+24, or NONE |
| Selective824Ema8 | True if the selective EMA8 setup qualifies |
| Selective824Ema24 | True if the selective EMA24 setup qualifies |
| Selective824StartTime | Configured HHmm start |
| Selective824EndTime | Configured HHmm exclusive end |
| Selective824Minimum8SeparationTicks | Configured current-gap threshold |
| Selective824Minimum24SlopeDegrees | Configured current three-bar EMA24 slope threshold |
| Selective824MinimumCurrent8SlopeDegrees | Configured current three-bar EMA8 threshold for both sources |
| Selective824Use8RsiFilter | Whether EMA8 RSI confirmation is enabled |
| Selective824RsiLength | Wilder RSI length |
| Selective824Minimum8DirectionalRsi | Direction-aligned RSI minimum for EMA8 |
| Selective824Rsi | Raw close-based Wilder RSI; blank during warmup |
| Selective824DirectionalRsi | RSI long / 100−RSI short using current EMA order; blank during warmup or neutral order |

The report includes unique signal-bar totals, source totals, long/short totals,
and active selective settings. A bar qualifying for both sources counts once
in the unique total and once under each source. Per-bar reports identify the
signed signal, direction, source, raw RSI, and active confirmation settings.
RSI is maintained once per completed bar across all chart hours, before the
initial diagnostic capture window, and resets on recalculation. With matching
history and inputs, the diagnostic and selective indicator share identical rule
and Wilder RSI implementations. Repeated callbacks cannot advance smoothing.

The existing Ema8Bounce/Ema24Bounce fields and forward-outcome calculations
retain their existing meanings. Those outcome fields still use the diagnostic's
configured horizon/target/stop; this addition does not convert them into the
separate research study's success labels.

## Update and export

1. Open the existing **RangeBarDiagnostic** study in PowerLanguage .NET Editor.
2. Replace its source with the updated desktop **RangeBarDiagnostic.cs** and compile.
3. Recalculate the chart so historical snapshots include the new fields.
4. Check the diagnostic's selective inputs against the selective indicator.
5. With no range selection in progress, hold **Alt+A and left-click** to export
   the full chart again. Alt+D and two bar selections still exports a range.

Existing exports remain unchanged; a fresh export is needed for the new columns.
This source update has not been installed into the running chart automatically.

## Verification

```bash
python3 tools/check_diagnostic_selective824.py \
  --dataset /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-11-12_090802.csv
```

The full diagnostic is executed against SDK stubs, testing actual snapshot
capture, report generation, CSV fields, callbacks, time boundaries, custom
settings, source overlap, and separate bars sharing timestamps. It also compiles
independently against the installed MultiCharts SDK.

The latest MESZ26 export supplies 80,902 replay comparisons, with zero
diagnostic/indicator-arrow mismatches; 98 full diagnostic/export checks pass. These are rule-parity
checks rather than new performance results. See
[verification.json](../analysis_output/diagnostic_selective824_updated_2026_11_12/verification.json).
