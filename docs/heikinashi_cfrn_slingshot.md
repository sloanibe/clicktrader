# HeikinAshi-CFRN Slingshot

Separate experimental MultiCharts.NET indicator for the two-second HeikinAshi
chart. Source: [HeikinAshiCFRNSlingshot.cs](../HeikinAshiCFRNSlingshot.cs).
The existing `RangeBarHASlingshot.cs` and `RangeBarSlingshot.cs` are unchanged.

This is our own experimental design, not a verified copy of CFRN's proprietary
formula. It now provides four slow-cycle calculations with the original fast
HA momentum left intact.

**Revision v4:** defaults to **body momentum from completed ten-second HA candles**
(`CycleMode = 3`). The fast green uses the existing two-second chart. The slow
cycle uses the same body-momentum formula on a separate ten-second stream,
constructed from **ordinary two-second OHLC before applying HA**. It does not
smooth or resample green. This is the first experiment in the requested
two-clock design; ten seconds has not been established as an optimal interval.

Mode 0 retains the previous nested stochastic, mode 1 the v3 Ehlers band-pass,
and mode 2 long-horizon TSI. Those calculations remain available.
`ShowCycleComparison` overlays the three earlier candidates without using them
for signals. The independent brown stochastic reference is now hidden by default.

Keep `UseOriginalHAFast = true`, `BodyBaselineBars = 20`, and `BodyFastLength = 2`
to preserve the original green values and +/-20 crossings. The false setting
still allows comparison with the v1 nested-stochastic green. No slow-cycle
parameter changes the original green's values or visibility.

## Install and read

1. In PowerLanguage .NET Editor, create a **C# Indicator** named
   `HeikinAshiCFRNSlingshot`. Replace its generated source with the complete
   source file and compile. Its principal plot is named **HeikinAshi-CFRN Slingshot**.
2. Add it to a separate pane beneath the two-second HA chart. Keep
   `ChartBarsAreHeikinAshi = true` when the study receives native HA OHLC.
   For an ordinary-OHLC source, set it to false to calculate HA internally.
   A visual candle style alone may not transform the data supplied to a study;
   use the same verified source setting as the existing HA indicator.
   **For mode 3 on native HA, add a second data series to this same chart:** the
   identical symbol and feed, **ordinary/regular two-second bars**, matching
   session, time zone, quote field, and history coverage. Set `RawDataSeries = 2`.
   This is Data2 in the HA chart, not the separate four-tick range chart.
   It can be displayed in another pane. If the primary itself supplies ordinary
   two-second OHLC, use `ChartBarsAreHeikinAshi = false` and `RawDataSeries = 1`
   instead; the study then calculates both HA streams internally.
3. Green defaults to the **original fast HA body momentum**. The thick cycle is **blue when
   rising**, **red when falling**, and gray within the slope deadband. The thin
   brown line is a separate slow stochastic reference; hide it with
   `ShowSlowReference = false` if desired. Brown does not gate signals.
4. Dark blue **+20** and dark red **-20** horizontal lines are explicitly set
   to width 3 on every calculation. Orange dots show loaded setups, larger blue
   and red dots show long/short releases, and gold dots show a subsequent
   oscillator return to cycle. Gold is not a measured profit or an exit order.
5. Use the separate range chart's trend and 8/24 EMA pullback location to decide
   eligibility. `SignalDirection` can restrict timing candidates to long (1),
   short (-1), or both (0); it does not automate the range-chart context.
6. Enable **Update on Every Tick** for a live green preview. Mode 3's cycle uses
   completed ten-second candles only, so it holds its value between closes;
   there is no forming-ten-second prediction. Current-bar colors are muted
   and no provisional event dots are printed. Alerts require both
   `EnableTimingAlerts = true` and the platform's indicator Alerts setting.

Output prints `HeikinAshi-CFRN Slingshot EXPERIMENT v4` and the active settings.
**After recompiling an existing chart instance, explicitly set `CycleMode = 3`,
`CycleSeconds = 10`, `UseOriginalHAFast = true`, and the correct `RawDataSeries`.**
Existing chart instances can retain their old input values after compilation.
Missing/invalid raw data produces an Output message; green and the levels remain
active, while the mode 3 cycle and timing markers stay hidden. There is no
fallback that aggregates already averaged HA candles.
Set `ShowCycleComparison = true` for visual comparisons, or leave it false to
show only the selected cycle. Use `ShowSlowReference = false` to hide brown.

Mode 3 defaults require **24 complete ten-second candles**, approximately four
minutes of continuous source data. A partial initial candle is discarded.
The original green has its own warmup of 20 preceding
completed bars (first visible at bar 21); changing cycle settings cannot delay
its response or its visibility. Mode 1 still requires 243 preceding chart bars;
TSI requires 183, legacy stochastic 92. Levels remain visible throughout.

## Exact calculation

The default green line exactly matches `RangeBarHASlingshot.cs` with its
20-bar baseline and two-period fast EMA:

```text
bodyScale = max(tickSize, average of the prior 20 completed HA high-low spans)
bodyRaw   = 100 * (HAclose - HAopen) / (bodyScale + abs(HAclose - HAopen))
green     = EMA(bodyRaw, 2)
```

The current bar cannot inflate its own baseline. No cycle setting or stochastic
normalization enters this green calculation. `BodyBaselineBars` and
`BodyFastLength` tune it independently. It is already signed and is not recentered.

### Mode 3: slower-clock HA body momentum (default)

Five ordinary two-second bars ending at `:02, :04, :06, :08, :10` produce the
ordinary candle **ending at `:10`**. Open is the first ordinary open, high/low
the extrema, and close the final ordinary close. Next apply HA:

```text
slowHAclose = (ordinaryOpen + ordinaryHigh + ordinaryLow + ordinaryClose) / 4
slowHAopen  = (previousSlowHAopen + previousSlowHAclose) / 2
slowHAhigh  = max(ordinaryHigh, slowHAopen, slowHAclose)
slowHAlow   = min(ordinaryLow, slowHAopen, slowHAclose)

slowScale = max(tickSize, average of prior 20 completed slow HA high-low spans)
slowBody  = slowHAclose - slowHAopen
cycle     = EMA(100 * slowBody / (slowScale + abs(slowBody)), 2)
```

The first slow HA open is seeded from the first ordinary open, matching this
project's existing internal-HA convention. Its seed influence decays as more
candles arrive. `CycleBodyBaselineBars` and `CycleBodyFastLength` control the
slow calculation independently of `BodyBaselineBars` and `BodyFastLength`.
Although both default to 20/2, their clocks differ: the slow baseline covers
200 seconds of continuous data, versus 40 seconds for green.

The slow value is held between completed candles. Slope is measured over three
**slow candles**, divided by three, and is also held between updates. The
default deadband is therefore 0.1 points per ten-second candle in mode 3;
the earlier modes measure points per chart bar. Holding a completed value
between updates is deliberate; an ordinary pullback can still change it at
the next slow close. This design does not force the line to keep falling.

The source reader processes each completed raw bar once, using only bars-back
indexes and timestamps no later than the primary calculation horizon. If Data2
has not confirmed its matching close, that raw bar is deferred. This can delay
a slow update by one two-second chart bar; it does not revise an earlier marker.
Two-second source gaps reset the slow stream and cancel existing setups. No
empty bars are fabricated. A source more than two seconds behind the primary
time disables timing candidates. Illiquid/overnight sections may therefore
show repeated warmup periods. A fresh contiguous four-minute run is required
after a source reset, regardless of `ResetGapSeconds` for the fast engine.

`CycleSeconds` accepts even values from 4 through 120. Four seconds is the exact
two-bar alternative; five seconds cannot be reconstructed exactly from
two-second OHLC. Start at ten and compare four without changing green.

### Mode 1: Ehlers band-pass (previous v3 default)

Source is HA close on this chart, not a separate range chart. With period `P=80`
bars and bandwidth parameter `delta=0.15`, in radians:

```text
beta  = cos(2*pi/P)
gamma = 1/cos(4*pi*delta/P)
alpha = gamma - sqrt(gamma*gamma - 1)
BP[t] = 0.5*(1-alpha)*(HAclose[t]-HAclose[t-2])
        + beta*(1+alpha)*BP[t-1] - alpha*BP[t-2]
cycle = 100*BP / (BandPassScaleTicks*tickSize + abs(BP))
```

BP is initialized to zero, with both prior source prices set to the first
source close. Warmup is three selected periods plus slope history. The nominal
80-bar cycle is 160 seconds on continuous two-second data. This two-pole
recurrence separates a frequency band instead of renormalizing price's position
within a rolling high/low window.

The default vertical scale is **eight instrument ticks**, or two price points
for a 0.25 tick. This fixed, monotonic compression preserves BP's turning points;
there is no changing range denominator or forced offset below green. Changing
scale affects amplitude, slope deadband, and separation-based signals, so it
should not be treated as a cosmetic control. Period and bandwidth affect the
cycle's frequency response and delay. Longer periods are not uniformly better.

A band-pass rejects sustained slow drift as well as fast noise. During a long
linear trend its output can flatten or oscillate near zero; it is not a complete
trend-direction classifier. It can continue in the old direction after a real
reversal. The separate range-chart trend/location judgment remains necessary.

### Mode 2: TSI comparison

```text
change = HAclose[t] - HAclose[t-1]
TSI = 100 * EMA(EMA(change, 40), 20) /
            EMA(EMA(abs(change), 40), 20)
```

All EMA states start at zero. A denominator <= tickSize*1e-9 gives neutral zero.
TSI measures directional momentum rather than extracting a frequency band.
It can remain negative while rising during a pullback; this was a poor match
for the requested *slope* persistence in the recorded experiment. After price
stops, its numerator and denominator can decay together, retaining a nonzero
ratio for a while; the independent price-range gate suppresses quiet-market setups.

### Mode 0: previous nested stochastic

All rolling windows below include the current candidate bar and trailing
completed bars. For a price stochastic, let

```text
K_n = 100 * (HAclose - lowest(HAlow, n)) /
            (highest(HAhigh, n) - lowest(HAlow, n))

N_n(x) = 100 * (x - lowest(x, n)) /
              (highest(x, n) - lowest(x, n))

fastStage = EMA(K_10, 2)
slowStage = EMA(K_34, 4)

nestedFast = EMA(N_10(fastStage), 3)  # optional v1 green; mode false only
reference = EMA(N_34(slowStage), 3)
legacyCycle = trailing TRIMA(N_23(slowStage), 12)
```

Stochastic outputs are `2 * value - 100`, recentering 0..100 onto -100..+100.
Slope is the change in plotted cycle over the last three completed-bar steps,
divided by three. Color uses a 0.1-point-per-bar deadband by default.
Mode 0 recalculates on each chart bar; it is never forced to agree with a trend.

TRIMA(12) is explicitly **SMA(6) followed by SMA(7)**. Its trailing weights are
`1,2,3,4,5,6,6,5,4,3,2,1`, divided by 42. This uses no future bars or centered
plot shifts. Other platforms can interpret a TMA length differently.

Price windows narrower than two ticks produce neutral first-stage inputs and
suppress/cancel timing setups. An exactly collapsed nested-oscillator window
holds its last normalized value; a collapsed price window instead feeds neutral
values. These conventions avoid division by zero while letting quiet prices
return the lines to neutral. Nested normalization can still amplify small changes
or change as old extremes leave a window.

Each selectable cycle is independent of the green line. A selected cycle can
still turn during a pullback and can lag a real reversal. With the restored green,
its +/-20 crossings have the earlier HA momentum meaning. In optional nested
mode, those levels correspond to 60/40 on a conventional stochastic scale.
Mode 3 measures the same body-momentum concept on different clocks; the older
cycles use other formulas. Separation/convergence remains a visual heuristic,
not a measured amount of stored energy or a probability. Restoring the
green values does not restore the old indicator's entry dots: cycle qualification,
separation, and return rules still use this experimental cycle. Gold convergence
events can be much less frequent. A crossing by itself need not print a release.

## Timing sequence

Long rules follow; short rules are mirrored:

1. Establish a recent impulse: cycle slope exceeds `MinimumCycleSlope` and fast
   is at or above +20. The cycle may be below zero: direction depends on slope.
2. Load after fast falls strictly below -20 and lies at least 25 points below
   cycle. Require the chosen number of consecutive qualifying bars. The cycle
   may flatten during loading but must not develop a clearly opposing slope.
3. Release once fast crosses back **above -20**, rises, and closes its distance
   to cycle while remaining more than three points below it. A leap directly
   into the cycle clears the setup instead of creating a late release.
4. Emit one later gold return marker when fast continues toward cycle and its
   directional separation is three points or less, including crossing it.

Loaded/released setups cancel if the cycle slope reverses beyond the deadband,
underlying price range is insufficient, or their stage expires. By default the
expiry is 30 bars, measured from the latest impulse before loading, the first
qualifying load once loading starts, and the release once released. A fresh
impulse/load is required for another release. A failed setup need not return.
In mode 3, lost/stale raw data or a new source generation also clears the setup.
The **short** release is green crossing **below +20** after loading above it;
the long mirror is green crossing above -20. The range chart's 8/24 EMA context
remains a separate eligibility decision.

This differs deliberately from the earlier indicators' cycle-sign gate. For
example, a **falling cycle above zero can support a short timing candidate**.
Historical candidates therefore differ; the two old indicators retain their
original calculations and markers.

## Inputs

| Input | Default | Meaning |
|---|---:|---|
| ChartBarsAreHeikinAshi | true | Consume supplied HA OHLC without converting twice |
| UseOriginalHAFast | true | Original body momentum; false selects the v1 nested green |
| BodyBaselineBars / BodyFastLength | 20 / 2 | Prior HA range baseline / green EMA; independent of cycle |
| CycleMode | 3 | 0 stochastic, 1 band-pass, 2 TSI, 3 slower-clock HA body |
| RawDataSeries | 2 | Matching ordinary two-second source in this chart; mode 3 only |
| CycleSeconds | 10 | Even 4..120; aggregate ordinary OHLC before calculating HA |
| CycleBodyBaselineBars / CycleBodyFastLength | 20 / 2 | Prior slow HA range baseline / slow momentum EMA |
| BandPassPeriod / BandPassBandwidth | 80 / 0.15 | Selected cycle length in chart bars / bandwidth parameter |
| BandPassScaleTicks | 8 | Fixed vertical compression scale in instrument ticks |
| TsiLongLength / TsiShortLength | 40 / 20 | Long and short EMA lengths for the TSI candidate |
| ShowCycleComparison | false | Show other candidates; only the selected cycle gates signals |
| FastLookback / FastSmoothing | 10 / 2 | Fast price gate window / first optional nested-stage EMA |
| FastNormalizeLookback | 10 | Second normalization for optional nested green only |
| OutputSmoothing | 3 | Brown EMA and optional nested-green EMA; no effect on original green |
| SlowLookback / SlowSmoothing | 34 / 4 | Separate slow price measurement |
| SlowNormalizeLookback | 34 | Brown reference's second normalization |
| CycleNormalizeLookback | 23 | Mode 0 cycle's second normalization |
| CycleSmoothing | 12 | Mode 0 total trailing triangular window length |
| CycleSlopeBars / MinimumCycleSlope | 3 / 0.1 | Slow-candle steps in mode 3, chart-bar steps otherwise / deadband |
| MinimumPriceRangeTicks | 2 | Minimum span in both price lookback windows |
| PullbackLevel / MinimumSeparation | 20 / 25 | Countertrend excursion / cycle separation |
| MinimumLoadBars / SetupExpiryBars | 1 / 30 | Consecutive load bars / stage expiry |
| ConvergenceBand | 3 | Return-to-cycle proximity |
| SignalDirection | 0 | Both (0), long only (1), short only (-1) |
| ShowSlowReference / ShowLivePreview | false / true | Brown reference / intrabar green preview; slow mode 3 stays committed |
| ShowStretchHistogram / EnableTimingAlerts | false / false | Fast minus cycle, orange when loaded / alerts |
| ResetGapSeconds | 30 | Reset after longer gaps; 0 disables elapsed-time resets |

Backward timestamps and skipped bar indexes also reset normalization, smoothing,
and setups. Warmup restarts. In ordinary-OHLC mode, HA recursion retains the
previous completed HA open/close across gaps, matching the existing HA studies.
Settings changes require normal platform recalculation.

## Verification and preview

The checker extracts the **actual production engine**, plus the original
`RangeBarHASlingshot` engine, into its C# harness. **204,379 checks passed**, and
the complete indicator compiled against the installed MultiCharts.NET SDK.
Coverage includes:

- Independent direct tick-to-slow-candle OHLC and body-momentum references for
  4-, 10-, and 20-second cycles, with multiple EMA lengths.
- Unchanged green values/readiness across cycle modes; existing native/internal
  HA source and gap tests remain in place.
- Slow-clock slope held between closes; no committed cycle change from a
  partial candle; incomplete initial buckets discarded.
- Source gaps, stale/future data, backward timestamps, changed/duplicate closed
  source bars, and loaded-setup cancellation on source loss/recovery.
- Reader catch-up, deferred source closes, timestamp horizons, positive-only
  bars-back indexing, and no duplicate source consumption.
- The earlier stochastic, band-pass and TSI numerical references, band-pass
  frequency response, mirrored setup/release/return behavior and preview tests.

A separate **two-hour ask-quote calculation experiment** used 626,235 MESU26 ask
ticks from `MESU26-Tick-Ask.csv`, dated 2026-06-29 09:00–11:00 in the file's
unverified clock. Those ticks formed 3,600 ordinary two-second OHLC records;
3,481 fast bars had a warmed, usable slow cycle. There were 386 loaded
observations and 59 long / 52 short releases. Every replayed green value matched
mode 1 on the same ordinary source. These are calculation events, not trades,
and ask quotes are not a substitute for a trade-price validation dataset.

The existing large native-HA diagnostic archive cannot supply genuine ordinary
OHLC for this new mode. The earlier 1,131,799-bar HA replay and band-pass response
experiment apply to **v3**, documented in
[the prior experiment](heikinashi_cfrn_cycle_experiment.md). They do not validate
the new ten-second stream. Chart rendering, Data2 callback ordering and alerts
still need an actual MultiCharts chart check; compilation and the independent
cursor tests cannot prove the host's runtime scheduling.

This preview selects the first chronological short release after 100 preceding
**eligible** bars, without choosing by subsequent outcome:

![Ten-second HA calculation preview](../analysis_output/heikinashi_cfrn_slingshot_10second_preview.png)

[Vector preview](../analysis_output/heikinashi_cfrn_slingshot_10second_preview.svg).
This is a calculated preview from **ask quotes**, not a MultiCharts screenshot.
The four-tick range chart's EMA eligibility and execution/P&L are untested.

Reproduce the quote-only calculation experiment (local tick paths are not
committed):

```bash
python3 tools/prepare_slingshot_tick_bars.py \
  /mnt/c/Users/mark/Desktop/tick_data/MESU26-Tick-Ask.csv \
  /tmp/cfrn_v4_ask_ordinary_2s.csv --source-kind ask \
  --start 2026-06-29T09:00:00 --end 2026-06-29T11:00:00
python3 tools/check_cfrn_slingshot.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition' \
  --raw-replay /tmp/cfrn_v4_ask_ordinary_2s.csv \
  --output /tmp/cfrn_v4_ask_replay.csv
python3 tools/plot_cfrn_slingshot.py /tmp/cfrn_v4_ask_replay.csv \
  analysis_output/heikinashi_cfrn_slingshot_10second_preview.png \
  --source-note 'ASK QUOTES ONLY: MESU26, 2026-06-29; source-file clock retained. Illustrates calculations, not trade-price entries.'
```

The prepare tool also writes provenance JSON beside its ordinary OHLC output.
`--raw-replay` requires explicit `Time,RawOpen,RawHigh,RawLow,RawClose` columns;
it refuses the HA diagnostic header. `--replay` still runs the old mode 1 HA
replay, for reproducibility. Both replay paths assume a 0.25 tick size; the
installed indicator reads the instrument's actual tick size.

## Research provenance

- [Ehlers' original band-pass presentation](https://cmtassociation.org/wp-content/uploads/2024/01/johnehlers-063010-1.pdf):
  source recurrence and the distinction between cycle and trend components.
- [TSI implementation reference](https://www.sierrachart.com/index.php?ID=40&page=doc/StudiesReference.php):
  double-smoothed price-change momentum.
- [Response experiment](heikinashi_cfrn_cycle_experiment.md): selection rules,
  coverage, pullback response, reversal delay, and source-bar cadence.

- [Public approximation, post 10](https://nexusfi.com/showthread.php?p=545501&t=34863):
  candidate short/long nested-stochastic structures; unverified cycle approximation.
- [DSS developer description](https://nexusfi.com/download/ninjatrader-7/indicators/952-download.html?view=):
  slow and fast versions for trend context and timing.
- [Sierra Chart equations](https://www.sierrachart.com/index.php?ID=157&page=doc/StudiesReference.php):
  documented two-stage stochastic calculation.
- [Local investigation](slingshot_cycle_investigation.md): response limitation
  of the existing single-EMA cycle and why this experiment is separate.

- [MultiCharts data access](https://www.multicharts.com/trading-software/index.php?title=Data_Access):
  secondary chart series through `BarsOfData`.
- [MultiCharts bar-close scheduling](https://www.multicharts.com/trading-software/index.php?title=How_Scripts_Work):
  time-bar close processing. The installed SDK documents positive bars-back
  access and `FullSymbolData.Current` as a one-based current position.
