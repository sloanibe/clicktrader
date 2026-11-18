#!/usr/bin/env python3
"""Write the recalibration comparison and exact proposed gates from saved results."""
import csv
import json
from pathlib import Path
import recalibrate_selective824 as study

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'analysis_output/selective824_recalibration_2026_11_12'


def read(name):
    with (OUT/name).open(newline='') as f:return list(csv.DictReader(f))


def main():
    lock=json.loads((OUT/'selection_lock.json').read_text())
    summary={(r['profile'],r['period']):r for r in read('summary.csv')}
    holdout={r['profile']:r for r in read('holdout_summary.csv')}
    events=read('prior_events.csv')
    for e in events:
        e['sources']=int(e['sources']);e['win']=e['win']=='True'
        for k in ('gap','fast','slow','tail','body','r28'):e[k]=float(e[k])
    profiles={'current':(study.Leg(1),study.Leg(2)),
        'current_slope40_only':(study.Leg(1,fast=40),study.Leg(2,fast=40)),
        'RSI28_8_only':(study.Leg(1,confirmation='r28_60_level'),study.Leg(2)),
        'locked_recalibration':(study.Leg(**lock['selected8']),study.Leg(**lock['selected24']))}
    ablations=[]
    for name,(a,b) in profiles.items():
        mask=sum(1<<i for i,e in enumerate(events) if study.accepts(e,a) or study.accepts(e,b))
        for label,days in [('all_prior_clean',lock['calibration_days']),('latest_five_clean',lock['recent_days'])]:
            ablations.append(dict(profile=name,period=label,**study.stats(events,mask,days,lock['recent_weight'])))
    study.engine.write_csv(OUT/'ablations.csv',ablations)
    def metric(r):return f"{r['wins']}/{r['signals']} = {100*float(r['success_rate']):.2f}%"
    lines=['RANGEBAR-8-24 SELECTIVE BOUNCE - RECALIBRATION STUDY',
        'November 12, 2026. Research proposal; production indicator and diagnostic rules remain unchanged.','',
        'DECISION',
        'The strongest recent-weighted historical candidate adds a current EMA8 slope gate to both setups:',
        '  Current three-bar EMA8 slope >= 40 degrees in the trade direction.',
        'For EMA8-source signals, additionally require Wilder RSI(28) >= 60 long or <= 40 short.',
        'The EMA24-source leg uses no RSI filter.',
        'All current baseline conditions remain, including the EMA8 current gap >=11 ticks and',
        'EMA24 current three-bar slope >=30 degrees plus its average-slope requirement.',
        'Both legs use the current 06:45 inclusive to 14:00 exclusive chart-time window.',
        'No EMA50, orders, exit changes, first-only restriction, or intraday hindsight selection.','',
        'This is a candidate for forward comparison, not an established cure for poor signals.',
        'The simpler slope-only alternative is almost as strong. RSI is not clearly necessary.','',
        'CALIBRATION AND DAILY COVERAGE',
        'Success: entry at the signal-bar close, +6 ticks before -12 ticks, checking subsequent bars only.',
        'No bar-count timeout. At14:00 an unresolved signal is reported at the last observed session close.',
        'One historical close was flat and is included as a non-target outcome in the success denominator.',
        'Each arrow is evaluated independently; overlapping entries are allowed and are not independent statistical observations.',
        'No P&L, daily tick totals, or forced late-day entry is used in ranking.',
        'The entire November 12 trading session, including November 11 evening context, is excluded from fitting.',
        'Calibration ends '+lock['calibration_last_timestamp']+'.',
        '27 complete usable prior sessions, October 1-November 11. At least one signal on EVERY such day was required.',
        'Minimum sample support: 54 signals. The chosen pair retains 212 signals, 7.85/day, minimum 1/day.',
        'The latest five usable sessions have 3x the weight of each older signal in selection: '+', '.join(lock['recent_days'])+'.',
        'November 5 was excluded: a 06:50-09:30 history gap and a 566-tick malformed bar.',
        'October 29 was excluded for a history gap/malformed bar; October 30 had an incomplete close.',
        'Historical coverage does not guarantee at least one qualifying signal on every future day.','',
        'ALL-SIGNAL SUCCESS COMPARISON',
        'Period | Current | Selected candidate']
    for label,title in [('all_prior_clean','All27 prior clean days'),('latest_five_clean','Recent five usable days')]:
        lines.append(title+' | '+metric(summary['current',label])+' | '+metric(summary['recalibrated',label]))
    lines += ['Rolling prior-only selection over 15 days | '+metric(summary['current','rolling_prior_only'])+' | '+metric(summary['rolling_recalibration','rolling_prior_only']),
        'November 12 export through09:07:52 only | '+metric(holdout['current'])+' | '+metric(holdout['locked_recalibration']),
        '', 'ROLLING CHECK',
        'Start after 12 complete training days. Before each next day, choose thresholds using only earlier-day outcomes.',
        'The resulting 15 evaluation days all retained signals; minimum 2/day, average 7.73/day.',
        'The +3.71 percentage-point aggregate improvement is modest; first-daily-signal results did not improve:',
        '  Current 13/15 first signals won (86.67%); rolling recalibration 12/15 (80.00%).',
        'For the fixed selected pair, 26/27 historical first signals won; that 96.30% is a fitted result, not a forward estimate.',
        'The prior data and filter families have been examined repeatedly, so this rolling check is not a pristine new sample.','',
        'WHAT THE FILTERS CONTRIBUTE',
        'Profile | All prior clean days | Recent five days']
    for profile in profiles:
        a=next(r for r in ablations if r['profile']==profile and r['period']=='all_prior_clean')
        b=next(r for r in ablations if r['profile']==profile and r['period']=='latest_five_clean')
        lines.append(profile+' | '+metric(a)+' | '+metric(b))
    ci=json.loads((OUT/'bootstrap.json').read_text())
    lines += ['',
        'The slope-only rule gives 81.08% overall and 76.19% recently, with 1+ signal every historical day.',
        'The selected RSI addition gives 81.60% overall but 75.41% recently.',
        'Its weighted objective barely exceeds slope-only; weight sensitivity 1x/2x/3x/5x changes the RSI details.',
        'Current EMA8 slope >=40 survives across all those weighting choices for the EMA8 leg.',
        'A paired day-bootstrap 95% interval for the fitted success-rate improvement is',
        f'  {ci[0]:+.2f} to {ci[1]:+.2f} percentage points; it includes no improvement.',
        'Thus RSI adds little evidence beyond the current-slope gate.','',
        'NOVEMBER12 CHECK - NOT USED TO PICK THE RULES',
        'The locked pair retains 9 of 15 original arrows: 6 wins and 3 failures, versus 8 wins and 7 failures.',
        'It removes 4 failures and 2 winners. It does not remove every bad signal.',
        'The current first signal at 07:09:58 fails and is removed, but the new first at 07:11:58 ALSO fails.',
        'The 09:08 export is a partial trading day, so no full-November 12 rate is claimed.',
        'Unfinished outcomes at an export cutoff would be PENDING_AT_EXPORT, never treated as market close.',
        'The user had already reported a bad day; this excluded-day replay is not prospective live evidence.',
        'No thresholds were retuned after inspecting these excluded-day results.','',
        'RECOMMENDATION',
        'The defensible next candidate is to require current directional EMA8 three-bar slope  >=40 degrees',
        'on both legs. Treat RSI(28) 60/40 as an optional comparison rather than a proven improvement.',
        'This raises average historical signal quality while maintaining the requested daily coverage.',
        'If only the first signal will actually be traded, the rolling results do not justify claiming a better first-trade rate.',
        'The existing indicator/diagnostic have not been edited by this study. This JSON is a research specification,',
        'not an input preset that the current indicator can import.','',
        'REPRODUCTION',
        'python3 tools/recalibrate_selective824.py --dataset /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-11-12_090802.csv',
        'python3 tools/recalibrate_selective824.py --dataset /mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-11-12_090802.csv --stage holdout',
        'python3 tools/check_selective824_recalibration.py',
        'python3 tools/summarize_selective824_recalibration.py',
        'python3 -m unittest discover -s tests -p test_selective824_recalibration.py',
        '', 'FILES',str(OUT),
        'selection_lock.json: selected rules, source/data hashes, cutoff and weights.',
        'summary.csv / daily.csv / prior_events.csv: independent-signal and daily results.',
        'walkforward_choices.csv: exact pair chosen before each evaluation day.',
        'weight_sensitivity.csv / ablations.csv / bootstrap.json: stability and filter contributions.',
        'holdout_summary.csv / holdout_signals.csv: excluded November 12 check.',
        'verification.json: 77,732 compiled C# comparisons, zero mismatches; independent Wilder RSI agreement.',
        '13 focused unit tests cover chronology, daily coverage, weighting, RSI symmetry and outcome rules.']
    report='\n'.join(lines)+'\n'
    (OUT/'report.txt').write_text(report)
    proposed=dict(status='research_candidate_not_applied',base_indicator='RangeBarEMA824SelectiveBounce',
        common=dict(start_time=645,end_time_exclusive=1400,current_directional_ema8_three_bar_slope_minimum=40),
        preferred_simple_candidate=dict(extra_rsi_filter=False),
        weighted_search_winner=dict(ema8_rsi_period=28,ema8_rsi_long_minimum=60,ema8_rsi_short_maximum=40,ema24_rsi_filter=False),
        baseline_conditions_retained=True,success_target_ticks=6,failure_distance_ticks=12,
        historical_daily_coverage='27/27 complete clean prior days, minimum 1/day; not a guarantee',
        calibration_excludes_session='2026-11-12',recent_days=lock['recent_days'],recent_signal_weight=lock['recent_weight'])
    (OUT/'proposed_rules.json').write_text(json.dumps(proposed,indent=2)+'\n')
    doc=ROOT/'docs/selective824_recalibration_2026_11_12.md'
    doc.write_text('# Selective 8–24 recalibration, November 12, 2026\n\n'
        'Full [research report](../analysis_output/selective824_recalibration_2026_11_12/report.txt), '
        '[locked selection](../analysis_output/selective824_recalibration_2026_11_12/selection_lock.json), '
        '[daily results](../analysis_output/selective824_recalibration_2026_11_12/daily.csv), and '
        '[proposed rules](../analysis_output/selective824_recalibration_2026_11_12/proposed_rules.json).\n\n'
        'The report compares the original indicator with a recent-weighted candidate, maintaining at least '
        'one signal on every clean historical day and excluding the entire November 12 session from calibration. '
        'Current directional EMA8 slope is the main improvement; the RSI contribution is small. '
        'Production source files and frozen daily-validation rules are unchanged.\n')
    desktop=Path('/mnt/c/Users/Mark/Desktop')
    (desktop/'RangeBar-8-24 Selective Bounce - Recalibration 2026-11-12.txt').write_bytes(report.replace('\n','\r\n').encode())
    print(doc);print(desktop/'RangeBar-8-24 Selective Bounce - Recalibration 2026-11-12.txt')


if __name__=='__main__':main()
