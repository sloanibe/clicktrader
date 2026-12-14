# RangeBar8PinBarLabeler V1

Apply **RangeBar8PinBarLabeler** to the seven-tick MESZ26 range chart with Pacific timestamps. It reads completed bars from 06:30 until 13:00. It draws markers only and has no order logic. The older candle-shape prototype is backed up in the Windows pinbar_review/before_v1 folder.

## How to read a marker

**P1 PB1** means signal 1 and a one-tick body. PB0 and PB2 identify zero- and two-tick bodies. An arrow underneath indicates a bullish signal, one above indicates bearish. A tilde means the tail fell one or two ticks short of the prior open. An asterisk indicates an overlap with an earlier simulated position, hidden by default. An optional #2 means the second pin since the EMA ordering changed within the session. It counts all qualifying pins before display filters.

The study uses the two-example reference settings. The tail must be at least five ticks, the close at least one tick beyond the prior extreme, the tail at or within two ticks of the prior open or farther through it. The 8 EMA must be above the 24 for a long and below for a short. The three-bar directional slopes must reach 60° and 45°. Require two preceding bars entirely clear of their own 8 EMA and a close at least ten ticks from the current 8 EMA. This leaves three ticks of white space at the nearest wick. The first four session bars establish context. A malformed in-session range bar pauses detection for 120 chart bars as in the original experiment.

## Review

Tell the assistant the P number and decision. The Windows file is **C:\rangebar_diagnostics\pinbar_review\PinBarFeedbackV1_MESZ26.csv**. Labels describe setup quality. Outcomes are kept separately. Notes can contain CSV-quoted commas on one line. To refresh the chart after an external grade hold Alt+R and left-click. The chart also accepts the following shortcuts. Hold the keys while left-clicking the signal bar.

| Keys | Action |
|---|---|
| Alt+G | GOOD, green |
| Alt+B | BAD or skip, red |
| Alt+M | Mark a missed setup on an unmarked bar, teal M number |
| Alt+X | Clear a grade or remove a manual marker |
| Alt+R | Reload the CSV |

Manual markers need four earlier valid bars that session. They leave automatic P numbers and replay state untouched. Changing display options does not reset feedback. The preloaded feedback file fixes P1–P746 to the reference export using time and OHLC. Keep the file if loading partial history. A new symbol gets a separate file. New historical detections append new IDs. The chart needs sufficient prior history to reproduce EMAs and overlap decisions.

## Display inputs

- **ShowPB0**, **ShowPB1**, **ShowPB2** select body types. **ShowNearMisses** off requires the wick to reach the prior open or beyond.
- **ShowRunOrder** adds the pin's position in the EMA run. **FirstPinOnly** hides repeats. Both default off. An uninterrupted run ends at an EMA order change, a session boundary or a chart discontinuity.
- **DisplayStart** and **DisplayEnd** are HHmm filters within the research window. Use 1100 and 1300 for the late review. **ShowDetails** and **ShowLegend** control annotation density.
- **ShowOverlaps** reveals the signals that occurred during a simulated trade. The replay starts at the signal close with +7/−14 tick levels and the first non-losing opposite close after a favorable move. The exit bar can signal again. All filters only change display. Filtered signals still participate in the reference replay. No daily cutoff is applied.

The review viewer uses the same IDs and includes an optional first/repeat filter. P127 and P135 are the two November 12 references. P136 is the overlapping pin after P135. The first November 2 morning examples are P1 through P5 and the first afternoon example is P10.
