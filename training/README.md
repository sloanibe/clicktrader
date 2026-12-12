# Manual Trading Style — Visual Training Set (`MES` 7-Tick Range Bars, 8 & 24 EMA)

- **Start Here (Pure Conceptual Intent — Before Backtest Filtering):** [manual_trading_style_intent.md](manual_trading_style_intent.md) — detailed, unfiltered description of what makes a good `8 EMA` bounce and a good `24 EMA` bounce as originally described and visually calibrated.
- **Full Research & Statistical Playbook:** [docs/manual_style_playbook.md](../docs/manual_style_playbook.md).

Archive of all user-supplied training screenshots, annotated calibration clips, and eyeball audit contact sheets:

## Folder Structure

### 1. `raw_screenshots/` (21 Original User Uploads)
- **Conceptual Intro Charts (`2026-12-09`)**
  - `00_intro_es_rangebar_chart.png` — Initial range-bar chart with yellow `8 EMA` and black `24 EMA`.
  - `00_intro_marked_pullback_areas.png` — User-marked areas showing strong `8/24` separation, pullback, and color flip.
- **8-Clip Sequential Calibration Series (`2026-12-10` Unseen Session)**
  - `clip01_raw_uptrend_8_and_24.png` — Uptrend with clean `8 EMA` and `24 EMA` pullbacks vs. messy zig-zags (`2A/2B`, `4B`).
  - `clip02_raw_downtrend_and_reversal.png` — Downtrend `8 EMA` shorts, unresolved-trade rule, and `24 EMA` proximity zone.
  - `clip03_raw_strong_uptrend_tails_and_near24.png` — Strong uptrend testing 1-bar tail dips and near-`24 EMA` touches.
  - `clip04_raw_bearish_correction.png` — Bearish correction and borderline buckling `8 EMA` skip (`Skip 3`).
  - `clip05_raw_bullish_resumption.png` — Bullish resumption `24 EMA` + `8 EMA` trades and 2nd-touch skip.
  - `clip06_raw_sideways_and_waterfall.png` — Sideways congestion skips + established-run waterfall discovery (`#64 RED`).
  - `clip07_raw_chop_and_two_bear_legs.png` — Sideways chop skips, normal `8 EMA` loser, and yellow/gray `8 EMA` momentum color.
  - `clip08_raw_multi_zone_24_and_8.png` — Multi-zone `24 EMA` & `8 EMA` grading (`#19`, `#42`, `#58`, `#71`, and 3-bar gray `8 EMA` debate).
- **Granular Indicator Review & Audit Clips (`2026-12-10`)**
  - `review_nov04_0825_0845_24ema_sequence.png` — Nov 4 `08:26–08:44` `24 EMA` sequence showing trailing-stop whipsaw (`08:39:18`) and 1-bar noise-flutter pullbacks (`08:40:43`, `08:43:37`).
  - `review_nov02_064550_24ema_doji_long.png` — Nov 2 `06:45:50` dragonfly doji `24 EMA` bounce (caught `BarColor` doji bug).
  - `review_nov02_065045_24ema_flat_long.png` — Nov 2 `06:50:45` flattened `24 EMA` bounce.
  - `review_nov02_070016_24ema_wide_context.png` & `review_nov02_070016_24ema_closeup.png` — Nov 2 `07:00:16` 10:00 AM ET news spike `24 EMA` bounce.
  - `review_nov02_072635_8ema_long.png` — Nov 2 `07:26:35` `8 EMA` bounce (`box100 = +12t` vs. `21t` breakout surge threshold).
  - `review_nov02_093815_8ema_short.png` — Nov 2 `09:38:15` `8 EMA` short (`Slope8 = 36.4°` vs. `40°` threshold).
  - `review_nov02_103225_24ema_short.png` — Nov 2 `10:32:25` `24 EMA` short inside morning range (caught swing-bar pullback count bug).
  - `review_nov02_122951_8ema_short.png` — Nov 2 `12:29:51` afternoon `8 EMA` short outside `06:30–11:00` morning window.
  - `review_24ema_curvefit_compare_flagged.png` & `review_24ema_curvefit_compare_unflagged.png` — Side-by-side nearly identical `24 EMA` bounces that exposed the `Min24SlopeRetentionPct = 40%` curve-fit spike.

### 2. `marked_clips/` (8 Annotated Calibration Charts + Full Reviews & User Verdicts)
Each markdown review embeds its marked-up chart (`clip01_markup.png` – `clip08_markup.png`), explains every marked `8 EMA` / `24 EMA` entry and skip, and records your exact final verdict and corrections from our `2026-12-10` full-day walkthrough:
- [clip01_review.md](marked_clips/clip01_review.md) (`clip01_markup.png`) — Uptrend: take `1`, `3`, `4A` (clean 24 EMA), `5`; skip `2A/2B/4B` zig-zags.
- [clip02_review.md](marked_clips/clip02_review.md) (`clip02_markup.png`) — Downtrend: unresolved-trade rule & `24 EMA` proximity zone.
- [clip03_review.md](marked_clips/clip03_review.md) (`clip03_markup.png`) — Strong uptrend: 1-bar tail dips & near-`24 EMA` dilemma.
- [clip04_review.md](marked_clips/clip04_review.md) (`clip04_markup.png`) — Bearish correction: flat 24 EMA & borderline `Skip 3`.
- [clip05_review.md](marked_clips/clip05_review.md) (`clip05_markup.png`) — Bullish resumption: `1: 24 EMA`, `2: 8 EMA`, & 2nd-touch skip.
- [clip06_review.md](marked_clips/clip06_review.md) (`clip06_markup.png`) — Sideways chop → waterfall: established-run discovery (`#64 RED`).
- [clip07_review.md](marked_clips/clip07_review.md) (`clip07_markup.png`) — Sideways chop & two bearish legs: 100% sync + yellow/gray `8 EMA`.
- [clip08_review.md](marked_clips/clip08_review.md) (`clip08_markup.png`) — Multi-zone `24 EMA` & `8 EMA` grading (`#19`, `#42`, `#58`, `#71`, `Skip C`).

### 3. `eyeball_audits/` (Side-by-Side 24 EMA Visual Review + Contact Sheets)
- [ema24_eyeball_review.md](eyeball_audits/ema24_eyeball_review.md) — Side-by-side breakdown embedding both contact sheets below.
- `ema24_losses_eyeball.png` — 6-panel chart of mechanical `24 EMA` losses from Half 1 (`Oct 29 – Nov 22`).
- `ema24_manual_wins_eyeball.png` — 6-panel chart of the user's own winning manual `24 EMA` trades (`Nov 2 – Nov 12`) rendered in the same style for direct visual comparison.
