#!/usr/bin/env python3
"""Focused current EMA8/EMA24 separation study; all other entry gates fixed."""
import argparse
import hashlib
import itertools
import json
import random
from collections import Counter
from dataclasses import asdict,dataclass
from pathlib import Path

import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score,rate_bootstrap


@dataclass(frozen=True)
class GapRule:
    minimum: float = 4
    maximum_exclusive: object = None


def matches(f,p):
    return f['gap']>=max(3,p.minimum) and (p.maximum_exclusive is None or f['gap']<p.maximum_exclusive)


def select(fs,p):return [f for f in fs if matches(f,p)]


def rank(items,minimum):
    valid=[(p,s) for p,s in items if s['signals']>=minimum and s['active_days']>=8]
    return sorted(valid,key=lambda x:(x[1]['success_rate'],x[1]['wilson_low'],
                                      x[0].maximum_exclusive is None),reverse=True)


def percentile(v,q):
    v=sorted(v)
    if not v:return None
    at=q*(len(v)-1);i=int(at);j=min(i+1,len(v)-1)
    return v[i]+(v[j]-v[i])*(at-i)


def minimum_intervals(populations,days,repeats=12000):
    counts={t:([(sum(f['session']==d for f in sig),
                 sum(f['session']==d and f['outcome'].reason=='TARGET' for f in sig)) for d in days])
            for t,sig in populations.items()}
    samples={t:[] for t in populations};rng=random.Random(8244)
    for _ in range(repeats):
        ids=[rng.randrange(len(days)) for _ in days];rates={}
        for t,v in counts.items():
            n=sum(v[i][0] for i in ids)
            rates[t]=100*sum(v[i][1] for i in ids)/n if n else None
        for t in rates:
            if rates[t] is not None:samples[t].append(rates[t]-rates[4])
    comparisons=len(populations)-1
    result={}
    for t,v in samples.items():
        q=.05/(2*comparisons)
        result[t]=dict(difference_pp_95=[percentile(v,.025),percentile(v,.975)],
                       adjusted_difference_pp=[percentile(v,q),percentile(v,1-q)],
                       valid_resamples=len(v),zero_denominator_resamples=repeats-len(v))
    return result


def run(args):
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    old=json.loads((args.experiment/'manifest.json').read_text())
    proof=json.loads((args.verification/'verification.json').read_text())
    path=Path(old['dataset']);source=Path(__file__).resolve().parents[1]/'RangeEMA8Bounce.cs'
    assert hashlib.sha256(path.read_bytes()).hexdigest()==old['sha256']==proof['dataset_sha256']
    assert hashlib.sha256(source.read_bytes()).hexdigest()==proof['indicator_sha256']
    rows=engine.read_data(path);groups,audit=engine.classify_sessions(rows)
    days=old['eligible_sessions'];parts=old['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    fs=engine.make_features(rows,groups,set(days))
    universe=[f for f in fs if engine.matches(f,engine.Rule(pattern='any',baseline=True,gap=3))]
    baseline=select(universe,GapRule())
    assert len(baseline)==1531 and sum(f['outcome'].reason=='TARGET' for f in baseline)==1114
    thresholds=(3,3.5,4,4.5,5,5.5,6,7,8,9,10,11,12,13,14,15,16,17,18,24)
    rules=[GapRule(t) for t in thresholds]
    band_edges=(3,4,5,6,8,10,12,16,24)
    rules+= [GapRule(lo,hi) for lo,hi in itertools.combinations(band_edges,2)]
    train=[f for f in universe if f['session'] in parts['development']]
    development=[(p,score(select(train,p),parts['development'])) for p in rules]
    base_dev=score(select(train,GapRule()),parts['development'])
    names={'baseline':GapRule()}
    for name,minimum in (('percentage_selective',60),('percentage_moderate',120),
                         ('retain_frequency',base_dev['signals'])):
        candidates=rank(development,minimum)
        if candidates:names[name]=candidates[0][0]
    viable=[(p,s) for p,s in development if s['active_days']>=8 and s['success_rate']>=base_dev['success_rate']]
    names['expand_frequency']=max(viable,key=lambda x:(x[1]['signals'],x[1]['success_rate']))[0]
    val=[f for f in universe if f['session'] in parts['validation']]
    val_scores={n:score(select(val,p),parts['validation']) for n,p in names.items()}
    eligible=[n for n in names if val_scores[n]['signals']>=20 and val_scores[n]['active_days']>=3]
    chosen=max(eligible,key=lambda n:(val_scores[n]['success_rate'],val_scores[n]['wilson_low'],
                                     names[n].maximum_exclusive is None)) if eligible else 'baseline'
    names['selected_candidate']=names[chosen]
    lock=dict(selected=chosen,rules={n:asdict(p) for n,p in names.items()},validation_scores=val_scores,
              policy='Maximize development percentage with 60/120 signals or retained baseline count across eight days; validation percentage with 20 signals across three days. No later retuning.')
    (out/'selection_lock.json').write_text(json.dumps(lock,indent=2)+'\n')
    print('Gap≥3 universe',len(universe),'baseline',len(baseline),'rules',len(rules),'locked choice',chosen,flush=True)
    minimums=[];summary=[];daily=[];bins=[];uncertainty={};profile_ci={}
    for part,period in parts.items():
        current=[f for f in universe if f['session'] in period]
        pops={t:select(current,GapRule(t)) for t in thresholds}
        uncertainty[part]=minimum_intervals(pops,period,args.bootstrap)
        base=score(pops[4],period)
        for t,sig in pops.items():
            s=score(sig,period);ci=uncertainty[part][t]
            minimums.append(dict(period=part,minimum_gap_ticks=t,minimum_gap_points=t*.25,**s,
                change_from_baseline_pp=100*(s['success_rate']-base['success_rate']) if sig else None,
                low_difference_pp=ci['difference_pp_95'][0],high_difference_pp=ci['difference_pp_95'][1],
                adjusted_low_pp=ci['adjusted_difference_pp'][0],adjusted_high_pp=ci['adjusted_difference_pp'][1]))
        for name,p in names.items():
            sig=select(current,p)
            summary.append(dict(profile=name,period=part,**asdict(p),**score(sig,period)))
            if part in ('all_clean','test'):
                profile_ci.setdefault(name,{})[part]=rate_bootstrap(pops[4],sig,period) if sig else None
        for lo,hi in list(zip(band_edges,band_edges[1:]))+[(24,None)]:
            sig=select(current,GapRule(lo,hi))
            bins.append(dict(period=part,lower_inclusive=lo,upper_exclusive=hi,**score(sig,period)))
        print('Scored',part,flush=True)
    for t in thresholds:
        for day in days:daily.append(dict(minimum_gap_ticks=t,session=day,
            **score([f for f in select(universe,GapRule(t)) if f['session']==day],[day])))
    ledger=[]
    for f in universe:
        o=f['outcome'];ledger.append(dict(session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],
            reference_entry=f['entry'],gap_ticks=f['gap'],gap_points=f['gap']*.25,
            current_baseline=f['gap']>=4,classification=o.reason,
            classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar']))
    manifest=dict(dataset=str(path),dataset_sha256=old['sha256'],indicator_sha256=proof['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        entry_window='06:30–14:00 chart timestamps assumed Pacific local time',
        gap_definition='Absolute EMA8-EMA24 separation at completed signal close, in 0.25-point ticks; direction order preserved.',
        half_bar_floor_ticks=3,baseline_fixed_minimum_ticks=4,thresholds=thresholds,
        objective='Signal success percentage and opportunity frequency; independent +6/-12 tick classification; no P&L ranking.',
        other_conditions='All current loosened EMA8 gates retained, including recent best slope39 on each EMA, actual contact, depth and fresh extreme; no prior pattern/minimum tail/50 EMA.',
        universe=len(universe),partitions=parts,selection=lock,bootstrap_repeats=args.bootstrap,
        minimum_gap_uncertainty=uncertainty,profile_uncertainty_pp=profile_ci,
        data_reuse='Same previously examined 27 clean sessions; chronological checks are not a fresh holdout.',
        limitations=['Gap thresholds and bands can overfit; day-bootstrap intervals are exploratory.',
                     f'Minimum-threshold adjusted intervals cover the {len(thresholds)-1} alternatives, not the band search or prior research.',
                     'Unresolved-at-close cases remain in primary denominator.',
                     'No actual profit-taking/position management modeled; no indicator changes.'])
    engine.write_csv(out/'minimum_gaps.csv',minimums);engine.write_csv(out/'summary.csv',summary)
    engine.write_csv(out/'distance_bands.csv',bins);engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'signals.csv',ledger)
    engine.write_csv(out/'development_scan.csv',[dict(**asdict(p),**s) for p,s in development])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    make_report(out,manifest,minimums,summary,bins)
    print((out/'report.md').read_text())


def rate(s):return f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'


def make_report(out,m,minimums,summary,bins):
    lines=['# Current EMA8 bounce: EMA8/EMA24 separation study','',
        '**Only separation varies. No profit/cost ranking; current indicator remains unchanged.**','',
        '- Current broadened EMA8 baseline: 1,114/1,531 = 72.76%, 56.70 signals/day.',
        '- Full 06:30–14:00 Pacific/chart-time window, same 27 clean MESZ26 sessions.',
        '- Fixed +6-tick success / −12-tick failure classification, independent overlapping signals.',
        '- Current absolute EMA8/EMA24 distance at signal close, not a historical average.',
        '- Preserve the separate half-range floor: three ticks on the six-tick bars. Lower fixed inputs cannot bypass that floor.',
        '- All other current slope, actual-touch, penetration, candle and fresh-extreme requirements unchanged.','',
        '| Minimum gap, ticks | Price points | Successes/signals | Success % | Signals/day | Later six-day % |',
        '|---|---:|---:|---:|---:|---:|']
    for threshold in m['thresholds']:
        a=next(s for s in minimums if s['period']=='all_clean' and s['minimum_gap_ticks']==threshold)
        t=next(s for s in minimums if s['period']=='test' and s['minimum_gap_ticks']==threshold)
        lines.append(f"| {threshold} | {threshold*.25:.3f} | {a['successes']}/{a['signals']} | {rate(a)} | {a['signals_per_day']:.2f} | {rate(t)} |")
    lines+=['','## Non-overlapping distance bands','',
        'Descriptive bins can reveal whether progressively wider separation always helps. Upper bounds are exclusive.','',
        '| Gap band, ticks | Successes/signals | Success % | Signals/day |',
        '|---|---:|---:|---:|']
    for s in bins:
        if s['period']=='all_clean':
            label=f"{s['lower_inclusive']} to <{s['upper_exclusive']}" if s['upper_exclusive'] else f"≥{s['lower_inclusive']}"
            lines.append(f"| {label} | {s['successes']}/{s['signals']} | {rate(s)} | {s['signals_per_day']:.2f} |")
    lines+=['','## Development-selected profiles','',
        f"Evaluated {len(m['thresholds'])} minimum thresholds and 36 bounded ranges on development data only. "+
        'Profiles prioritize percentage with evidence minimums, preserve baseline frequency, or seek more opportunities '+
        'without a lower development percentage. Choose a locked shortlist on validation, then score later days.',
        f"Validation selection: **{m['selection']['selected']}**. Exact rules below are minimum inclusive / maximum exclusive.",
        '**Dates were examined in earlier research. These chronological checks are not a fresh holdout.**','',
        '| Period | Profile | Gap rule | Successes/signals | Success % | Signals/day |',
        '|---|---|---|---:|---:|---:|']
    for part in ('development','validation','test','all_clean'):
        for s in summary:
            if s['period']==part:
                gap=f"≥{s['minimum']}" if s['maximum_exclusive'] is None else f"{s['minimum']} to <{s['maximum_exclusive']}"
                lines.append(f"| {part} | {s['profile']} | {gap} | {s['successes']}/{s['signals']} | {rate(s)} | {s['signals_per_day']:.2f} |")
    lines+=['','## Uncertainty','',
        'Paired day-bootstrap intervals account approximately for clustering and overlap. Minimum-threshold CSV '+
        f"contains pointwise 95% and Bonferroni-adjusted intervals for {len(m['thresholds'])-1} nonbaseline thresholds. These do not "+
        'adjust for all prior research or the bounded-range search.',
        'Selected-profile percentage differences versus current baseline:']
    for part in ('all_clean','test'):
        ci=m['profile_uncertainty_pp']['selected_candidate'][part]
        if ci:lines.append(f"- {part}: {ci[0]:+.2f} to {ci[1]:+.2f} percentage points.")
    lines+=['','Higher sample percentages and smaller subsets are not proof of a repeatable improvement. '+
        'Fresh sessions are needed before implementation. Unresolved outcomes at close remain separate '+
        'and stay in the percentage denominator. No indicator or stop/exit settings changed.','',
        '## Reproduce','', '```bash',f'python3 tools/study_ema8_separation.py --output {out}','```']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--verification',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_separation_2026_11_11'))
    p.add_argument('--bootstrap',type=int,default=12000)
    run(p.parse_args())
