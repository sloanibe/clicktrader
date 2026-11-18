# Selective 8–24 recalibration, November 12, 2026

Full [research report](../analysis_output/selective824_recalibration_2026_11_12/report.txt), [locked selection](../analysis_output/selective824_recalibration_2026_11_12/selection_lock.json), [daily results](../analysis_output/selective824_recalibration_2026_11_12/daily.csv), and [proposed rules](../analysis_output/selective824_recalibration_2026_11_12/proposed_rules.json).

The report compares the original indicator with a recent-weighted candidate, maintaining at least one signal on every clean historical day and excluding the entire November 12 session from calibration. Current directional EMA8 slope is the main improvement; the RSI contribution is small. Production source files and frozen daily-validation rules are unchanged.

The user subsequently requested implementation of the selected slope-plus-RSI
candidate. The [selective indicator](ema_8_24_selective_bounce.md) and
[matching diagnostic](diagnostic_selective824_signals.md) now implement it.
The dated research report remains a record of the analysis before implementation.
The original source used for calibration is preserved as
[baseline_indicator.cs](../analysis_output/selective824_recalibration_2026_11_12/baseline_indicator.cs).
