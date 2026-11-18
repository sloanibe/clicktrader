#!/usr/bin/env python3
"""Combine current 8/24 EMA baseline opportunities, deduplicating shared bars."""
import argparse
import csv
import hashlib
import json
import random
import statistics
from collections import Counter
from pathlib import Path

from optimize_ema8_bounce import write_csv


def read_baseline(folder):
    manifest=json.loads((folder/'manifest.json').read_text())
    with (folder/'signals.csv').open() as f:
        records=[r for r in csv.DictReader(f) if r['rule']=='baseline']
    mapped={}
    for r in records:
        key=(int(r['bar']),int(r['direction']))
        if key in mapped:raise ValueError('Duplicate baseline identity: '+str(key))
        minute=int(r['time'][11:13])*60+int(r['time'][14:16])
        assert 390<=minute<840
        mapped[key]={k:r[k] for k in ('session','time','bar','direction','reference_entry',
                                     'classification','classified_at','classified_bar')}
    return manifest,mapped


def stats(records,days):
    records=list(records)
    wins=sum(r['classification']=='TARGET' for r in records)
    losses=sum(r['classification'] in ('STOP','STOP_GAP','AMBIGUOUS_STOP_FIRST') for r in records)
    n=len(records);counts=Counter(r['session'] for r in records)
    rates=[]
    for day in days:
        subset=[r for r in records if r['session']==day]
        if subset:rates.append(sum(r['classification']=='TARGET' for r in subset)/len(subset))
    return dict(signals=n,successes=wins,failures=losses,unresolved=n-wins-losses,
                days=len(days),signals_per_day=n/len(days),successes_per_day=wins/len(days),
                failures_per_day=losses/len(days),success_rate=wins/n if n else None,
                resolved_success_rate=wins/(wins+losses) if wins+losses else None,
                median_signals_per_day=statistics.median(counts[d] for d in days),
                min_signals_per_day=min(counts[d] for d in days),
                max_signals_per_day=max(counts[d] for d in days),
                mean_daily_success_rate=statistics.mean(rates) if rates else None)


def bootstrap(records,days,repeats=4000):
    n=Counter(r['session'] for r in records)
    w=Counter(r['session'] for r in records if r['classification']=='TARGET')
    rng=random.Random(824);values=[]
    for _ in range(repeats):
        sample=[rng.choice(days) for _ in days]
        denominator=sum(n[d] for d in sample)
        if denominator:values.append(sum(w[d] for d in sample)/denominator)
    values.sort()
    return [values[int(.025*len(values))],values[int(.975*len(values))]]


def run(args):
    m8,e8=read_baseline(args.ema8);m24,e24=read_baseline(args.ema24)
    assert m8['dataset_sha256']==m24['dataset_sha256']
    assert m8['partitions']==m24['partitions']
    assert m8['entry_end']=='14:00'
    days=m8['partitions']['all_clean']
    assert m24['eligible_sessions']==days
    common=set(e8)&set(e24)
    for key in common:
        assert e8[key]==e24[key],('Shared signal entry/outcome mismatch',key)
    by_bar={}
    for bar,d in set(e8)|set(e24):
        if bar in by_bar:assert by_bar[bar]==d
        by_bar[bar]=d
    combined={**e8,**e24}
    combined=dict(sorted(combined.items(),key=lambda item:int(item[1]['bar'])))
    populations={'ema8':list(e8.values()),'ema24':list(e24.values()),
                 'both_same_bar':[e8[k] for k in sorted(common)],
                 'combined_unique':list(combined.values())}
    summary=[];daily=[];periods=[];directions=[]
    for name,records in populations.items():
        summary.append(dict(group=name,**stats(records,days)))
        for day in days:daily.append(dict(group=name,session=day,**stats([r for r in records if r['session']==day],[day])))
        for part,period in m8['partitions'].items():
            periods.append(dict(group=name,period=part,**stats([r for r in records if r['session'] in period],period)))
        for d in ('1','-1'):
            directions.append(dict(group=name,direction='long' if d=='1' else 'short',
                                   **stats([r for r in records if r['direction']==d],days)))
    ci=bootstrap(populations['combined_unique'],days)
    records=[]
    for key,r in combined.items():
        sources='8+24' if key in common else '8' if key in e8 else '24'
        records.append(dict(indicators=sources,**r))
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    write_csv(out/'summary.csv',summary);write_csv(out/'daily.csv',daily)
    write_csv(out/'periods.csv',periods);write_csv(out/'directions.csv',directions)
    write_csv(out/'signals.csv',records)
    manifest=dict(dataset_sha256=m8['dataset_sha256'],ema8=str(args.ema8),ema24=str(args.ema24),
        source_files_sha256={str(p):hashlib.sha256(p.read_bytes()).hexdigest()
                            for folder in (args.ema8,args.ema24) for p in (folder/'manifest.json',folder/'signals.csv')},
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        days=days,entry_window='06:30 inclusive to 14:00 exclusive; chart timestamps assumed Pacific local time',
        criteria='Current baseline rules, never optimized candidate rules. Only EMA8/EMA24.',
        success='From close-reference entry, +6 ticks before -12 ticks; unresolved at session close separate.',
        denominator='All independent signals including unresolved; combined deduplicates bar ID and direction.',
        overlap=len(common),combined_count=len(combined),combined_success_rate_day_bootstrap_95=ci,
        notes=['Overlapping signals in time remain independent opportunities; no position-occupancy model.',
               'Same-bar same-direction entries from both indicators count once in combined population.',
               'Full 27-day previously examined sample; no fresh out-of-sample performance claim.',
               'Same incomplete/corrupt-session exclusions and no matching MESZ26 tick replay.',
               'Statistics describe entry classifications, not actual strategy profitability.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    s={r['group']:r for r in summary};u=s['combined_unique']
    report=['# Combined current EMA8 and EMA24 signal opportunities','',
        '**Current rules only; 06:30–14:00 Pacific/chart time; 27 clean MESZ26 sessions.**','',
        '| Signal family | Opportunities | Average/day | Successes | Failures | Unresolved | Success % |',
        '|---|---:|---:|---:|---:|---:|---:|']
    for name in ('ema8','ema24','both_same_bar','combined_unique'):
        r=s[name];rate=f"{100*r['success_rate']:.2f}" if r['success_rate'] is not None else 'n/a'
        report.append(f"| {name} | {r['signals']} | {r['signals_per_day']:.2f} | {r['successes']} | {r['failures']} | {r['unresolved']} | {rate} |")
    report+=['',f"Raw indicator markers: {len(e8)+len(e24)}. Shared same-bar signals: {len(common)}. Unique combined opportunities: {len(combined)}.",
        f"Combined median opportunities/day: {u['median_signals_per_day']:.1f}; range {u['min_signals_per_day']}–{u['max_signals_per_day']}.",
        f"Average combined successes/day: {u['successes_per_day']:.2f}; failures/day: {u['failures_per_day']:.2f}.",
        f"Combined signal-weighted success: {100*u['success_rate']:.2f}%; excluding unresolved: {100*u['resolved_success_rate']:.2f}%.",
        f"Mean of daily success percentages (equal weight per day): {100*u['mean_daily_success_rate']:.2f}%.",
        f"Day-bootstrap descriptive 95% interval for combined success: {100*ci[0]:.2f}–{100*ci[1]:.2f}%.",'',
        '## Chronological comparison','',
        '| Period | Days | Unique opportunities | Average/day | Success % |',
        '|---|---:|---:|---:|---:|']
    for r in periods:
        if r['group']=='combined_unique' and r['period']!='all_clean':
            report.append(f"| {r['period']} | {r['days']} | {r['signals']} | {r['signals_per_day']:.2f} | {100*r['success_rate']:.2f} |")
    report+=['','Independent entry opportunities are not a count of trades that can all be held under the actual position-management strategy. '+
        'No artificial target-based position lock or net-profit ranking is used. '+
        'Same-second bars are retained by bar ID; only identical bar-and-direction signals are deduplicated.',
        'Success is +1 range before −2 ranges after the signal close, not an assumed profit-taking exit. '+
        'Session-close unresolved cases stay in the primary denominator. Price inputs use six-tick/1.5-point bars.',
        'The current 24 EMA baseline was reconstructed and C#-verified because the diagnostic flag uses older rules. '+
        'The data has been used in earlier research; the bootstrap is descriptive, not a guarantee for future sessions.',
        '', '## Reproduce','', '```bash',
        f'python3 tools/summarize_combined_ema_bounces.py --output {out}', '```']
    (out/'report.md').write_text('\n'.join(report)+'\n')
    print((out/'report.md').read_text())


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--ema8',type=Path,default=Path('analysis_output/ema8_signal_quality_full_day_2026_11_11'))
    p.add_argument('--ema24',type=Path,default=Path('analysis_output/ema24_signal_quality_full_day_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/combined_current_ema_bounces_2026_11_11'))
    run(p.parse_args())
