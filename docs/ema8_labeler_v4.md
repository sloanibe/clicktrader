# EMA8 labeler V4

Review starts at #1 in Ema8FeedbackV4_MESZ26.csv in the Windows ema8_feedback directory. Use the new numbers for feedback. MESZ26_V3_V4_ids.csv maps the initial chart by bar and time. Blank IDs indicate a marker unique to one version. V3 grades and notes remain in Ema8Feedback_MESZ26.csv.

Two-bar A+, A, B and M grades retain V3 rules. R1 and R3 are experimental, recorded separately from manual labels. Full displacement measures the distance from the close before the pullback to the deepest countertrend wick through confirmation. The percentage divides that distance by the positive gap from the starting close to its own EMA8. Close and wick fields exclude confirmation. Swing measures the largest countertrend move between ordered extremes on different bars from the first pullback through confirmation.

- R1 requires one opposite bar and at least 125% of the starting gap.
- R3 requires three opposite bars and at least 10 ticks of full displacement.
- Both require trend-aligned slopes of at least 40° and 45° respectively, positive steps in both EMAs, separation of at least eight ticks and 30-bar clearance of at least ten ticks. The 50-bar gate applies only to standard setups. The impulse must start within the session. Require at least five bars clear of EMA24, confirmation within one tick of EMA8 or penetrating up to 5.5 ticks, and a close on the trend side.

ShowResearch hides or displays both research classes. ShowQuality hides grades for blind review when disabled. ShowOverlaps reveals blocked markers with an asterisk. Display settings leave sequential simulation unchanged. Replay includes research alongside eligible two-bar setups and continues after the first winner for review. This indicator submits no orders.

Run python3 tests/test_ema8_labeler.py for engine checks. For the original fresh 30-session export, run python3 research/ema8_displacement/check_v4.py before grading to verify against displacement_30 and generate the ID map. The same contract informed threshold selection, so this comparison verifies implementation and cannot establish out-of-sample performance.
