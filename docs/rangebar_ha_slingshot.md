# RangeBar-HA-Slingshot

Original MultiCharts.NET indicator, October 17, 2026. Source:
[`RangeBarHASlingshot.cs`](../RangeBarHASlingshot.cs).

This is a separate study from RangeBar-HeikinAshi Momentum. It displays a fast
HA pullback line and a slower directional cycle, with distinct loading,
release, and return-to-cycle markers. It is intended for the **two-second HA
chart**, while the trader visually qualifies the strong trend and 8/24 EMA
pullback on the range chart. It does not read that other chart or place orders.

## Relationship to the video

The [CFRN explanation at 27:30–31:10](https://www.youtube.com/watch?v=2UIKaUyUO8U&t=1650s)
describes a green line separating from a directional red/blue cycle during a
pullback, and returning into the cycle as a profit-taking cue. This study
adapts that relationship using our own normalized HA body momentum. The video
transcript did not establish the proprietary formula. This is **not a replica**
of its indicator, price filters, trendline entries, or trade-management rules.

Our release uses the earlier threshold return the trader observed: **short
when fast returns below +20; long when fast returns above -20**, after loading
and with local cycle context still valid. Full convergence is kept separate.

## Calculation

```text
body  = HA close - HA open
scale = max(instrument tick size, average of preceding BaselineBars HA spans)
raw   = 100 * body / (scale + abs(body))
fast  = EMA(raw, FastLength)
cycle = EMA(raw, CycleLength)
slope = (cycle - cycle[CycleSlopeBars]) / CycleSlopeBars
```

Both lines use parallel averages of the **same raw input**, on the same scale;
the cycle is not an EMA of fast. This distinguishes the view from the earlier
indicator's short signal line, but it is not independent information or an
automatic substitute for the range-chart trend. Values stay between -100 and
+100 for ordinary finite input. Slope is oscillator points per bar, not an
on-screen angle. The optional histogram is `fast - cycle` and can approach
+/-200; it is hidden by default to keep the two-line display clear.

The denominator excludes the current candle. On native HA it uses **HA spans**,
not underlying-price ATR. Set `ChartBarsAreHeikinAshi = true` on an HA chart to
avoid calculating HA twice. Set it false only on ordinary bars if the indicator
should calculate HA itself. HA recursion uses completed prior values, seeded
with the first ordinary open. HA OHLC are synthetic and are not fill prices.

## Short sequence

All transitions below require completed bars. Longs are mirrored.

1. **Establish prior impulse:** cycle is at or below -8, its three-bar slope
   is at most -0.5 points/bar, and fast is at or below -20. This refreshes the
   eligible short context. An isolated excursion in an unqualified market does
   not arm a spring.
2. **Load:** within 20 bars of that impulse, fast rises **strictly above +20**,
   remains at least 25 points above cycle, and the absolute HA body is at least
   0.5 tick. Cycle must still be negative. One qualifying bar arms the default
   setup. Orange dots at +20 mark loaded completed bars.
3. **Release:** on a later bar, fast crosses **strictly below +20** from at or
   above it, fast is falling, and the fast-cycle distance is shrinking. Cycle
   must remain negative, and fast must still be more than three points above
   cycle. Print one large red SHORT release dot at fast.
4. **Return to cycle:** after a release, fast continues downward while its
   distance above cycle shrinks to three points or less. Print one gold dot.
   Crossing through the cycle also qualifies. This is an oscillator event,
   **not a claim of profit**, a fill, or a prescribed exit.

For longs, prior impulse requires positive cycle/slope and fast >= +20; loading
requires fast < -20 below the cycle; release is the upward return through -20;
the blue LONG dot can therefore occur while fast is still negative.

The release bar **does not need a trend-colored HA body**. Weakening bullish
bodies can produce an early short release while still bullish, just as the
trader observed. Requiring a negative body would change that timing rule.

Cycle slope qualifies the **prior impulse**. During loading/release, the cycle
may flatten or turn slightly toward the pullback, but must retain its sign.
Requiring its slope to strengthen immediately would often delay entry until
fast has already returned into cycle. The cycle color reflects magnitude/sign:
blue >= +8, red <= -8, gray between. A gray cycle can retain the positive or
negative sign needed to finish a previously established setup.

## Invalidation and repeat control

- A zero/sign change of cycle invalidates that direction's loaded or released
  spring. A pre-entry sign failure cannot subsequently release the old setup.
- An impulse must be no more than `SetupExpiryBars` old when loading starts.
  Once loading starts, its age is measured from the first qualifying load bar.
  After release, waiting for return is measured from the release bar.
- Age **greater than** the configured expiry invalidates the corresponding
  stage. No favorable return is invented when a released setup fails/expires.
- If fast jumps from loaded territory all the way into the convergence band,
  the setup clears with no early-entry dot: the slingshot has already returned.
- One release and, at most, one subsequent return marker are allowed per spring.
  Repeated threshold crossings before return/failure do not produce new entries.
  A new impulse and load are required for another spring.
- When MinimumLoadBars > 1, qualifying loading bars must be consecutive until
  arming. After arming, the spring persists until release, failure, or expiry.

## Starting settings

These values are designed to make the proposed behavior reviewable on two-second
HA. They have **not been optimized or validated as trading settings**.

| Input | Default | Purpose |
|---|---:|---|
| ChartBarsAreHeikinAshi | true | Read native HA directly |
| BaselineBars | 20 | Preceding HA spans, roughly 40 seconds |
| FastLength | 2 | Responsive green pullback line |
| CycleLength | 21 | Slower directional background |
| CycleSlopeBars | 3 | Prior cycle slope window |
| MinimumCycleStrength | 8 | Prior impulse magnitude |
| MinimumCycleSlope | 0.5 | Prior directional oscillator points/bar |
| PullbackLevel | 20 | Countertrend excursion and return threshold |
| MinimumSeparation | 25 | Required fast/cycle separation while loading |
| MinimumLoadBars | 1 | Required consecutive load bars |
| SetupExpiryBars | 20 | Impulse/load/return stage age, about 40 seconds |
| ConvergenceBand | 3 | Maximum remaining distance for return marker |
| MinimumLoadBodyTicks | 0.5 | Absolute HA body floor for loading |
| SignalDirection | 0 | 0 both; 1 long only; -1 short only |
| ShowLivePreview | true | Preview lines on forming candle |
| ShowStretchHistogram | false | Optional fast-minus-cycle histogram |
| EnableTimingAlerts | false | Optional release alerts |
| ResetGapSeconds | 30 | Context reset after a larger timestamp gap |

Warm-up requires preceding observations >= max(BaselineBars,
CycleLength + CycleSlopeBars), initially 24 completed observations. Both lines
are hidden until ready. Initial EMA seeding is not full convergence of a
recursive average; loading more starting history can change early readings.
Missing intervals mean the stated wall-clock durations are approximate.

## Install and read

1. In PowerLanguage .NET Editor, create a C# **Indicator** named
   `RangeBarHASlingshot`. Replace the generated template with the entire source
   file and compile. It is self-contained; the older indicator is not required.
2. Add it below the same contract's **two-second Heikin Ashi chart**. Leave
   `ChartBarsAreHeikinAshi = true`. The main plot name is **RangeBar-HA-Slingshot**;
   the C# class omits hyphens because they are invalid identifier characters.
3. Green line is fast HA momentum; thick blue/red/gray line is the cycle.
   Thicker dark blue/dark red reference lines mark +20/-20, with a gray zero baseline. Orange dots show a
   loaded spring; large blue/red dots show LONG/SHORT releases. Gold dots show
   the first subsequent return into the cycle.
4. Continue using the **range chart's** 8/24 EMA trend/location filter. The
   local cycle cannot verify an EMA touch or replace that eligibility judgment.
   Set SignalDirection to -1 if you want only short candidates during a falling
   range trend, or 1 for only longs. Input changes cause recalculation.
5. Enable **Update on Every Tick** in the indicator settings for a live preview.
   Preview lines are muted; there are no provisional stage/release/return dots.
   Each tick is evaluated from the last completed state, not from prior ticks.
6. For alerts, enable the input **and** the platform's indicator Alerts setting.
   Only completed last-bar release events are eligible. Duplicate close callbacks
   preserve plots without re-alerting. Platform historical-recalculation alert
   settings still determine delivery behavior.

Gaps over ResetGapSeconds, backwards timestamps, or nonconsecutive bar numbers
clear normalization, cycle history, smoothing, and setup state, followed by a
new warm-up. Ordinary-OHLC HA recursion retains its prior completed HA values
across time gaps. Historical recalculations/settings changes rebuild all state.

### Verify the horizontal level styling

The +/-PullbackLevel plots explicitly set dark blue/dark red **and width 3**
on every calculation using `Set(value, color, width)`, as well as their creation
defaults. At calculation start the Output window prints
`RangeBar-HA-Slingshot LEVEL STYLE v2` with the level and width. This confirms
that this revision is running; compilation alone does not confirm chart rendering.
If that message is absent, check the actual applied study and copied source.
In Format Indicator > Style, the relevant plots are `Short pullback +` and
`Long pullback -`; they must be visible Line plots. Chart grid lines and manually
added reference lines are separate objects. If the message is present but the
levels remain wrong, inspect those plot settings and a current chart screenshot.

## Verification and interpretation

The production calculation is extracted into a C# test harness, including
mirrored early releases, negative-body long/positive-body short releases,
separate reunion events, sign failure, expiry, consecutive loading, threshold
equality, direction restrictions, flat data, source-mode equivalence, and
intrabar-preview independence. The full source is also compiled against the
installed MultiCharts assemblies, rather than chart-API stubs.

```bash
python3 tools/check_ha_slingshot.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'
python3 tools/check_ha_slingshot.py \
  --replay /mnt/c/rangebar_diagnostics/HeikinAshiDiagnostic_2026-09-14_224625.csv \
  --output /tmp/rangebar_ha_slingshot_replay.csv
```

Replay is a calculation-integrity check. Candidates do not include the visual
range EMA filter, bid/ask fills, fees, or trade outcomes. A return-to-cycle event
can follow a losing price path, and some releases never return before failure.
No profitability or video-equivalent performance is established. Live chart
appearance and alert delivery still require a MultiCharts chart check.

The saved MESU26 replay completed across **1,131,799 HA bars**, producing 7,272
long releases, 9,183 short releases, and 11,769 subsequent returns to cycle.
These are oscillator events, not independent executable trades or win counts.
There was no threshold search. The [PNG preview](../analysis_output/rangebar_ha_slingshot_preview.png)
and [SVG preview](../analysis_output/rangebar_ha_slingshot_preview.svg) show the
first chronological short release with 60 preceding bars, at 2026-08-05
06:41:14 chart time, selected without examining future outcomes. Recreate with
matplotlib installed:

```bash
python3 tools/plot_ha_slingshot.py /tmp/rangebar_ha_slingshot_replay.csv \
  analysis_output/rangebar_ha_slingshot_preview.png
```

The preview reproduces the calculations and marker locations, not a MultiCharts
UI screenshot. The plotted price is HA price; it does not display the separate
range chart or its EMA eligibility.

The next trading experiment should compare this release, the previous indicator's
confirmation, and the existing range-bar entries on the **same** EMA pullbacks,
with fresh dates and consistent execution/exit assumptions. Inspect false starts,
missed shallow pullbacks that never exceed +/-20, and entry delay as well as net
expectancy. A visible slingshot shape alone does not demonstrate an advantage.
