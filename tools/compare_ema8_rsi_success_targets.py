#!/usr/bin/env python3
"""Raise the EMA8 success target with previously selected RSI settings frozen."""
import argparse
import csv
import hashlib
import json
from collections import Counter
from pathlib import Path

import optimize_ema8_bounce as engine
from compare_ema8_failure_distances import classify
from optimize_ema8_signal_quality import score,rate_bootstrap
from study_ema8_rsi import RSIRule,populate_rsi_features,select,wilder_rsi


def run(args):
    if args.target_ticks<=6:raise ValueError('This comparison requires a target greater than six ticks')
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    original=json.loads((args.experiment/'manifest.json').read_text())
    rsi_study=json.loads((args.rsi_experiment/'manifest.json').read_text())
    lock=json.loads((args.rsi_experiment/'selection_lock.json').read_text())
    proof=json.loads((args.verification/'verification.json').read_text())
    data=Path(original['dataset']);source=Path(__file__).resolve().parents[1]/'RangeEMA8Bounce.cs'
    assert hashlib.sha256(data.read_bytes()).hexdigest()==original['sha256']==rsi_study['dataset_sha256']
    assert hashlib.sha256(source.read_bytes()).hexdigest()==proof['indicator_sha256']==rsi_study['indicator_sha256']
    rows=engine.read_data(data);groups,audit=engine.classify_sessions(rows)
    days=original['eligible_sessions'];parts=original['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    fs=engine.make_features(rows,groups,set(days))
    fs=[f for f in fs if engine.matches(f,engine.Rule(pattern='any',baseline=True))]
    rules={name:RSIRule(**lock['rules'][key]) for name,key in
           (('no_RSI','baseline'),('RSI28_previous_winner','selected_candidate'),('RSI7_previous_moderate','percentage_moderate'))}
    assert rules['RSI28_previous_winner'].length==28 and rules['RSI7_previous_moderate'].length==7
    closes=[r['c'] for r in rows]
    populate_rsi_features(fs,rows,{n:wilder_rsi(closes,n) for n in (7,28)})
    with (args.rsi_experiment/'signals.csv').open() as f:cached=list(csv.DictReader(f))
    names_to_old={'no_RSI':'baseline','RSI28_previous_winner':'selected_candidate','RSI7_previous_moderate':'percentage_moderate'}
    entries={name:select(fs,p) for name,p in rules.items()}
    for name,sig in entries.items():
        old_ids={(int(r['bar']),int(r['direction'])) for r in cached if r['profile']==names_to_old[name]}
        assert {(f['bar'],f['d']) for f in sig}==old_ids
    assert tuple(len(entries[n]) for n in rules)==(1531,150,386)
    populations={};ledger=[];summary=[];daily=[];transitions=[];uncertainty={}
    for name,sig in entries.items():
        for target in (6,args.target_ticks):
            new=[]
            for f in sig:
                last=groups[f['session']][-1]
                o=classify(rows,f['i'],f['d'],last,12,target_ticks=target)
                if target==6:assert (o.reason,o.exit_index)==(f['outcome'].reason,f['outcome'].exit_index)
                new.append({**f,'outcome':o})
                ledger.append(dict(profile=name,target_ticks=target,failure_ticks=12,
                    session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],reference_entry=f['entry'],
                    classification=o.reason,classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                    session_close_distance_ticks=f['d']*(rows[last]['c']-f['entry'])/.25 if o.reason=='SESSION_CLOSE' else ''))
            populations[(name,target)]=new
            for part,period in parts.items():
                subset=[f for f in new if f['session'] in period]
                summary.append(dict(profile=name,target_ticks=target,target_range_bars=target/6,
                    target_points=target*.25,failure_ticks=12,period=part,**score(subset,period)))
            for day in days:daily.append(dict(profile=name,target_ticks=target,session=day,
                **score([f for f in new if f['session']==day],[day])))
        small=populations[(name,6)];large=populations[(name,args.target_ticks)]
        assert {f['bar'] for f in small if f['outcome'].reason=='TARGET'} >= {f['bar'] for f in large if f['outcome'].reason=='TARGET'}
        for part,period in parts.items():
            counts=Counter()
            for a,b in zip(small,large):
                assert a['bar']==b['bar']
                if a['session'] in period:counts[(a['outcome'].reason,b['outcome'].reason)]+=1
            for (a,b),count in counts.items():transitions.append(dict(profile=name,period=part,target6_result=a,new_target_result=b,signals=count))
        uncertainty[name]={}
        for part in ('all_clean','test'):
            period=parts[part]
            a=[f for f in small if f['session'] in period];b=[f for f in large if f['session'] in period]
            control=[f for f in populations[('no_RSI',args.target_ticks)] if f['session'] in period]
            uncertainty[name][part]=dict(new_minus_original_target_pp=rate_bootstrap(a,b,period),
                new_target_RSI_minus_no_RSI_pp=rate_bootstrap(control,b,period))
    manifest=dict(dataset=str(data),dataset_sha256=original['sha256'],indicator_sha256=proof['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        original_rsi_study=str(args.rsi_experiment),frozen_rules={n:vars(p) for n,p in rules.items()},
        selection='Original EMA8 RSI28 validation winner, frozen before changing outcome target. RSI7 is secondary comparator, not reoptimized.',
        target_ticks=[6,args.target_ticks],failure_ticks=12,tick_size=.25,range_bar_ticks=6,
        entry_window='06:30–14:00 chart timestamps assumed Pacific local time',partitions=parts,
        units='Twelve ticks are two six-tick range bars and three MES price points; not twelve full range bars.',
        classification_end='14:00 session close; no earlier bar/time horizon; unresolved separate and in denominator.',
        fixed_entries_per_profile={n:len(s) for n,s in entries.items()},uncertainty=uncertainty,
        notes=['No RSI or entry-criteria refitting for the new target.',
               'Independent overlapping entries; opportunities/day unchanged when classification barriers change.',
               'Classification targets do not cap profits in the user actual exit strategy.',
               'Same reused 27 clean sessions and exclusions; no new untouched holdout.',
               'Day-bootstrap intervals are exploratory and do not correct for earlier model selection.',
               'No indicator or trading-exit code changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    engine.write_csv(out/'summary.csv',summary);engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'signals.csv',ledger);engine.write_csv(out/'transitions.csv',transitions)
    report(out,manifest,summary,transitions)
    print((out/'report.md').read_text())


def report(out,m,summary,transitions):
    target=m['target_ticks'][1]
    lines=['# EMA8 with frozen RSI confirmation: larger success target','',
        f"**Success target raised from 6 to {target} ticks; failure stays at 12 ticks. RSI settings and entries are frozen.**",'',
        '- Current loosened EMA8 with four-tick EMA gap, no preceding pattern/minimum tail, no EMA50 criterion.',
        '- Full 06:30–14:00 Pacific/chart-time window; same 27 clean MESZ26 sessions.',
        '- Twelve ticks = two six-tick range bars = three MES price points.',
        '- RSI28 is the original validation-selected EMA8 winner; RSI7 is the prior practical comparator.',
        '- Independent signals; unresolved at session close are separate and remain in the denominator.',
        '- Barriers classify entry quality rather than modeling actual profit-taking or position occupancy.','',
        '| Profile | Target ticks | Successes/signals | Failures | Unresolved | Success % | Opportunities/day | Later six-day % |',
        '|---|---:|---:|---:|---:|---:|---:|---:|']
    for name in m['frozen_rules']:
        for t in m['target_ticks']:
            a=next(s for s in summary if s['profile']==name and s['target_ticks']==t and s['period']=='all_clean')
            later=next(s for s in summary if s['profile']==name and s['target_ticks']==t and s['period']=='test')
            lines.append(f"| {name} | {t} | {a['successes']}/{a['signals']} | {a['failures']} | {a['unresolved']} | {100*a['success_rate']:.2f} | {a['signals_per_day']:.2f} | {100*later['success_rate']:.2f} |")
    lines+=['','## Original RSI28 successes that continue to the new target','']
    old=next(s for s in summary if s['profile']=='RSI28_previous_winner' and s['target_ticks']==6 and s['period']=='all_clean')
    new=next(s for s in summary if s['profile']=='RSI28_previous_winner' and s['target_ticks']==target and s['period']=='all_clean')
    lines.append(f"Of the {old['successes']} originally successful six-tick RSI28 signals, {new['successes']} "+
                 f"also reach {target} ticks before the unchanged twelve-tick failure barrier ({100*new['successes']/old['successes']:.2f}%).")
    for r in transitions:
        if r['profile']=='RSI28_previous_winner' and r['period']=='all_clean' and r['target6_result']=='TARGET':
            lines.append(f"- Six-tick success → {r['new_target_result']} under the larger target: {r['signals']}.")
    lines+=['','## Frozen RSI settings','', '```json',json.dumps(m['frozen_rules'],indent=2),'```','',
        'RSI28: long RSI higher than three bars ago and above its three-bar RSI SMA; reverse shorts. '+
        'No extra 50/60/70 level threshold. RSI7: long RSI≥60 and above its three-bar RSI SMA; short '+
        'RSI≤40 and below that SMA. No parameters were refitted for the larger target.','',
        '## Chronological RSI28 comparison','',
        '| Period | Target ticks | Successes/signals | Failures | Unresolved | Success % |',
        '|---|---:|---:|---:|---:|---:|']
    for period in ('development','validation','test'):
        for t in m['target_ticks']:
            a=next(s for s in summary if s['profile']=='RSI28_previous_winner' and s['target_ticks']==t and s['period']==period)
            lines.append(f"| {period} | {t} | {a['successes']}/{a['signals']} | {a['failures']} | {a['unresolved']} | {100*a['success_rate']:.2f} |")
    lines+=['','Same previously examined dates: later chronological checks are not a fresh holdout. '+
        'A setting selected for six-tick success need not be optimal for twelve-tick success; this '+
        'experiment answers the frozen-setting comparison only. No indicator settings changed.','',
        '## Reproduce','', '```bash',f'python3 tools/compare_ema8_rsi_success_targets.py --target-ticks {target} --output {out}','```']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--verification',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    p.add_argument('--rsi-experiment',type=Path,default=Path('analysis_output/ema8_rsi_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_rsi_target12_2026_11_11'))
    p.add_argument('--target-ticks',type=int,default=12)
    run(p.parse_args())
