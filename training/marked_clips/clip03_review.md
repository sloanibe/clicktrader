# Clip 3 — Markup & Simulation Verdict on Both Dilemmas

![Clip 3 Markup](./clip03_markup.png)

## 133,371-Bar Simulation Test (`Oct 29 – Nov 22` IS vs. `Nov 23 – Dec 9` Blind OOS)
*(Exact `ManualTrading` exit engine, including 2-tick exit spread + 1-tick MES commission on every trade; `Box100 >= 21t`, `s8 >= 40°`, `s24 >= 40°`, `sep >= 6t`, `pen8 <= 5t`.)*

| Setup Variant (`06:30 – 11:00 PT`) | In-Sample (`Oct 29–Nov 22`) | Blind OOS (`Nov 23–Dec 9`) | Verdict |
| :--- | :--- | :--- | :--- |
| **Core: Exact `2-opp-bar 8 EMA`** (`1`, `2`) | `N=64`, **`67.2%` WR**, **`+1.66t` net**, `PF 1.48` | `N=53`, **`71.7%` WR**, **`+2.40t` net**, `PF 1.65` | **HIT `~70%` TARGET!** |
| `1-opp-bar 8 EMA` — ANY tail (`T1–T4`) | `N=88`, `45.5%` WR, `−3.24t` net, `PF 0.49` | `N=61`, `49.2%` WR, `−2.56t` net, `PF 0.57` | **Hard Skip** |
| `1-opp-bar 8 EMA` + `Tail >= 4t` | `N=48`, `45.8%` WR, `−4.17t` net, `PF 0.38` | `N=26`, `65.4%` WR, `−0.38t` net, `PF 0.91` | **Hard Skip** (dilutes core) |
| `0-opp-bar Pin Tail >= 4t` (`06:30–09:30 PT` only) | `N=14`, `64.3%` WR, `+0.71t` net, `PF 1.21` | `N=11`, `81.8%` WR, `+2.91t` net, `PF 1.78` | **Interesting bonus** (small `N`) |
| `24 EMA` Near-Miss `<= 2t` shy (`Box100 >= 14t`, `<= 5` bars) | `N=14`, `50.0%` WR, `−3.07t` net, `PF 0.56` | `N=17`, `58.8%` WR, `−0.71t` net, `PF 0.87` | **Don't loosen to `2–4t` shy** |
| `24 EMA` Near-Miss `<= 3t` shy (`Box100 >= 14t`, `<= 5` bars) | `N=32`, `40.6%` WR, `−3.84t` net, `PF 0.48` | `N=28`, `53.6%` WR, `−0.43t` net, `PF 0.92` | **Dilutes core** |

## Takeaways Logged to `manual_style_playbook.md`
1. **Your strict 2-opposite-bar `8 EMA` rule is pure gold:** Adding `pen8 <= 5t` (preventing deep slices past the 8 EMA) pushed **Exact 2-opp-bar `8 EMA`** (`06:30–11:00 PT`) to **`67.2%` WR IS / `71.7%` WR Blind OOS** (`+1.66t` / `+2.40t` net, `PF 1.48 / 1.65`) — **crossing your `70%` target!**
2. **Skip 1-red-bar `8 EMA` dips (`T1–T4`) even when they look gorgeous on a trending clip:** Across 6 full weeks, 1-opposite-bar touches lose heavily (`45–49%` WR, `−3t` to `−4t` net) because bar #2 of the pullback routinely stops them out.
3. **Pure 0-opposite-bar long-tail pin bars (`>= 4t` lower tail stabbing the rising 8 EMA mid-climb)** are the *one* non-2-bar variant that actually tested positive in both halves during `06:30–09:30 PT` (`64.3%` IS / `81.8%` OOS, though only `25` trades total).
4. **24 EMA proximity tolerance (`N24`):** Widening the 24 EMA band to `2–4` ticks shy lost in-sample (`40–50%` WR) and diluted the core `8 EMA` strategy—when price stops 3–4 ticks shy of a steeply rising 24 EMA, it has already buckled the 8 EMA without actually reaching the liquidity sitting at the 24 EMA.
---

## User Final Verdict & Calibration Takeaways
- Highlighted two key research questions for simulation: (1) whether 1-bar / long-tail dips into a strongly sloping `8 EMA` (without a 2-bar pullback) are worthwhile, and (2) how close is close enough for a near-touch `24 EMA` bounce.
- Simulation verdict across `133,371` 7-tick bars confirmed: keep the strict **2-opposite-bar `8 EMA`** rule (1-bar dips lost money) and keep `24 EMA` proximity tight.
