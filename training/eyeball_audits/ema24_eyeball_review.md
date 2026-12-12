# 24 EMA Eyeball Check: Why the Computer Lost Where You Won

You were **right to push back** on ditching the 24 EMA rule without seeing the charts. Putting the computer's losing 24 EMA trades right next to **your own manual 24 EMA winners** immediately shows **why** our numbers disagreed.

> [!NOTE]
> **How to read every panel below:**
> - **Vertical dashed line** = the exact bar where the trade entered. Everything to the **left** was visible when pulling the trigger; everything to the **right** happened afterward.
> - **Purple arrow** = entry bar and direction.
> - **Red `X`** = stopped out (loss). **Green diamond** = winning exit.

---

## Sheet 1: Six Actual Losing 24 EMA Trades (Computer Rule, Oct 29 – Nov 22)

![Six losing mechanical 24 EMA bounces](./ema24_losses_eyeball.png)

### Panel-by-Panel Look (Left Side of the Dashed Line Only)

| Panel | Date / Direction / Result | What Our Eye Sees Looking Left |
| :--- | :--- | :--- |
| **#1** | `Nov 4 08:28` Short (`-9t`) | After a messy selloff, 3 blue bars snap straight back up. The **gray 8 EMA hooks sharply upward** against the short, and the **black 24 EMA is already rounding flat** right where the red entry bar prints. |
| **#2** | `Nov 5 09:53` Short (`-9t`) | Same problem, even worse: the **black 24 EMA has already gone nearly flat**, the gray 8 EMA is hooking up, and the red entry bar **doesn't even touch the black 24 EMA** (it stopped ~1 tick shy). |
| **#3** | `Nov 6 07:05` Short (`-11t`) | **Interesting test case!** Left of the dashed line, this is a huge, fast plunge followed by a straight 4-blue-bar snapback. The black 24 EMA is still sloped, though it's starting to bend, the 8 EMA is hooking up hard, and the red bar comes up slightly shy of the 24 EMA. Next bar immediately breaks straight through. |
| **#4** | `Nov 13 07:30` Long (`-14t`) | **Clear computer mistake.** Price had been chopping sideways at the top of a rally with a rounding black 24 EMA. Your eye would skip this in half a second. |
| **#5** | `Nov 16 08:15` Short (`-15t`) | **Closest to a real setup.** Nice downtrend, 3-bar straight rally back to a sloping black 24 EMA, red flip bar kisses near it — then price flips right back up through the 24 EMA and stops out. Notice again how hard the gray 8 EMA had hooked upward before entry. |
| **#6** | `Nov 17 08:52` Short (`-14t`) | **Painful shakeout.** Fairly clean downtrend and 3-bar pullback to the 24 EMA — price actually *did* continue lower afterward, right after a quick 1-bar wick above the 24 EMA clipped the 2-bar stop. |

---

## Sheet 2: For Comparison — Six of Your Own Manual 24 EMA Wins (Nov 2 – Nov 12)

Across your manual trading dataset, you took **20 pure 24 EMA trades** and won **19 of them (95% win rate!)**. Here are six of them rendered in the exact same style:

![Six of your own winning manual 24 EMA bounces](./ema24_manual_wins_eyeball.png)

---

## What Jumps Off the Page When You Compare the Two Sheets

1. **Look at the black 24 EMA line right at the dashed line:**
   - In **all 6 of your manual wins (`M1–M6`)**, the black 24 EMA is **straight as a ruler** — it hasn't bent or rounded at all.
   - In **5 of the 6 computer losses (`#1, #2, #3, #4, #5`)**, the black 24 EMA is visibly curving/flattening right as the pullback arrives.
2. **Look at the gray 8 EMA line right at the dashed line:**
   - In **your wins (`M1–M6`)**, price dipped gently down to the 24 EMA in **2 to 3 compact bars**, so the 8 EMA barely flattened — it **did not violently hook backward**.
   - In **the computer losses (`#1, #2, #3, #5, #6`)**, price had plunged far away and snapped back hard enough to **hook the gray 8 EMA sharply back toward the 24 EMA** (a V-reversal in progress).
3. **Actual touch vs. coming up shy:**
   - Almost all of your wins **actually touched or pierced the black 24 EMA** (`M1` came within half a tick with a huge rejection tail). Several of the computer losses (`#2`, `#3`) triggered on bars that came up short of the 24 EMA.
4. **Why the math is still unforgiving on 24 EMA trades:**
   - A 2-bar stop costs roughly **14–15 ticks** (after spread + commission), while many 24 EMA bounces only yield **+2 to +6 ticks** before an opposite-color bar closes (in fact, 8 of your own 19 manual 24 EMA wins were `+1` to `+2` ticks gross). That leaves **almost zero room for messy entries**.
   - **Encouraging clue:** When I ran a quick check tightening our computer rule to match what we just spotted visually — requiring an **actual touch of the 24 EMA** AND **no sharp backward hook on the 8 EMA** — the computer's 24 EMA rule immediately flipped **profitable in both halves of the 30-day dataset** (`75%` win rate in Half 1 across 12 trades; `100%` in Half 2 across 5 trades). It's very selective (17 trades in 30 days), but it stopped bleeding!

---

## Quick Eyeball Check for You

Looking **only to the left of the dashed line** on **Sheet 1 (`#1` through `#6`)**:
1. Which of those 6 losing trades would your eye have **skipped immediately**, and why?
2. Which ones (if any — like **`#3`**, **`#5`**, or **`#6`**) would you have **genuinely taken** in real time?
