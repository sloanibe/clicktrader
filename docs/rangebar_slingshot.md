# RangeBar Slingshot

Original MultiCharts.NET indicator, October 17, 2026.
Source: [`RangeBarSlingshot.cs`](../RangeBarSlingshot.cs).

This separate study runs **beneath ordinary four-tick range bars**. It uses
raw chart closes for momentum and checks the chart's 8/24 EMA context itself.
There is no Heikin Ashi conversion. The momentum lines and EMAs still use
explicit smoothing; removing HA does not remove all averaging or guarantee
cleaner signals. This adapts the fast-pullback/slower-cycle relationship of the
HA slingshot, not the proprietary CFRN formula or trading results.

## Price momentum rather than body size

```text
R        = RangeTicks * instrument tick size
progress = (Close - Close[MomentumLookback]) / (MomentumLookback * R)
raw      = 100 * progress / (1 + abs(progress))
fast     = EMA(raw, FastLength)
cycle    = EMA(raw, CycleLength)
EMAfast  = EMA(Close, FastEmaLength)
EMAslow  = EMA(Close, SlowEmaLength)
```

Default progress measures net close advance over two bars, in configured range
units **per bar**. One full range of net progress per bar maps to +50; the
mirror maps to -50. These are not speed-per-second, volume, or probability
measurements. Fast and cycle are parallel EMAs of the same raw input, bounded
between -100 and +100. The optional stretch histogram is fast minus cycle and
can approach +/-200; it is hidden by default.

The normalized close-progress calculation is identical for different candle
bodies with the same closes. Raw highs/lows support EMA contact detection,
so tails can influence setup eligibility without being mixed into a weighted
momentum score. A long tail is not independently required or assumed superior.

The slower cycle starts at 34 bars to give a deeper 24 EMA correction more room
than the two-second HA version's 21-bar cycle. This is an engineering choice,
not an optimized comparison. Range-bar durations vary; 34 bars does not mean a
fixed number of seconds.

## Long setup, loading, and release

All confirmed state transitions use completed bars. Shorts are mirrored.

1. **Prior impulse:** 8 EMA above 24 by at least two ticks; 8 EMA rises at least
   0.5 tick/bar and 24 EMA at least 0.25 tick/bar over three bars; close above
   8 EMA; cycle >= +8; fast >= +20. This establishes/recently refreshes an
   eligible upward context. Slopes are numerical tick/bar values, not angles.
2. **Load:** within 12 bars of the most recent impulse, fast falls strictly
   below -20 and is at least 25 oscillator points below cycle. One such bar
   arms the default spring. Orange dots at -20 show a loaded spring.
3. **EMA contact:** after an eligible impulse, record a bar intersecting the
   prior completed 8 or 24 EMA, allowing one tick of tolerance. Prior close
   must have been above or within that tolerance of the EMA. Contact can occur
   before loading or on the release bar, and must be within six bars of release.
   If a bar contacts both EMAs, the slower EMA is recorded for that bar. A later
   contact can update the recorded EMA family.
4. **Release:** fast crosses strictly above -20, rises, and closes its distance
   to cycle, while still more than three points below it. Price must close
   above the previous bar's close and at/above the latest recorded EMA family's
   **prior completed value on the release bar**. Recent contact is required.
   Print one blue LONG release dot. A short release returns below +20 with
   falling price and recovery below its recorded EMA reference.
5. **Return to cycle:** after a release, fast moves in the trade direction and
   its distance to cycle shrinks to three points or less. Print one gold dot.
   This includes crossing through the cycle. It is a descriptive oscillator
   event, not a measured profit, fill, or automatic exit instruction.

Using the previous completed EMA as the contact reference makes the level
known at the beginning of the bar. It can differ from an apparent touch of the
EMA's final, moving value drawn on the chart. The indicator recalculates its
own close-based EMAs; it does not read or change another EMA study.

**Loading is a momentum state, not yet an EMA-qualified entry.** An orange dot
can appear before price touches an EMA. The release marker requires both the
momentum return and the EMA/rejection conditions on the crossing bar. If that
bar fails the price/contact gate, there is no delayed entry merely because
fast stays above -20 (below +20 for shorts); another crossing is required
before the spring expires or completes.

Current EMA slopes may flatten/reverse during a correction; only the prior
impulse needs strong slopes. Throughout an active long spring, however,
8 EMA must remain above 24, cycle must stay positive, and close may not be more
than four ticks below the current 24 EMA. Mirror those limits for shorts.

## Lifecycle and invalidation

- Losing EMA ordering, cycle sign, or the allowed 24 EMA penetration clears
  that direction's spring. A zero cycle or equal EMAs are invalid.
- The impulse must be recent when loading begins. Age is then measured from
  the first load bar, and after release from its release bar. A stage expires
  when its age is greater than SetupExpiryBars.
- Repeated threshold crossings after a release cannot produce extra entry
  markers. At most one subsequent gold return occurs. A new impulse and load
  are needed before another spring.
- A crossing that jumps directly into the convergence band clears the loaded
  spring without an early-entry marker.
- MinimumLoadBars > 1 requires consecutive qualifying load bars until arming.
- Completed candles whose high-low span differs from RangeTicks by more than
  0.001 tick suppress markers and clear both setups. Lines/EMAs continue to
  calculate. Partial/session bars can therefore reset a setup; applying the
  default study to a different range size can show lines but no entry dots.
- A missing bar number or backwards timestamp resets calculation history.
  A timestamp gap greater than 60 minutes also resets by default. Set
  ResetGapMinutes to zero to disable the time-gap reset only. Ordinary slow
  range bars do not inherit the HA indicator's thirty-second gap rule.

Warm-up requires preceding observations >= max(3 * SlowEmaLength,
3 * CycleLength, MomentumLookback, EmaSlopeBars), initially 102 bars. EMAs seed
from the first chart close and momentum seeds at zero until enough closes
exist. Different starting history can affect initial recursive values. No
future pivots, later bars, or diagnostic forward outcomes are used.

## Inputs

These are explicit starting hypotheses for review, **not validated trading
thresholds**. The +/-20 scale now refers to normalized raw price progress,
not the earlier HA body calculation.

| Input | Default | Purpose |
|---|---:|---|
| RangeTicks | 4 | Must match the ordinary range chart |
| MomentumLookback | 2 | Net close-progress window |
| FastLength / CycleLength | 2 / 34 | Responsive line / slower cycle |
| FastEmaLength / SlowEmaLength | 8 / 24 | Same-chart EMA setup |
| EmaSlopeBars | 3 | Prior EMA slope window |
| MinimumFastSlopeTicks / MinimumSlowSlopeTicks | 0.5 / 0.25 | Ticks/bar during prior impulse |
| MinimumEmaSeparationTicks | 2 | Prior EMA separation |
| EmaTouchToleranceTicks | 1 | Allowed distance for EMA contact |
| TouchLookbackBars | 6 | Maximum age of latest contact at release |
| MaximumSlowPenetrationTicks | 4 | Maximum adverse close beyond 24 EMA |
| PullbackLevel | 20 | Mirrored countertrend excursion/return |
| MinimumSeparation | 25 | Fast/cycle distance for loading |
| MinimumCycleStrength | 8 | Prior cycle magnitude; also color boundary |
| MinimumLoadBars / SetupExpiryBars | 1 / 12 | Loading persistence / stage age |
| ConvergenceBand | 3 | Distance defining return to cycle |
| SignalDirection | 0 | 0 both, 1 longs, -1 shorts |
| ShowLivePreview | true | Preview lines, never provisional entry dots |
| ShowStretchHistogram | false | Optional fast-minus-cycle histogram |
| EnableTimingAlerts | false | Completed last-bar release alerts |
| ResetGapMinutes | 60 | Zero disables only time-gap reset |

## Install and read

1. Create a C# **Indicator** named `RangeBarSlingshot` in PowerLanguage .NET
   Editor. Replace the template with the entire source file and compile.
   It is self-contained and requires none of the HA indicator files.
2. Apply it beneath an **ordinary four-tick range chart** of the desired
   contract. Set RangeTicks = 4 and EMA lengths = 8/24 to match this setup.
   Applying it to HA bars is not supported. Native chart quotes may be trades,
   bid, or ask according to chart settings; OHLC are not necessarily fill prices.
3. Green is fast momentum; the thick cycle is blue >= +8, red <= -8, gray
   between. Thicker dark blue/dark red lines mark +20/-20. Orange dots at +/-20 indicate loading. Large blue/red dots show
   completed LONG/SHORT releases; gold dots show the subsequent cycle return.
   A gray cycle can retain the sign required to finish a previous setup.
4. Default signals include both directions. SignalDirection can restrict them.
   The indicator checks EMA context itself, while broader market structure and
   whether the entry is appropriate remain trading judgments.
5. Update on Every Tick is enabled by the class default. ShowLivePreview only
   controls visibility. Preview lines are muted and can change intrabar; all
   markers require completion. Each tick is derived from the last completed
   state, so previews cannot compound EMAs or manufacture successive load bars.
6. Alerts require both EnableTimingAlerts and the platform's indicator Alerts
   setting. Only completed last-bar releases are eligible, with the touched
   EMA length in the message. Duplicate callbacks preserve markers without
   duplicate event alerts; platform recalculation alert settings still apply.

### Verify the horizontal level styling

The +/-PullbackLevel plots set dark blue/dark red and width 3 on every calculation,
using `Set(value, color, width)`, not just creation defaults. The Output window
prints `RangeBar Slingshot LEVEL STYLE v2` when calculation starts. The relevant
Style entries are `Short pullback +` and `Long pullback -`; both must be visible
Line plots. This version message verifies loaded code, not the rendered chart.

## Validation

The production C# engine is tested with mirrored 8 and 24 EMA recoveries,
missing contacts, weak prior slopes, EMA separation, direction restrictions,
expiry, mismatched ranges, gaps, price-recovery rejection, raw close-progress
math, body-size independence, and intrabar-preview independence. The complete
indicator is also compiled against the installed MultiCharts assemblies.

```bash
python3 tools/check_rangebar_slingshot.py \
  --platform-dir '/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'
python3 tools/check_rangebar_slingshot.py \
  --replay /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-09-13_231440.csv \
  --output /tmp/rangebar_slingshot_replay.csv
```

Replay of the saved four-tick MESU26 export completed across **75,247 bars**:
531 long releases, 586 short releases, and 976 subsequent cycle returns.
There were 15 span mismatches, which suppressed markers/reset setup state.
These are EMA-filtered oscillator events, not independent trades or wins.
No threshold search, fill simulation, or P&L test was performed. Live chart
appearance and alert delivery still need a MultiCharts chart check.

The preview uses the first chronological long release with 60 preceding bars,
selected without examining future outcomes. It plots the same calculated EMAs
and oscillator; it is not a screenshot of the MultiCharts UI. Recreate with
matplotlib installed:

```bash
python3 tools/plot_rangebar_slingshot.py /tmp/rangebar_slingshot_replay.csv \
  analysis_output/rangebar_slingshot_preview.png
```

[PNG preview](../analysis_output/rangebar_slingshot_preview.png) ·
[SVG preview](../analysis_output/rangebar_slingshot_preview.svg)

The next evaluation should compare these releases with the existing range-bar
entries and HA timing on identical eligible pullbacks, using fresh dates,
bid/ask execution, fees, and fixed stop/exit assumptions. Gold marks can occur
after adverse price movement, and some releases fail before convergence.
