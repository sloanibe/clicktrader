# RangeBar-HeikinAshi Momentum

Research and first MultiCharts.NET prototype, October 17, 2026.

## Intended use

The trader identifies a strongly trending range chart, with price pulling back
to its 8 or 24 EMA. This oscillator runs beneath the **two-second Heikin Ashi
chart** and highlights a local impulse, contraction, and recovery sequence.
It does not read the other chart, verify an EMA touch, establish the range
trend, place orders, or define stops/exits. Its LONG/SHORT plots are timing
candidates that require the trader's range-chart context.

Source: [`RangeBarHeikinAshiMomentum.cs`](../RangeBarHeikinAshiMomentum.cs).
The C# class is `RangeBarHeikinAshiMomentum`; the main plot is named exactly
**RangeBar-HeikinAshi Momentum**. HeikinAshi is one word. Use that display name
in the study's chart label/description where supported; C# identifiers cannot
contain spaces or hyphens.

## Research comparison

These are documented concepts and author descriptions, not performance tests
on this system. Public script source was not retrieved or audited, and no
third-party script code was copied into this independent implementation.

| Candidate | What it measures | Assessment for this task |
|---|---|---|
| [Stochastic](https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/fast-stochastic) | Close location within a rolling high-low range | Useful baseline. It measures price position rather than the shrinking HA body itself; a shallow correction need not reach a fixed oversold zone. |
| [StochRSI](https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/stochrsi) | RSI location within its rolling RSI range | Responsive comparator. Small RSI variations can span much of its scale, so an extreme reading does not establish an appreciable price move. |
| [Stochastic Momentum Index](https://www.tradingview.com/support/solutions/43000707882-stochastic-momentum-index-smi/) | Double-smoothed close displacement from the high-low midpoint, normalized by smoothed range | Strongest conventional comparator: centered scale and signal line fit the intended display. Still measures price location rather than HA body contraction. Smoothing adds response delay. |
| [MACD](https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/macd) | Fast EMA minus slow EMA, plus a signal EMA | A useful continuation-momentum comparison. Its multiple averages may add too much delay at conventional lengths for short pullbacks; that is a design concern, not a measured result here. |
| [HARSI, JayRogers](https://www.tradingview.com/script/1o4oWbEx-Heikin-Ashi-RSI-Oscillator/) | HA-style oscillator candles derived from RSI | Despite its name, it is not a direct measurement of price-HA body size. Author documents bar-close precautions for alerts. Useful alternate view, but not the closest translation of the observed pattern. |
| [Heikin Ashi Oscillator Trend Engine, MYNAMEISBRANDON](https://www.tradingview.com/script/GBzAC66a-Heikin-Ashi-Oscillator-Trend-Engine/) | Author describes signed HA range behavior, normalization, smoothing, and optional additional layers | Closest public concept found. Its described range engine is broader than the requested body-contraction/recovery tool. No claim about its source implementation or trading performance is made. |

**Decision:** implement a small, original HA-body oscillator first, retaining
SMI as the leading conventional comparator. The custom implementation directly
measures the candle behavior of interest and makes each candidate's sequence
auditable. More complicated formulas have not been shown to improve this setup.

The earlier [HA expansion exploration](heikin_ashi_pullback_expansion_analysis.md)
did not establish executable profitability and did not isolate entry-timing
improvement on identical, prequalified range-chart EMA pullbacks. Do not use
that study's rates as performance estimates for this new oscillator.

## Calculation

For each bar:

```text
body  = HA close - HA open
scale = max(instrument tick size,
            mean(HA high - HA low over the preceding BaselineBars))
raw   = 100 * body / (scale + abs(body))
M     = EMA(raw, MomentumLength)
S     = EMA(M, SignalLength)
```

`raw`, `M`, and `S` remain between -100 and +100 for valid finite input.
A body equal to the baseline span maps to +/-50; half that span maps to
+/-33.33. This is not a probability or buying/selling volume measurement.
The current candle is excluded from its own scale. A tick-size floor and an
absolute trigger-body floor suppress exaggerated readings in quiet periods.

**Source distinction:** on a native HA chart, the scale uses **HA spans**, not
underlying ordinary-price ATR. Raw OHLC cannot be recovered uniquely from HA
OHLC. This deliberately avoids requiring a second series in the first version.
If `ChartBarsAreHeikinAshi = false`, standard HA values are calculated from
the ordinary chart OHLC, and the same HA-span normalization is used. Setting
this incorrectly on a native HA chart would calculate HA twice.

HA's recursive averaging can produce shrinking bodies during a stationary
market. A doji therefore indicates weak HA direction, not proven exhaustion.
[MultiCharts documents the HA formulas and synthetic-price distinction](https://www.multicharts.com/trading-software/index.php?title=Heikin-Ashi).

## Long timing sequence

All state transitions use completed bars. The short sequence is mirrored.

1. After baseline warm-up, `M >= ImpulseLevel` establishes a local impulse.
   Each subsequent qualifying impulse bar refreshes it.
2. At least `MinimumPauseBars` consecutive bars with `M <= PauseLevel` arm a
   pause. `M` may stay slightly positive: a deep oversold excursion or color
   change is not required. Moderate negative readings also qualify. This is
   weak directional momentum, not a strict geometric doji requirement.
3. On a later completed bar, `M` must cross **strictly above** `RecoveryLevel`,
   exceed `S`, and rise from the prior bar. The HA body must be bullish and at
   least `MinimumBodyTicks` instrument ticks. Print one green LONG timing dot.
4. A signal consumes that cycle. A new impulse and pause are required before
   another signal. A continuing surge alone cannot produce repeated dots.

A long cycle is invalidated if `M <= -ImpulseLevel`. It also expires when the
last impulse or start of the pause is more than `SetupExpiryBars` bars old.
If the crossing bar fails the signal-line or absolute-body condition, no
delayed signal is granted merely because momentum remains above the threshold.
It must cross again while the cycle remains valid, or form a new cycle.

There is no swing-pivot confirmation, future-bar lookup, divergence detection,
or automatic cross-chart filtering. Lowering RecoveryLevel does not guarantee
an earlier signal: the pause, signal-line and body requirements still apply.

## Starting inputs

These are engineering starting values for visual review, **not optimized or
validated trading settings**.

| Input | Default | Meaning on two-second bars |
|---|---:|---|
| ChartBarsAreHeikinAshi | true | Read native HA OHLC directly |
| BaselineBars | 20 | Approximately 40 seconds of preceding HA spans |
| MomentumLength | 2 | Light smoothing of normalized body |
| SignalLength | 3 | Short EMA of momentum |
| PauseLevel | 15 | Weak directional momentum boundary |
| RecoveryLevel | 20 | Long threshold; short threshold is -20 |
| ImpulseLevel | 35 | Local impulse boundary; mirrored for shorts |
| MinimumPauseBars | 2 | Two consecutive weak readings before arming |
| SetupExpiryBars | 12 | Maximum impulse/pause age, roughly 24 seconds |
| MinimumBodyTicks | 0.5 | Minimum directional HA body on crossing bar |
| SignalDirection | 1 | 1 long only, -1 short only, 0 both |
| ShowLivePreview | true | Show muted forming-bar momentum; no candidate dots |
| EnableTimingAlerts | false | Optional completed-bar timing alerts |
| ResetGapSeconds | 30 | Clear context and rewarm after a larger timestamp gap |

Requirements: `0 <= PauseLevel < RecoveryLevel < ImpulseLevel < 100`, positive
lengths, `SetupExpiryBars > MinimumPauseBars`, and a valid instrument tick size.
Time durations are approximate because missing trade intervals can leave gaps.

## Install and read the panel

1. In PowerLanguage .NET Editor create a C# **Indicator** named
   `RangeBarHeikinAshiMomentum`. Replace its generated source with the source
   file above and compile. It is one self-contained file.
2. Add it to the same contract's **two-second Heikin Ashi chart**, in a separate
   subchart. `[SameAsSymbol(false)]` supplies that placement default.
3. Leave `ChartBarsAreHeikinAshi = true`. Enable **Update on Every Tick** in
   the study settings if you want the live preview. The input does not change
   chart interval or platform calculation frequency.
4. Keep the range chart's 8/24 EMA setup as your visual eligibility filter.
   Start with long-only timing while reviewing upward trends; select -1 for
   downward trends or 0 for both. Direction input changes require recalculation.
5. Blue line: momentum. Gold line: its signal EMA. Histogram: that same
   momentum, colored for strengthening/weakening; it is not `M - S`.
   Gray lines mark the pause band; green/red lines mark recovery thresholds.
   Orange dots at the pause boundary mean an armed completed-bar cycle.
   Large green/red dots on momentum mark completed LONG/SHORT timing candidates.
6. To receive alerts enable the input **and** MultiCharts' indicator Alerts
   setting. Alerts are restricted to the last completed chart bar, and a
   duplicate callback cannot alert twice. Historical recalculation can still
   evaluate the last bar; platform alert settings determine delivery behavior.

The forming-bar line is slate gray and may move or reverse. No provisional
LONG/SHORT or armed dot is plotted. Internal state is derived from the last
completed bar on every tick, so tick frequency cannot manufacture consecutive
pause bars or compound the smoothing. Confirmed results remain fixed for the
same input history/settings, subject to platform/data corrections or reloads.

Context resets after gaps, backwards timestamps, or skipped bar numbers. The
HA recursion in ordinary-OHLC mode still carries its prior completed HA values
across a time gap; normalization, smoothing, and setup state rewarm. Reloading
with different starting history may change seeded HA/EMA values near the start.

## Validation and next experiment

Run:

```bash
python3 tools/check_heikin_ashi_momentum.py
python3 tools/check_heikin_ashi_momentum.py \
  --replay /mnt/c/rangebar_diagnostics/HeikinAshiDiagnostic_2026-09-14_224625.csv \
  --output /tmp/rangebar_ha_momentum_replay.csv
```

The harness extracts and executes the actual C# engine, testing mirrored
recovery cycles, flat data, threshold/body gates, expiration, adverse reversal,
rearming, duplicate closes, source modes, and intrabar-preview independence.
The full indicator also compiles against the locally installed MultiCharts
`PLTypes.dll`, `PLStudiesProxy.dll`, and `PLCommon.dll` using .NET Framework.
Chart placement, colors, and live alert delivery still need a MultiCharts chart
check; command-line compilation cannot verify those behaviors.

Replay is a calculation/integrity check only. It does not apply the range-chart
EMA setup or measure fills or P&L. No threshold search has been performed.
The saved MESU26 export replay completed across **1,131,799 HA bars**, producing
14,624 long timing candidates before any range-chart eligibility filter.
These counts establish that the engine ran on the export; they are not
independent trades or an estimate of useful opportunity frequency.

The [PNG preview](../analysis_output/rangebar_heikinashi_momentum_preview.png)
and [SVG preview](../analysis_output/rangebar_heikinashi_momentum_preview.svg)
show the first chronological long candidate with at least 50 preceding replay
bars, at 2026-08-05 06:47:46 chart time. Selection did not use future outcomes.
Recreate it with matplotlib installed:

```bash
python3 tools/plot_heikin_ashi_momentum.py /tmp/rangebar_ha_momentum_replay.csv \
  analysis_output/rangebar_heikinashi_momentum_preview.png
```

Next, freeze the setup definition and compare the same range-bar EMA pullbacks
using (a) existing entries, (b) this timing trigger, and (c) a fixed SMI baseline.
Use fresh dates, synchronized completed information, bid/ask executable prices,
fees, and a fixed stop/target policy. Report missed setups, entry delay, adverse
excursion, and net expectancy, not only win rate. HA prices are not fills.
