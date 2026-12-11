# Session Checkpoint — Range Bar Breakout + Pullback Research (2026-12-10)

Quick resume note capturing code changes, simulation findings, and next steps from the 2026-12-09/10 session.

## 1. Completed Code Changes
- **`RangeBarDiagnostic.cs`**:
  - Added automatic ingestion of `ManualTrading`'s exported trade CSVs (`ManualTrades_*.csv` in `ManualTradeDirectory`, default `C:\rangebar_diagnostics\manual_trades`, with optional `ManualTradeFile` override).
  - Matches trades onto exact chart bars by `Contract` + millisecond `EntryTime` + entry OHLC (and exit via bar-index offset + `ExitTime`).
  - Added `MANUAL TRADES SUMMARY` section to the diagnostic window and `.md` report, per-bar trade notes, MultiCharts Output export log confirmation, and 10 new CSV columns (`ManualTradeId` through `ManualTradeExitMode`; 73 total columns with all 63 original columns preserved in order).
  - Verified: standalone MultiCharts `.NET` DLL compile (`exit 0`), 121/121 checks in `tests/DiagnosticSelective824Tests.cs`, and **139/139** live match on `C:\rangebar_diagnostics\RangeBarDiagnostics_2026-12-09_235306.csv` (`133,371` 7-tick `MESZ26` bars, `2026-10-29` – `2026-12-09`).

## 2. Key Research Findings (Zero Lookahead, Chronological 50/50 IS/OOS Splits)

### A. Variant A (Passive Limit at Fast EMA) vs. Color-Flip
- Tested across `RangeBarDiagnostics_2026-11-12_090802.csv` (`80,902` 6-tick bars) and `RangeBarDiagnostics_2026-12-09_222603.csv` (`104,631` 8-tick bars).
- **Color-Flip outperformed automatic Variant A limit entries** across regimes: Variant A gets filled on straight-through reversals and broke down (`0/12` top in-sample configs survived) during the choppy `Nov 23 – Dec 9` regime (`36.3%` daily directional efficiency vs. `54.8%` in the `Oct 29 – Nov 22` selloff).
- On 6-tick and 8-tick bars without a range-breakout gate, the only cross-regime survivor was larger-EMA Color-Flip (`16/50` or `20/60`, `sep >= 20–24t`, fixed 2:1 swing targets `SL 24/TP 48` or `SL 32/TP 64`, RTH).

### B. Analysis of User's 139 Manual Trades (`Nov 2 – Nov 12`, 7-tick MES, 8/24 EMA)
- User's manual results: **139 closed trades**, **81.3% WR** (`113W/26L`), `+8.82t` avg win vs. `-10.12t` avg loss, `+734t` gross (`+$917.50`).
- Exact replay of `ManualTrading`'s exit engine matched `139/139` trades to the tick.
- Comparing the 139 clicked entries vs. 648 skipped 2-bar EMA-flip candidates on the same 9 days confirmed:
  1. **Genuine left-side visual signal:** Clicked trades had much more clear air to the left (`180` vs. `110` bars median), stronger breakouts past prior 100–150 bar ranges, and 3× steeper non-bubbling 8 EMA slope (`39.0°` vs. `12.8°` median).
  2. **Right-edge visibility gap (~14% WR):** Among 55 virtually identical left-side strict setups, the 29 clicked won `72.4%` vs. `30.8%` on the 26 skipped—explaining why causal indicators land around `~66–67%` WR rather than `81%`.

### C. Best Strictly Causal Recipe Found (7-Tick MES, `133,371` Bars, `Oct 29 – Dec 9`)
Tested with exact `ManualTrading` exit state machine (**2-tick exit spread + 1-tick MES commission** deducted on every trade):
- **Session:** `06:30 – 09:30 PT`
- **Out-of-Range Gate:** Prior impulse peak broke **`>= 21 ticks` (3 bars)** past the older **`100`-bar range** (`[i-110 : i-10]`)
- **Slope / Non-Bubbling Gate:** `8 EMA` 3-bar slope **`>= 40°`** AND `24 EMA` 3-bar slope **`>= 40°`** (`sep >= 4–8t`)
- **Trigger:** `2–3` consecutive opposite-color bars touching/crossing the `8 EMA`, then flipping color back with the trend
- **Performance (zero OOS decay):**
  - **In-Sample (`Oct 29 – Nov 22`, trending):** `N=53`, **`66.0%` WR**, `+2.30t` gross, **`+1.30t` net** (`+$86`), `PF 1.34`, `MDD 62t`
  - **Blind OOS (`Nov 23 – Dec 9`, choppy):** `N=51`, **`66.7%` WR**, `+2.25t` gross, **`+1.25t` net** (`+$80`), `PF 1.30`, `MDD 74t`
- **Sensitivity curves (monotonic across all 6 weeks):**
  - Breakout margin (`100`-bar box): `7t` (`50.8%` WR, `-1.67t`) → `14t` (`52.7%`, `-1.38t`) → `21t` (`57.1%`, `-0.37t`) → `28t` (`65.8%`, `+0.85t` net).
  - Slopes (`s8/s24`, holding `150`-bar box `>= 21t`): `0/20` (`58.8%`) → `30/35` (`60.2%`) → `40/40` (`64.0%`, `+0.86t` net) → `50/45` (`67.0%`, `+0.90t` net).
- **Fixed 2:1 swing exit comparison (`SL 21t / TP 42t`, `150`-bar box `>= 14t`, `sep >= 10t`, `s >= 40°/40°`, `06:30–11:00 PT`):**
  - IS: `N=70`, `47.1%` WR, `+7.17t` net (`+$628`, `PF 1.59`) | Blind OOS: `N=67`, `38.8%` WR, `+1.84t` net (`+$154`, `PF 1.13`).

## 3. Planned Next Steps
1. Build a visual MultiCharts **Swing / Range-Breakout + Pullback** indicator plotting the prior 100-bar range ceiling/floor, highlighting when price breaks `>= 21 ticks` into clear air, and flagging qualifying 8 EMA pullbacks (plus a separately tuned path for deeper 24 EMA bounces where `s24 >= 35°` without requiring `s8 >= 40°`).
2. Test live/honest discretionary overlays using MultiCharts **Bar-by-Bar Playback** (hiding future bars) with `ManualTrading` + updated `RangeBarDiagnostic`.
3. Scratch research scripts are preserved in `/home/mark/.gemini/antigravity/brain/e3d234b3-56f5-4ed9-a7be-d14a29f957d4/scratch/` (`opt_user_approach.py`, `audit_left_side.py`, `study_8tick.py`, `sweep_8tick.py`).
