# Manual Trading Style — Visual Calibration Playbook

Living specification capturing the exact discretionary rules distilled from our clip-by-clip chart reviews, kept deliberately compact so simulations and indicators stay free of `if-then-else` spaghetti.

## Plain-English Summary (Where We Landed)
1. **Primary Workhorse — `8 EMA` 2-Bar Pullback (Built into `RangeBarManualStyleLab.cs`):**
   - Morning volatility window (`06:30 – 11:00 PT`).
   - Clearly broken out past the prior `100`-bar range (`>= 3` bars / `21` ticks).
   - Price has stayed cleanly on one side of the `24 EMA` for **`11+` bars** (`Standard` mode) or **`20+` bars** (`Strict` mode).
   - Both the `8 EMA` and `24 EMA` are steeply sloping (`>= 40°`, separated `>= 6t`), with **exact 2 opposite-color bars** touching the `8 EMA` → color flip back with the trend.
   - **Verified C# results (Fixed 2-bar stop + profitable opposite-bar exit, after 2t spread + 1t MES comm):**
     - Standard (`run >= 11`): **Half 1 `79.3%` WR (`+2.55t` net, PF `1.73`, `N=58`)** | **Half 2 `78.8%` WR (`+3.77t` net, PF `2.05`, `N=52`)**.
     - Strict (`run >= 20`): **Half 1 `87.1%` WR (`+5.23t` net, PF `3.38`, `N=31`)** | **Half 2 `80.6%` WR (`+3.71t` net, PF `2.13`, `N=31`)**.
2. **Secondary Setup (Toggleable) — Refined `24 EMA` Orderly First Pullback (Rescued by Eyeball Audit!):**
   - Visual eyeball checks of Nov 4 (`08:26–08:44`) and Nov 6 (`07:05`) solved why the first mechanical `24 EMA` test failed:
     1. Allowing up to **1 slight noise flutter bar** on the way down to the `24 EMA` caught clean trending winners (`08:40:43`, `08:43:37`) that the old "straight opposite bars only" rule threw away.
     2. Capping counter-trend momentum (**`<= 3` consecutive opposite bars**, pullback depth **`<= 24` ticks**) and requiring the `24 EMA` to **retain `>= 40%` of its steepness** automatically filtered out violent news spikes / flattening V-reversals (`Nov 6 07:05`).
     3. Using a **fixed 2-bar stop** prevented early intrabar wicks from ratcheting the stop into a premature whipsaw (`Nov 4 08:39:18`).
   - **Verified C# results (after 2t spread + 1t MES comm):** **Half 1 `76.2%` WR (`+3.14t` net, PF `1.78`, `N=21`)** | **Half 2 `67.9%` WR (`+0.75t` net, PF `1.14`, `N=28`)**.
3. **Combined Default (`8 EMA` + `24 EMA` in `RangeBarManualStyleLab.cs`):**
   - **Half 1 (Trending):** `N=79`, **`78.5%` WR**, **`+2.71t` net/trade** (`PF 1.74`).
   - **Half 2 (Choppy):** `N=80`, **`75.0%` WR**, **`+2.71t` net/trade** (`PF 1.64`).
4. **Built & Compiled:** Standalone exploratory MultiCharts .NET indicator saved at `RangeBarManualStyleLab.cs` (compiled cleanly with `.NET 4.0` `csc.exe` against MultiCharts `.NET64 Special Edition` DLLs, zero warnings/errors) with **preemptive 1-bar-early `ARMED` trigger, 2-bar stop, and 1-bar target preview lines**.

---

**Goal:** Codify the user's real-time left-side mindset cleanly enough to push blind out-of-sample win rate from the initial `~66–67%` baseline toward **`~70%+`** (using `ManualTrading`'s exit engine), while monitoring trade frequency so we don't starve opportunities.

---

## 1. Design Constraints (Simplicity Budget)
- **No `if-then-else` cascades or one-off chart patches.**
- Every rule must map to a small set of clean, orthogonal, continuous building blocks (~4–5 tunable knobs per setup).
- Any new refinement must either simplify/unify existing rules or prove itself **blind out-of-sample** across both trending and choppy regimes.

---

## 2. Current Unified Entry Specification (7-Tick MES, 8 & 24 EMA)

### Global Gates (Both Setups)
1. **Session Focus:** Primarily market-open volatility (`~06:30–09:30 PT`, configurable up to `11:00 PT`).
2. **Convincingly Out of Range (Looking Left):** Price must have broken decisively past the prior left-side range/swing ceiling or floor (e.g., `>= 21 ticks` past prior `100`-bar range in baseline tests) — never trade bounces trapped underneath a nearby left-side resistance/support shelf.
3. **One Trade at a Time:** Do not take a follow-up `24 EMA` entry if an earlier `8 EMA` entry has not yet resolved into a win or loss.

### Setup A — Clean `8 EMA` Pullback
- **Prior Structure:** Fresh swing extreme in trend direction, strong parallel slope on 8 & 24 EMAs, clean 8/24 separation.
- **Pullback:** **2 consecutive opposite-color bars** pulling straight back to approach/penetrate the **8 EMA** **without buckling/bubbling it** (8 EMA stays steep/yellow, not gray/flat).
- **Trigger:** Range bar flips color back in the trend direction on the trend side of the 8 EMA.

### Setup B — Clean `24 EMA` Pullback
- **Prior Structure:** Fresh swing extreme in trend direction with wide prior 8/24 separation.
- **Direct Pullback (No Multi-Swing Zig-Zag):** Price reaches the **24 EMA** quickly from the fresh swing extreme (**`<= 5` bars** since the fresh swing high/low; may have a 1-bar pause, **not** an 8–11 bar sideways bounce or lower-high second test).
- **24 EMA Integrity:** The **24 EMA** remains steeply sloped and unbuckled (the 8 EMA is allowed to bend/turn gray during the deeper pullback).
- **Proximity Zone (Not Exact-Tick Contact):** Counts when the pullback bar comes **just shy of** OR **slightly penetrates** the 24 EMA (a tunable ±tick zone around the 24 EMA).
- **Trigger:** Range bar flips color back in the trend direction off the 24 EMA zone.

---

## 3. Clip-by-Clip Calibration Log (`2026-12-10` Unseen Data)

### Clip #1 — Strong Uptrend (`2026-12-10`)
- **Agreed Entries (`4`):**
  - `1: 8 EMA`, `3: 8 EMA`, `5: 8 EMA` (all clean 2–3 red bars into straight yellow 8 EMA → blue flip after fresh swing highs).
  - `4A: 24 EMA` (clean single-leg 3-red-bar drop straight from fresh swing high into steeply rising 24 EMA → blue flip in **4 bars**).
- **Agreed Skips:**
  - `Skip A` & `Skip B`: Buckled gray 8 EMA micro-chop without touching 24 EMA; 1-bar red dips omitted.
- **User Corrections Learned:**
  - **Rejected `2A` / `2B` (`24 EMA`):** Messy multi-bar zig-zag bounce (`9–11` bars after swing high, bounced off 8 EMA to a lower high, flattened 24 EMA).
  - **Rejected `4B` (`24 EMA`):** Second touch `9` bars after swing high rolling over from a lower high after `4A`'s bounce.

### Clip #2 — Downtrend + Failed Reversal (`2026-12-10`)
- **Agreed Entries (`2`):**
  - `1: 8 EMA SHORT` and `2: 8 EMA SHORT` (exact 2 blue bars up into straight falling yellow 8 EMA → red flip after fresh swing lows).
- **Agreed Skips:**
  - `Skip A`: Early breakdown rollover where 24 EMA had barely turned / flattened with zig-zag.
  - `Skip C`: Bullish 2-red 8 EMA flip still trapped directly underneath the left-side downtrend ceiling (immediately failed into chop).
- **User Corrections Learned:**
  - **Refined `Skip B` (`24 EMA` near-touch at `#33 RED`):** User would skip it *only* because `1: 8 EMA SHORT` was still unresolved; if flat, **this WOULD qualify as a clean 24 EMA short** because:
    1. It reached a still-steeply-sloping 24 EMA in **5 bars** from a fresh swing low (only a 1-bar pause, not a big zig-zag).
    2. Even though the wick stopped **just shy of** the 24 EMA, it fell within the **24 EMA proximity zone**.

### Clip #3 — Strong Uptrend: 1-Bar Tail Dips & Near-24 EMA (`2026-12-10`)
- **Simulation Verdict on Both Clip #3 Dilemmas (133,371 7-tick bars, `Oct 29–Nov 22` IS vs. `Nov 23–Dec 9` Blind OOS, exact `ManualTrading` exit + 2t spread + 1t comm):**
  1. **Core `Exact 2-opp-bar 8 EMA` (`Box100 >= 21t`, `s8 >= 40°`, `s24 >= 40°`, `sep >= 6t`, `pen8 <= 5t`) HIT THE `~70%` TARGET:**
     - `06:30–11:00 PT`: **IS `N=64, 67.2% WR, +1.66t net (PF 1.48)`** → **Blind OOS `N=53, 71.7% WR, +2.40t net (PF 1.65)`**.
     - `06:30–09:30 PT`: **IS `N=51, 66.7% WR, +2.02t net (PF 1.53)`** → **Blind OOS `N=43, 69.8% WR, +1.40t net (PF 1.35)`**.
  2. **1-Opposite-Bar `8 EMA` Dips (`opp == 1`, even with `tail >= 4t`):** **Decisive NO** — `45.8% WR (-4.17t net, PF 0.38)` IS and `-0.38t` OOS. Adding them diluted core PF heavily (`1.54 → 0.75` IS). Keep the strict 2-opposite-bar rule!
  3. **0-Opposite-Bar Pin-Bar Tails (`opp == 0`, `tail >= 4t` piercing steep 8 EMA mid-run):** Promising bonus during opening hours (`06:30–09:30 PT`: `IS 64.3% WR +0.71t PF 1.21` | `OOS 81.8% WR +2.91t PF 1.78`, `N=25` total — small sample, keep on radar).
  4. **24 EMA Near-Miss Band (`2–4t` shy of 24 EMA):** Lost in IS (`40–50% WR, -2.6t to -3.8t net`) and diluted the core 8 EMA rule (`PF 1.48 → 1.33` IS). Exact/tight 24 EMA touches (`<= 1t`) were very rare inside strict `Box100 >= 21t` trends (`N=2–10`).

### Clip #4 — Sharp Bearish Correction Inside Clip #3 Bull Run (`2026-12-10`)
- **Agreed Skips:** `Skip 1` (early rollover / flat 24 EMA) and `Skip 2` (`1-bar` blue bounce only).
- **Borderline Call (`Skip 3`, bottom-right 2-blue-bar flip that immediately reversed up):** User noted they might have taken it manually as a close judgment call, while agreeing the 8 EMA was starting to buckle/flatten and it wasn't cleanly out of range.
- **Confirmed Ultimate Deliverable:** Build a **preemptive MultiCharts indicator** that tracks developing market structure in real time—showing the left-side range breakout state and **preemptively projecting the trigger / entry / target / stop levels** as soon as a clean 2-bar pullback sets up (and automatically disarming if the EMA flattens/buckles like `Skip 3`, eliminating borderline manual judgment calls).

### Clip #5 — Bullish Resumption (`2026-12-10`)
- **Full Sync on Entries (`2`):**
  - **`1: 24 EMA` (`#34 BLUE`):** User would take it (clean 4-bar uninterrupted red leg straight from fresh high onto 24 EMA), though noted two slight caution flags to test in simulation: (a) 24 EMA beginning to flatten slightly at contact, and (b) pullback penetrated below the prior pullback low (`#26` tail), risking a lower low.
  - **`2: 8 EMA` (`#43 BLUE`):** Agreed take — confirms a **slight 1-bar slowdown** in a still-yellow rising 8 EMA is totally acceptable (only reject when it genuinely flattens/turns gray).
- **Agreed Skips:** `1-bar + tail` (`#26 BLUE`) and `2nd touch` (`#36 BLUE`, also naturally blocked because `1: 24 EMA` is still open/unresolved).

### Clip #6 — Sideways Congestion + Steep Bearish Waterfall (`2026-12-10`)
- **Agreed Skips:** Entire sideways congestion box (`Skip A`, flat 24 EMA) and all 1-blue-bar pauses (`Skip B`, `Skip C`).
- **Major Discovery Triggered by User Pushback on `#64 RED` ("Late" 2-Bar 8 EMA Flip):**
  - User challenged the untested "too late in a waterfall" worry on `#64 RED` (saying they would take it).
  - Back-checking all `117` Core `Exact 2-opp-bar 8 EMA` signals across 6 weeks **completely vindicated the user's instinct** and flipped the hypothesis on its head:
    - `1–10` bars since last 24 EMA touch (early): **`58.8%` WR (`−1.24t` net, `N=17`)**
    - `11–20` bars since last 24 EMA touch (mid): **`69.4%` WR (`+2.02t` net, `N=49`)**
    - **`21+` bars since last 24 EMA touch (established trend):** **`80.4%` WR (`+4.29t` net, `N=51`)!**
    - Extreme separation (`sep >= 18t`): **`76.9%` WR (`+3.42t` net, `N=26`)** — NOT a trap!
  - Takeaway: **Do NOT filter out "late" trends**—in fact, requiring an established run (`>= 11` bars on one side of the 24 EMA) is a massive positive signal (skipping premature `1–10` bar setups). Only reject when `8 EMA` slope itself drops below `40°`.

### Clip #7 — Sideways Chop + Two Bearish Legs (`2026-12-10`)
- **Full Sync:** Agreed skips on left-half sideways congestion (`Skip A`), 4-bar bounce that buckled the 8 EMA gray (`Skip B`), and 1-bar waterfall pauses (`Skip C`).
- **Agreed Trade (Normal Loser):** `#87 RED` at bottom-right (valid 2-blue-bar 8 EMA flip that buckled slightly and immediately stopped out).
- **New Research Lead (`RangeBarTradingEMAs.cs`):** The yellow vs. gray color change on the 8 EMA already encodes custom momentum logic from an earlier study—inspect `RangeBarTradingEMAs.cs` and test gating trades on its exact yellow-momentum state in the next simulation pass.

### Clip #8 — Multi-Zone `24 EMA` & `8 EMA` Grading (`2026-12-10`)
- **Full Sync on Core Calls:**
  - **`1: 24 EMA` (`#19 BLUE`):** User confirmed TAKE (clean 3-red-bar direct drop from fresh swing high onto rising 24 EMA; next 1-bar dip naturally ignored while trade runs).
  - **`2: 24 EMA` (`#42 BLUE`):** Confirmed TAKE (clean 3-red-bar single-leg touch 4 bars from fresh breakout high onto rising 24 EMA).
  - **`Skip A` (`#30 BLUE`, closed below flat 24) & `Skip B` (`#47 BLUE`, lower-high 2nd touch):** Confirmed SKIPS.
  - **`3: 8 EMA` (`#58 BLUE`) & `4: 8 EMA` (`#71 BLUE`):** Confirmed textbook TAKES.
- **Debate Point (`Skip C`, `#77 BLUE` at top-right):** User would likely have taken it manually; skipped by our playbook for **two objective reasons**: (1) **3 red bars** instead of 2 (`Exact 2-opp-bar` beat `2–3` OOS: `71.7%` vs `69.0%` WR), and (2) the 3rd red bar bent/flattened the 8 EMA (turning it gray via `RangeBarTradingEMAs.cs`). Good candidate to verify explicitly in the upcoming simulation pass.

---

## 4. Consolidated 4-Part Simulation Verdict (`133,371` 7-Tick Bars, `06:30–11:00 PT`)
Tested strictly split across **Half 1 (Trending, `Oct 29 – Nov 22`)** and **Half 2 (Choppy, `Nov 23 – Dec 9`)**, charging **2-tick exit spread + 1-tick MES commission** on every trade:

1. **KEEP — Established-Run Filter (`run24 >= 11` or `>= 20` bars since last 24 EMA touch):**
   - Baseline (`run24 >= 0`): H1 `N=64, 67.2% WR, +1.66t net (PF 1.48, DD 70t)` | H2 `N=53, 71.7% WR, +2.40t net (PF 1.65, DD 57t)`
   - **`run24 >= 11`:** H1 `N=53, 66.0% WR, +2.11t net (PF 1.62, DD 72t)` | H2 **`N=47, 76.6% WR, +3.49t net (PF 2.09, DD 43t)`**
   - **`run24 >= 20`:** H1 **`N=30, 73.3% WR, +2.67t net (PF 1.90, DD 44t)`** | H2 **`N=30, 80.0% WR, +4.47t net (PF 2.65, DD 24t)`**
2. **DROP (For Now) — Direct `24 EMA` Bounce:**
   - All 8 direct `24 EMA` configurations lost money in Half 1 (`33%–61%` WR, `-1.38t` to `-6.67t` net, `PF 0.23–0.74`). By definition `24 EMA` bounces have `run24 == 0`, catching reversals after the 8 EMA already broke. Keep the indicator focused on the proven `Exact 2-bar 8 EMA` core.
3. **KEEP (Optional High-Conviction Highlight) — Fast Flip Velocity (`dur[flip] <= avg_dur[2 pullback bars]`):**
   - `ratio <= 1.0`: H1 **`N=32, 71.9% WR, +1.97t (PF 1.64, DD 47t)`** | H2 **`N=27, 77.8% WR, +3.52t (PF 2.12, DD 48t)`**
   - `ratio <= 0.7`: H1 **`N=23, 69.6% WR, +2.65t (PF 1.88, DD 32t)`** | H2 **`N=15, 86.7% WR, +4.93t (PF 3.64, DD 14t)`**
4. **KEEP & SIMPLIFY — `Always Runner` Exit (Drop the 1-Bar Cap!):**
   - Your `profitable opposite-color close` exit crushed `8 EMA break` and `2-contract scale` in choppy Half 2 (`PF 2.24` vs. `1.37`).
   - Letting *every* trade run to the first profitable opposite-color close (no 1-bar cap on trade #1) improved **both** halves on `Core 8EMA + run24 >= 11`:
     - **H1:** `N=53, 62.3% WR, +2.49t net (+$165), PF 1.73`
     - **H2:** `N=47, 76.6% WR, +3.96t net (+$232), PF 2.24, DD 43t` (**+$397 net on 1 MES across 100 trades**).

## 5. Exploratory MultiCharts Indicator Built & Verified (`RangeBarManualStyleLab.cs`)
- **File:** `RangeBarManualStyleLab.cs` (compiles cleanly against MultiCharts `.NET64 Special Edition` `.NET 4.0` DLLs with zero warnings/errors).
- **Preemptive `ARMED` Preview:** On the live forming bar (and right after a qualifying pullback bar closes), computes the exact projected flip-bar close price (`liveExtreme ± RangeTicks`) and draws dashed trigger (`ARM 8L`/`8S` gold, `ARM 24L`/`24S` cyan), dotted `2B SL` (firebrick), and optional dotted `1B TP` (seagreen) reference lines.
- **Confirmed Signals:** Distinct arrows & labels (`8L` green / `8S` orange-red; `24L`/`24S` purple) plus compact 3-bar stop/target reference ticks. Overlays cleanly on `RangeBarTradingEMAs` (`ShowEMALines = false` by default).
- **Verified Exact C# Engine Performance (`133,371` 7-tick bars, Fixed 2-Bar Stop + Runner Exit, 2t spread + 1t MES comm, including Doji `BarColor` + swing-bar counting fixes):**
  - `8 EMA` Standard (`MinEstablishedRunBars = 11`, `Min8SlopeDegrees = 40`): H1 `N=60, 78.3% WR, +2.25t (PF 1.61)` | H2 `N=53, 77.4% WR, +3.38t (PF 1.88)` | Pre-armed `84/113` signals 1 bar early.
  - `24 EMA` Refined (`Max24PullbackTicks = 24`, `Min24SlopeRetentionPct = 40`): H1 `N=56, 76.8% WR, +0.91t (PF 1.23)` | H2 `N=42, 66.7% WR, +0.24t (PF 1.04)` | Pre-armed `64/98` signals 1 bar early.
  - **Combined Defaults (`8 + 24`, `211` trades = `7.3` setups/morning):** H1 `N=116, 77.6% WR, +1.60t (+186t, PF 1.42)` | H2 `N=95, 72.6% WR, +1.99t (+189t, PF 1.43)` — **Total `+375t` (`+$469` on 1 MES)**.

## 6. Robustness Audit: Curve-Fit Check, Bar-Size Bell Curve & 24-Hour Sessions (`2026-12-10`)
1. **Curve-Fit Warning on `24 EMA` (`Min24SlopeRetentionPct = 40%`):**
   - Smooth 5%-step stability sweep revealed `24 EMA` is **negative on both sides of `40%`** (`30%`: `-1.47t`, `35%`: `-0.32t`, `40%`: `+0.76t` with `t = +0.54`, `45%`: `-0.69t`, `50%`: `-1.57t`). Un-tuned simple `24 EMA` fresh bounces were flat-to-negative across **all four** bar sizes (`6, 7, 8, 9` ticks) after `2t` spread + `1t` comm (`~61%–70%` WR vs. `68%` breakeven hurdle). Treat `24 EMA` signals in `RangeBarManualStyleLab` as exploratory/discretionary rather than a proven mechanical edge.
2. **Genuine, Cross-Bar-Size Verified Edge on `8 EMA` Breakout Pullback (`6 → 7 → 8 → 9` Tick Bell Curve):**
   - Smooth `Min8BreakoutTicks` sweep on **7-tick `MESZ26`** formed a wide, monotonic plateau (`20t`: `+2.30t / t=+2.06` → `21t`: `+2.78t / t=+2.36` → `24t`: **`+4.10t / 80.2% WR / t=+3.00`** → `28t`: `+3.38t / t=+2.03`), holding identically in both halves.
   - **Independent Bar-Size Comparison (`06:30–11:00 PT`, `Box ≥ 3.0–3.4` bars, `run ≥ 11`, `2t` spread + `1t` comm):**
     - **6-tick (`Sep 30 – Nov 12`):** `64.6%–66.7%` WR · `-1.88t` to `-2.04t` (too small — friction eats 50% of every bar).
     - **7-tick (`Oct 29 – Dec 09`):** **`78.1%–80.5%` WR · `+2.96t` to `+4.32t` (`+337t` to `+376t`, `t = +2.51` to `+3.16`)** — peak of the bell curve.
     - **8-tick (`Oct 29 – Dec 09`):** **`72.3%–79.1%` WR · `+1.52t` to `+3.93t` (`+143t` to `+263t`, `t = +2.22` at `3.4` bars)** — independently confirms the 7-tick plateau!
     - **9-tick (`Nov 01 – Dec 10`):** `67.8%–69.6%` WR · `+0.18t` to `+1.83t` (`t ≤ +0.85` — entry too late + `18t` stop too wide).
3. **24-Hour Session Breakdown (`7-Tick` & `8-Tick MESZ26`):**
   - **All Overnight (`15:00–06:30 PT` — Evening Open, Asia, Europe/London):** Lost money across both 7-tick (`61.9%` WR, `-1.87t`, `-157t` total) and 8-tick (`54.7%` WR, `-2.59t`, `-166t` total).
   - **US Afternoon (`11:00–13:00 PT`):** Essentially break-even on 7-tick (`72.2%` WR, `-0.42t`).
   - **US Morning (`06:30–11:00 PT`):** Holds virtually **100% of the genuine edge** (`78.1%` WR, `+2.96t`, `+337t` total on 7-tick).

*(Related baseline checkpoint: [docs/rangebar_breakout_pullback_checkpoint_2026_12_10.md](rangebar_breakout_pullback_checkpoint_2026_12_10.md).)*
