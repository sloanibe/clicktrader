# Manual Trading Style — Pure Conceptual Intent (`8 EMA` & `24 EMA` Bounces)

This document captures the **original, unfiltered human trading model** for both the **`8 EMA` bounce** and the **`24 EMA` bounce** exactly as described and visually calibrated across our initial discussions and 8-clip walkthrough — intentionally kept **free of statistical optimization, backtest filtering, or mechanical rule-tweaking**.

---

## 1. Chart Setup & Core Philosophy
- **Market & Chart:** Micro E-mini S&P 500 (`MES`) on **7-tick range bars** (blue = up bar, red = down bar, black wicks).
- **Moving Averages:**
  - **8 EMA (Yellow / Gray):** Fast momentum guide — yellow when strongly sloped and separated from the 24 EMA; gray when flattening or losing momentum.
  - **24 EMA (Thick Black):** Primary trend spine and deeper pullback anchor.
- **Core Idea:** Trade strictly **in the direction of the dominant trend** during high-volatility periods (especially around the **market open, `06:30 AM PT`** onward). Let the market establish clear directional momentum, wait for an orderly pullback against that momentum to either the `8 EMA` or `24 EMA`, enter on the **color flip back in the trend direction**, cut losers quickly, and let winners run.

---

## 2. Shared Market Context (Applies to Both Setups)

Before looking for either an `8 EMA` or `24 EMA` bounce, the broader chart must satisfy three visual conditions:

1. **Clear Trend Alignment & Separation:**
   - For **Longs:** The `8 EMA` is clearly above the `24 EMA`, both are sloping upward, and price has been pushing strongly above the `8 EMA`.
   - For **Shorts:** The `8 EMA` is clearly below the `24 EMA`, both are sloping downward, and price has been pushing strongly below the `8 EMA`.
2. **Convincingly Out of Congestion (Looking Left):**
   - **Never trade inside sideways congestion** where alternating blue and red bars chop up and down without making real progress.
   - Look left on the chart to verify the market has **convincingly broken out of the prior range** and is making **fresh swing highs** (for longs) or **fresh swing lows** (for shorts). Skip bounces that are still trapped underneath a nearby left-side ceiling or directly above a left-side floor.
3. **One Unresolved Trade at a Time:**
   - Do not take a follow-up `24 EMA` touch (or second bounce) while an earlier `8 EMA` or `24 EMA` trade from the same swing has not yet resolved into a profit or a loss.

---

## 3. What Makes a Good `8 EMA` Bounce

The `8 EMA` bounce is the **fast-momentum continuation** setup — joining a strong, accelerating trend on a brief, orderly pause.

### Visual Checklist
1. **Strong, Clean Prior Push:** Price has pushed decisively to a fresh swing extreme with strong separation between the yellow `8 EMA` and the black `24 EMA`.
2. **Straight, Strongly Sloping `8 EMA` (No Buckling/Bubbling):**
   - As price pulls back, the `8 EMA` should remain **steeply sloped and nearly straight** (bright yellow), **not** curling flat, bubbling sideways, or turning into choppy gray waves.
   - *(Nuance from Clip #5: a slight 1-bar slowdown in an otherwise steep yellow `8 EMA` is acceptable; reject when it genuinely flattens/buckles into alternating chop.)*
3. **Clean 2-Opposite-Color-Bar Pullback:**
   - Specifically look for **2 consecutive opposite-color bars** (2 red bars in an uptrend; 2 blue bars in a downtrend) pulling cleanly back to approach or penetrate the sloping `8 EMA`.
   - Single opposite-color bars are generally skipped because they are too shallow/brief; 3+ opposite-color bars usually bend/buckle the `8 EMA` and transition into either chop or a `24 EMA` pullback.
4. **Color-Flip Entry Trigger:**
   - A range bar flips color back in the direction of the trend right off the `8 EMA` (closing on the trend side of the `8 EMA`).

### Classic Visual Examples in This Folder
- **Good `8 EMA` Takes:** [Clip 1](marked_clips/clip01_review.md) (`1`, `3`, `5`), [Clip 2](marked_clips/clip02_review.md) (`1`, `2`), [Clip 5](marked_clips/clip05_review.md) (`2`), [Clip 6](marked_clips/clip06_review.md) (`#64 RED`), [Clip 8](marked_clips/clip08_review.md) (`3`, `4`).
- **Clear `8 EMA` Skips (Buckled/Choppy):** [Clip 1](marked_clips/clip01_review.md) (`Skip A`, `Skip B`), [Clip 4](marked_clips/clip04_review.md) (`Skip 1`–`Skip 3`), [Clip 7](marked_clips/clip07_review.md) (`Skip A`, `Skip B`).

---

## 4. What Makes a Good `24 EMA` Bounce

The `24 EMA` bounce is the **deeper trend-resumption** setup — catching a healthy, orderly pullback to the trend's main spine after a strong leg with wide EMA separation.

### Visual Checklist
1. **Wide Prior Separation Between `8 EMA` and `24 EMA`:**
   - Before the pullback begins, the yellow `8 EMA` must have separated cleanly away from the black `24 EMA` following a strong directional move to a fresh swing extreme (not in congestion).
2. **Strongly Sloping, Unbuckled `24 EMA`:**
   - The **black `24 EMA` itself** must stay **steeply sloped and smooth** right through the pullback — **not** rounding over, flattening out, or bubbling sideways.
   - *(The faster `8 EMA` is allowed to bend and turn gray during a `24 EMA` pullback, because price has to cross through the `8 EMA` to reach the `24 EMA`.)*
3. **Clean, Direct Single-Leg Pullback (No Messy Zig-Zag):**
   - Price should travel **directly** from the fresh swing extreme into the `24 EMA` in one clean pullback — **not** dropping to the `8 EMA`, jumping back up to form a lower high, and then rolling over to the `24 EMA` (reject multi-swing zig-zags like `2A`/`2B` in Clip 1).
   - **Slight Noise Flutter Allowed:** A tiny 1-bar pause/flutter in the trend direction on the way to the `24 EMA` is fine as long as it is just minor noise and **not** a significant counter-bounce back toward the swing extreme (e.g., Nov 4 `08:40:43` and `08:43:37`).
   - **First Touch Only:** Skip messy second or third touches rolling over after the first bounce has already occurred (e.g., `4B` in Clip 1, `Skip B` in Clip 8).
4. **Controlled Counter-Trend Momentum (Not an Overextended Snapback):**
   - Avoid setups where price plunged *far* away from the `24 EMA` and then charged 4–5 full bars straight back against the trend while visibly flattening the `24 EMA` — that signals heavy counter-trend reversal momentum rather than a healthy pullback (e.g., Nov 6 `07:05`).
5. **Proximity Zone Around the `24 EMA`:**
   - Price does not have to hit the `24 EMA` to the exact tick: a clean pullback that **slightly penetrates** the `24 EMA`, **touches** it, or comes **extremely close** within a tight proximity zone on the trend side still qualifies — provided it does not slice cleanly through and close on the wrong side of a flat `24 EMA`.
6. **Color-Flip Entry Trigger:**
   - A range bar flips color back in the trend direction right off the `24 EMA` zone.

### Classic Visual Examples in This Folder
- **Good `24 EMA` Takes:** [Clip 1](marked_clips/clip01_review.md) (`4A`), [Clip 2](marked_clips/clip02_review.md) (`Skip B` if not already in a trade), [Clip 5](marked_clips/clip05_review.md) (`1`), [Clip 8](marked_clips/clip08_review.md) (`1`, `2`), [Nov 4 Sequence](raw_screenshots/review_nov04_0825_0845_24ema_sequence.png) (`08:26:07`, `08:39:18`, `08:40:43`, `08:43:37`), and [Manual 24 EMA Wins Sheet](eyeball_audits/ema24_manual_wins_eyeball.png).
- **Clear `24 EMA` Skips (Messy Zig-Zag / 2nd Touch / Flat 24):** [Clip 1](marked_clips/clip01_review.md) (`2A`, `2B`, `4B`), [Clip 8](marked_clips/clip08_review.md) (`Skip A`, `Skip B`), and Nov 6 `07:05` (Panel #3 on [Mechanical 24 EMA Losses Sheet](eyeball_audits/ema24_losses_eyeball.png)).

---

## 5. Original Manual Trade Management & Exit Philosophy
- **Starting at Zero Profit (First Trade of the Day):**
  - If the trade swings straight into a **1-bar profit**, take that quick profit to get ahead on the day.
  - Otherwise, allow a **2-bar protective stop** against the trade.
- **When Negative or Already in Profit on the Day:**
  - Set a **2-bar protective stop** below (for longs) or above (for shorts) the trade.
  - **Let winners run** until the **first opposite-color range bar closes in profit** (factoring in ~2 ticks of exit spread/slippage), aiming to capture 4–5 bar directional bursts while capping losses to ~2 bars.
- **Session Edge ("Calling the Game"):**
  - Unlike fixed-length games, once you have a solid winning session you can stop trading and walk away ahead rather than being forced to trade through deteriorating conditions.
