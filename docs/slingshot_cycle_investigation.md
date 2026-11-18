# Slingshot cycle response investigation

Investigated 2026-10-17. No production indicator, input default, alert, marker,
or trade-state calculation was changed. The added Python script and image are
research artifacts only.

## Finding

The user's distinction is between **remaining bearish in value/color** and
**continuing to slope downward during an upward pullback**. Both current
slingshot indicators can do the first without doing the second.

Both engines calculate parallel EMAs of the same raw momentum input:

- `RangeBarSlingshot.cs`: close displacement over two four-tick range bars,
  compressed into a bounded momentum score; cycle period 34 by default.
- `RangeBarHASlingshot.cs`: normalized HA body momentum; cycle period 21.

For a single EMA, `newCycle - oldCycle = alpha * (raw - oldCycle)`.
Thus any input above the previous cycle turns its slope upward immediately.
The raw input need not be positive. Raising the period reduces the size of
that move but does not change its sign. The red color is based on the cycle's
value relative to a negative strength threshold; it does not certify a
negative slope.

The supplied video's transcript distinguishes cycle color and slope at
approximately 27:45-29:45. That supports the intended visual behavior but
does not disclose the calculation. We have not established CFRN's formula.

- Original reference: https://www.youtube.com/watch?v=2UIKaUyUO8U&t=1665s
- Official indicator overview: https://www.cfrn.net/trial?no_redirect=true

## Isolated comparison

Input: `/tmp/rangebar_slingshot_replay.csv`, produced previously by the actual
production engine from recorded diagnostic bars. Selection: first short
release in recorded clock hours 06:30-13:00 with 60 preceding rows. No forward
prices or trade results are used for selection. This is one illustrative
event, not a profitability test or a market-session timezone assertion.

Selected release: 2026-08-04 07:22:36.560. The research reconstruction matches
the production cycle exactly through this event, including resets after
gaps longer than 60 minutes. It assumes the replay's default parameters and
0.25 tick size.

Compared the current EMA(34), a longer EMA(68), and an additional EMA(8)
applied to the current cycle. These periods are illustrative, not optimized.

- During the final upward pullback, the current cycle rises from approximately
  -10.34 to -0.72. The additional smoothing stage delays its initial upward
  turn by two completed bars, but then also rises.
- The longer single EMA still turns upward immediately when its input exceeds
  it. In this event it also changes sign sooner than the additional-stage
  version; a longer period is not a guarantee of better trend context.
- In the separate synthetic sustained-reversal example, zero crossings occur
  10, 20, and 14 bars after the first reversal bar for current, longer, and
  additional-stage cycles respectively. These delays depend on this specific
  input path; they are not measured trading entry delays.
- Additional smoothing can keep the cycle falling briefly while fast momentum
  rises. It cannot ensure that behavior throughout every large pullback, and
  it can continue rising briefly after the pullback ends.

![Recorded and controlled response comparisons](../analysis_output/slingshot_cycle_investigation.png)

## Initial recommendation, before the public discussion below was located

Preserve both existing indicators. The smallest useful experiment is a
separately named comparison version with an additional smoothing stage for
the cycle, retaining the fast line. Show current and experimental cycles
together before routing signals through the new cycle. A visual comparison
must clearly identify which cycle the original signals still use.

If this still reacts too strongly, investigate a cycle derived from a
longer-horizon price/trend measure, such as normalized EMA24 slope, rather
than solely smoothing two-bar momentum. That would change the meaning and
scale of the oscillator and would need separate threshold calibration.

Changing the operative cycle affects prior impulse qualification, setup
validity, fast/cycle separation, release, and convergence. Additional smoothing
is therefore not a harmless cosmetic substitution. Evaluate both continuation
pullbacks and actual reversals; do not lock the slope down or freeze it during
countertrend moves to force the desired picture.

## Reproduce

With matplotlib installed:

```bash
python3 tools/investigate_slingshot_cycle.py \
  /tmp/rangebar_slingshot_replay.csv \
  analysis_output/slingshot_cycle_investigation.png
```

The research script does not generate or modify trading signals. The HA
indicator's identical single-EMA limitation was checked in its source; the
recorded comparison above is for the raw range-bar indicator only.

## Public research follow-up: nested stochastic candidates

The user's follow-up requested research beyond additional EMA smoothing.
No production calculation has changed.

A participant's December 2015 [firsthand reproduction report, post 10](https://nexusfi.com/showthread.php?p=545501&t=34863)
proposes short-period nested stochastics for the green line and longer-period
nested stochastics for brown. For red/blue they propose a 23-bar stochastic
normalization of a 34-bar price stochastic, followed by triangular smoothing
of length 12. They explicitly report a less accurate cycle match. These are
unverified candidate approximations, not a disclosed CFRN formula. Their OEC
parameter tuples do not establish portable argument order or which output
of the price stochastic is used.

The [DSS implementation author's description](https://nexusfi.com/download/ninjatrader-7/indicators/952-download.html?view=)
independently recommends pairing slow and fast double stochastics for trend
context and entry timing. This describes that author's own indicator, not
CFRN. [Sierra Chart's documented implementation](https://www.sierrachart.com/index.php?ID=157&page=doc/StudiesReference.php)
provides explicit two-stage stochastic equations; platforms differ in their
smoothing and edge-case choices.

Revised preferred experiment: a separate stochastic-based comparison version,
with a short-window pullback line and a longer-window cycle calculated from
price, rather than an EMA of our existing fast momentum input. Use the public
settings as hypotheses, not fitted or verified parameters. First compare slopes
and reversals on the same causal replay, without changing existing signals.
No stochastic candidate has been implemented or tested in this investigation.

The nested rolling-range calculation changes the input's meaning as well as
its smoothing. It can respond differently during a brief correction, but can
also amplify small changes when its internal range contracts or old extremes
leave the window. It does not ensure persistent downward slope.

Before any implementation, define price source, argument order, stochastic
output, zero-range behavior, warmup, gap reset, and trailing triangular weights
explicitly. Avoid centered calculations that require future bars. A slope-based
color option should be assessed separately from sign-based setup validity.
Any recentering of a 0-100 stochastic onto our signed scale requires deliberate
threshold calibration; existing +/-20 triggers are not automatically equivalent.
