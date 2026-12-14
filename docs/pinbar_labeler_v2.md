# RangeBar8PinBarLabeler V2

The chart legend reads **Pin V2   4t air / 55°**. This indicator only draws research markers. It leaves the full trading day available for visual grading. No daily profit target, trade count limit, EMA strategy merge or order placement is enabled.

## Signal rules

On a completed seven-tick bar the nearest wick must remain at least four ticks away from the current 8 EMA. This is an eleven-tick gap from the close. The 24 EMA must slope at least 55° in the direction of the signal over three bars. Both tests use unrounded values.

V1’s other signal requirements remain in place. The directional 8 EMA slope must reach 60°, with the EMAs ordered and the previous two bars clear of the 8 EMA. A 0–2 tick body leaves a 5–7 tick tail. That tail may fall up to two ticks short of the prior open. The close must break the previous extreme by at least one tick.

The labeler takes the first qualifying pin after a simulated exit. Only the next bar onward is evaluated for exits. It assumes entry at the signal close, a nine-tick target move and a fourteen-tick stop move. All exits cost two ticks. An opposite close exits after a favorable excursion only if the trade retains at least breakeven after the two ticks. These assumptions control overlap visibility and isolated replays. An exit bar can qualify again. The display inputs and grading shortcuts are unchanged from V1.

## Review

The November 2–December 11 MESZ26 export produces 452 sequential IDs from 06:30 up to 13:00 Pacific, with 414 shown by default. Set ShowOverlaps to true to see the other 38. P1 starts November 2 at 07:14:14.912. P370 and P371 on December 3 correspond to V1 P604 and P608.

- Current feedback lives in `C:\rangebar_diagnostics\pinbar_review\PinBarFeedbackV2_MESZ26.csv`. It is separate from all V1 grades and notes. Hold Alt+G/B/M/X/R and left-click for good, bad, missed, undo or reload.
- Open `C:\rangebar_diagnostics\pinbar_review\MESZ26_V2\review.html` for a blind review. Use the first menu to inspect excluded V1 pins. The two November 12 reference buttons show why each was excluded. The reveal button shows an isolated trade, regardless of earlier pin activity.
- `v1_to_v2.csv` maps all 746 V1 IDs to V2 IDs or exclusion reasons. Always include the version when referring to older markers. The original source and feedback snapshot are in the Windows `before_v2` folder.
- Run `python3 research/pinbar/v2.py` from ClickTrader to rebuild the offline review, then `python3 tests/test_rangebar8_pinbar_labeler.py` to compare the platform-independent C# engine with the Python reference. If needed, PIN_V2_SEED names a new file for initial feedback. Existing feedback cannot be overwritten by this export.
