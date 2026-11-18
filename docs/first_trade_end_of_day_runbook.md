# First Trade of the Day: end-of-day runbook

Use this procedure whenever Mark asks to run or update the first-trade-of-day
analysis. It accepts new RangeBarDiagnostic exports and preserves a cumulative
record. The original November11 study remains unchanged as a historical reference.

## Daily operation

1. After the **2 pm chart/Pacific session close**, refresh the MES six-tick
   range chart. Keep enough loaded history for indicator context.
2. Clear any diagnostic range selection, then **hold Alt+A and left-click**
   to export the entire chart. The CSV normally appears under
   `C:\rangebar_diagnostics`. Keep the CSV, not just the Markdown report.
3. Double-click **Run First Trade End of Day Analysis.cmd** on the desktop.
   It validates today's frozen rules and runs a separate parameter study
   when the export has enough clean history.
4. Read **First Trade of the Day Reports\latest_report.txt** on the desktop.
   Check the session date, contract and export path. Parameter research is in
   **latest_research_report.txt** and the timestamped run's research folder.

The launcher uses the newest diagnostic CSV and explicitly requires today's
Pacific date. It will not silently substitute yesterday's result. It does
not press the chart export hotkey for you. No scheduled/background job has
been installed; a fresh export and launcher run are currently required.

## Commands for an assistant

Project: `/home/mark/dev/projects/clicktrader`.
Canonical journal: `/mnt/c/Users/Mark/Desktop/First Trade of the Day Reports`.

Normal daily run, after export:

```bash
python3 tools/run_first_trade_daily.py --latest --today --research \
  --output-root '/mnt/c/Users/Mark/Desktop/First Trade of the Day Reports'
```

Use a supplied CSV and explicit session for replay or a late report:

```bash
python3 tools/run_first_trade_daily.py \
  --diagnostic '/mnt/c/rangebar_diagnostics/RangeBarDiagnostics_YYYY-MM-DD_HHMMSS.csv' \
  --session YYYY-MM-DD --research \
  --output-root '/mnt/c/Users/Mark/Desktop/First Trade of the Day Reports'
```

Backfill complete clean sessions in an export:

```bash
python3 tools/run_first_trade_daily.py --diagnostic '/path/to/export.csv' \
  --all-sessions --research \
  --output-root '/mnt/c/Users/Mark/Desktop/First Trade of the Day Reports'
```

Omit `--research` for frozen-rule validation only. If neither `--today`,
`--session` nor `--all-sessions` is supplied, the latest date with observed
06:30–14:00 bars is selected, even if invalid; an invalid latest date fails
instead of falling back to an older clean one. Use `--today` for the routine
daily command so a stale chart/export cannot masquerade as today's result.

## Frozen entry protocol

Machine-readable rules: [first_trade_daily_v1.json](../config/first_trade_daily_v1.json).
Protocol ID: `first_trade_v1_2026_11_11`.

The principal candidate keeps current baseline entry gates and adds:

- EMA8: eligible06:45–14:00, current EMA8/24 gap at least11 ticks.
- EMA24: eligible07:00–14:00, current **three-bar** EMA24 slope at least30°
  in trade direction, while retaining the baseline five-reading average20°.
- First qualifying entry from either source at signal close; at most one
  per trading day. Same-bar duplicate sources count as one entry.
- +6 ticks before −12 ticks on subsequent bars through session close.
  Unresolved stays in the denominator; valid no-trade days are separate.
- MES tick size0.25, six-tick range bars, chart/Pacific timestamps.
  No EMA50. RSI/ADX/Stochastic are not required for the principal candidate.

The scorecard also evaluates fixed controls: unfiltered combined baseline,
each waiting leg individually, prior RSI confirmations, and EMA8/Stochastic
from06:30 or06:45. The06:45 Stochastic variant was identified retrospectively
in the original study; its later frozen observations remain useful, but the
old21/21 should not be described as untouched validation.

The original27-day principal result is26/27, with arithmetic mean entry
07:28:50 and median07:11:37. This is a regression reference, not a required
future result or an assumed success probability.

## Data acceptance

Export **the whole chart**, including pre06:30/overnight indicator history,
all daytime bars and the final minute before14:00. Indicators use overnight
context; entries are never simulated during evening hours.

The runner requires at least280 usable source bars before the first RTH bar,
and excludes incomplete sessions, oversized bars, same-session gaps over one
hour, and open/close discontinuities over one range, following the original
study's quality policy. The newest active overnight session may remain partial;
it does not invalidate the preceding completed daytime session.

A missing/incomplete/corrupt requested day is **an input failure**, not a
no-trade result. Do not enter it into the success denominator. Correct the
export and rerun. Early-close sessions are not covered by this14:00 protocol;
do not silently change their close time to obtain an acceptable result.

The exporter supplies EMA8/24 values and EMA8 slopes. The current baseline
detectors are reconstructed by the frozen offline evaluator; old diagnostic
EMA24 flags and old5/10-tick or12-bar outcome labels are ignored. Native chart
RSI/Stochastic/ADX value parity remains unclaimed for research confirmations.

## Two separate outputs

**Frozen daily validation** answers: What would the already-recorded rules
have selected first today, and did that entry reach the six-tick target before
the twelve-tick failure distance? It never edits thresholds or uses a later
signal to replace an earlier selected trade.

**Parameter research** repeats the reusable first-daily study on the current
export, separately. It needs at least21 complete clean sessions. Earlier
sessions develop rules, the next five validate, and the latest six provide
a consistency check. Coverage minimums scale with development length. It
repeats the2,515-policy library, source-specific selections, combined waiting
streams and expanding-window checks. Historical/reused dates are not a new
holdout. A suggestion is a hypothesis for later sessions, never an automatic
change to today's frozen scorecard.

With fewer than21 clean sessions, research is marked skipped while valid
daily frozen results still complete. Load more chart history to repeat the
full search. Do not concatenate exports from different contracts or combine
bar numbers from independently reloaded charts as if they were one timeline.

## Cumulative journal and reproducibility

Desktop report directory contains:

- `latest_report.txt`: fixed daily results and cumulative scores.
- `latest_research_report.txt`: most recent requested parameter-study result.
- `latest_status.txt`: success/error and date; check this after any failure.
- `history.csv`: one record per protocol fingerprint, contract, session and
  alternative profile. Do not sum alternative profiles as real extra trades.
- `summary.csv`: scores separated by profile, contract and validation phase.
- `revisions.csv`, when needed: prior/new records for a changed historical
  result. Renumbered bars or a new overlapping export do not add another trade.
- `runs/<timestamp...>/`: source manifest/hash, frozen protocol snapshot,
  session audit, exact daily choices, eligible events and report. Research
  subfolders contain parameter definitions, all first-event schedules,
  development scan, locked selections, per-day results and walk-forward rows.

Rerunning the same export/session is idempotent. Overlapping chart exports
update provenance rather than double-counting the date. If a materially
different result appears for the same key, it replaces that key's current
record and preserves both versions in `revisions.csv`; report the revision.
Keep the original CSV exports so source hashes can be checked later.

Phases remain separate:

- `historical_replay`: dates through November11,2026, already researched.
- `forward_frozen_rules`: later dates whose session began after this protocol
  was frozen. This does not authorize subsequent parameter retuning.
- `post_research_replay`: later dates that nevertheless occurred before the
  current protocol file was frozen; do not relabel them as forward results.

The runner checks evaluator fingerprints and reports chart-source drift.
Do not silently replace frozen code or edit the protocol to improve an old
result. A deliberate rule change needs a new protocol version and a new
forward-validation cohort. No strategy/indicator source is modified by the
runner or the parameter study.

## What to report back each day

State the contract/session and whether the data passed. For the principal
profile, report first-entry time, source8/24, direction, reference close and
TARGET/STOP/SESSION_CLOSE/NO_TRADE. Show new frozen-forward cumulative wins,
failures, unresolved cases and skipped days separately from historical replay.
Distinguish arithmetic average entry time from median. Mention any revisions
or failed data checks. Summarize parameter findings separately, with coverage,
latest-six and walk-forward results; do not claim a dependable96% or100%
probability from a small fitted sample.

Scheduling can be added once a fresh daily export is reliably available and
a run time is agreed. A schedule alone cannot analyze chart data that has not
been exported. This setup currently provides a manual one-click daily run.
