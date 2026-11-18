# EMA24 bounce: slope of the signal bar alone

**Replacing the averaged EMA24 slope with its single-bar change did not
produce a convincing success-rate improvement.** The selected replacement
scored 69.44%, versus the existing strategy's 69.23%, with fewer opportunities
and weaker later results. Higher cutoffs sometimes had better percentages,
but results were inconsistent and the selected signals were increasingly
near-touches rather than actual EMA contacts.

This is the user's requested replacement experiment: **remove the five-reading
average-slope requirement entirely** and measure EMA24 from the preceding bar
to the completed signal bar only. No three-bar EMA24 slope is required either.
The EMA itself retains its 24-period smoothing.

## Definition and controls

```text
current_angle = direction × atan2(EMA24[now] - EMA24[previous], tick_size) × 180/pi
```

Longs require a sufficiently positive one-bar change; shorts the mirrored
negative change. Angles are normalized in ticks per bar, not screen angles.

Other current RangeEMA24Bounce conditions remain fixed: EMA8/24 order,
recent EMA8 slope, original dynamic average-gap criterion, one-tick near-touch
allowance, strict directional candle and close beyond EMA24. Only the EMA24
slope gate changes. No EMA50 or RSI/ADX/Stochastic confirmation is added.

Same 27 clean MESZ26 sessions, 06:30 inclusive to 14:00 exclusive entry hours
in chart timestamps, assumed Pacific local time. Success is **+6 ticks before
−12 ticks** after signal close, without an earlier time/bar horizon. Entries
are independent; unresolved daily-close cases remain separate and in the
primary percentage denominator. This is not a P&L or profit-taking simulation.

## Results

Every current-only row below has **no averaged EMA24 slope requirement**.

| EMA24 slope condition | Successful / all signals | Success | Signals/day | Later six-day success |
|---|---:|---:|---:|---:|
| Original average20° baseline | 1,224/1,768 | **69.23%** | **65.48** | 464/667 = 69.57% |
| No EMA24 slope gate | 1,577/2,283 | 69.08% | 84.56 | 595/862 = 69.03% |
| Current24.5°, chronological replacement choice | 634/913 | **69.44%** | **33.81** | 240/353 = 67.99% |
| Current20° | 934/1,347 | 69.34% | 49.89 | 356/513 = 69.40% |
| Current25° | 594/857 | 69.31% | 31.74 | 228/335 = 68.06% |
| Current27° | 425/604 | 70.36% | 22.37 | 167/228 = 73.25% |
| Current29° | 235/332 | **70.78%** | **12.30** | 99/135 = 73.33% |
| Current30° | 130/185 | 70.27% | 6.85 | 59/76 = 77.63% |
| Current31°, small sample | 36/49 | 73.47% | 1.81 | 20/21 = 95.24% |

The 24.5° replacement has 274 failures and five unresolved daily closes.
Its observed full-period gain is only 0.22 percentage point. Its paired
day-bootstrap improvement interval is −2.74 to +3.20 points overall and
−7.21 to +6.28 later, spanning no improvement.

The 29° rule was the development selective/moderate candidate, but did not
win validation: 99/138 = 71.74% in development, 37/59 = 62.71% in validation,
and 99/135 = 73.33% later. This is not consistent evidence that a steep
single-bar slope improves the setup.

The 31° later result should not be interpreted in isolation: it was only
10/19 = 52.63% in development and 6/9 = 66.67% in validation before the
later 20/21. It did not meet the study's selection sample minimums.

Removing the original average gate with no strength replacement adds roughly
29% more opportunities with a very similar aggregate percentage. The
difference interval is −1.36 to +1.11 points. This is an observation on reused
data, not proof that the old gate is unnecessary in future sessions.

## Why one-bar slope behaves differently

For a close-based 24 EMA, its update coefficient is 2/25. Rearranging that
update gives:

```text
EMA24[now] - EMA24[previous] = (2/23) × (close[now] - EMA24[now])
```

Thus the single-bar EMA change is proportional to the signal close's distance
from the current EMA24. It is closely tied to the signal bar's geometry.
The identity holds on the exported data within 0.000046 tick, consistent with
EMA values rounded to six decimals.

On a six-tick bar that actually touches EMA24, the close can be at most six
ticks beyond it, giving a maximum one-bar angle of approximately **27.55°**.
The existing one-tick near-touch allowance permits up to seven ticks of
close-to-EMA distance, or approximately **31.33°**.

This matters for interpreting higher cutoffs:

- Current27°: 604 entries, including 61 actual contacts and 543 near-touches.
- Current29°: all 332 entries are near-touches; zero actual contacts.
- Current30°: all 185 entries are near-touches.
- Current31°: all 49 entries are near-touches.

All tested minima at28° or above exclude actual contacts in this data. Their
higher observed rates are therefore attached to the existing near-touch
subset, not evidence about steeper EMA24 lines actually touching the bar.
The one-bar slope's direction alone is also redundant here: the original
trend-side close condition already implies the EMA24 update agrees with
trade direction. All 2,283 non-slope candidates have positive aligned one-bar
changes, so a zero minimum adds no strength restriction.

## Selection and verification

The predeclared grid used 71 current-only minima, 0°–35° in half-degree steps.
All candidate average thresholds are explicitly null, allowing entries even
when their preceding average angle is negative. The original average20°
strategy remains a separate control, not a hidden prerequisite.

Earlier 16 sessions select percentage profiles with at least60/120/240 or
half-baseline entries on eight active days, plus a Wilson evidence profile.
The next five sessions choose among that fixed shortlist with at least20
entries on three days. The broad24.5° profile won validation at 120/165 =
72.73%, before its later 240/353 = 67.99% result. Later outcomes do not choose
thresholds. Every date was previously studied; this is not fresh holdout.
Intervals do not correct for searching thresholds or repeated data use.

The exact 2,283-entry non-slope universe and one-bar angle values match the
previous compiled-C#-verified features for identical source/data hashes.
Independent audit checks:

- 2,283 source-bar first-touch paths.
- 54,792 profile membership decisions against the compiled-verified features.
- 23,116 entry ledger records, 96 summary rows and all284 curve rows.
- Contact status, signal-close reference entries, session hours and the
  complete removal of average-slope gates from replacement profiles.

All98 EMA-related Python tests pass, including negative-average cases that
must remain eligible under a one-bar-only rule, threshold boundaries,
chronological selection, and the EMA change/close-distance identity. There
were no audit mismatches. No production indicator code or default changed.

Saved [generated report](../analysis_output/ema24_current_bar_slope_2026_11_11/report.md),
[summary](../analysis_output/ema24_current_bar_slope_2026_11_11/summary.csv),
[threshold curve](../analysis_output/ema24_current_bar_slope_2026_11_11/threshold_curve.csv),
[exact signal ledger](../analysis_output/ema24_current_bar_slope_2026_11_11/signals.csv),
[features](../analysis_output/ema24_current_bar_slope_2026_11_11/features.csv),
[selection record](../analysis_output/ema24_current_bar_slope_2026_11_11/selection_lock.json),
[manifest](../analysis_output/ema24_current_bar_slope_2026_11_11/manifest.json), and
[verification](../analysis_output/ema24_current_bar_slope_2026_11_11/verification.json).
Daily, directional, disjoint-bin and development-scan files are alongside.

```bash
python3 tools/study_ema24_current_bar_slope.py
python3 tools/check_ema24_current_bar_slope.py
python3 -m unittest discover -s tests -p 'test_*ema*.py'
```

The results do not justify replacing the existing slope gate for a higher
success percentage on this evidence. Any follow-up should keep the actual
contact and near-touch populations visible rather than interpreting all
high one-bar angles as stronger trend confirmation.
