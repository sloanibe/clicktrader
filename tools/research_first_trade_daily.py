#!/usr/bin/env python3
"""Reusable parameter study on an updated export; never changes frozen rules."""
import csv
import hashlib
import json
import math
from dataclasses import asdict
from pathlib import Path

import study_first_daily_ema_bounce as original
import study_ema8_rsi as rsi
import study_ema8_stochastic as stoch
import study_ema8_adx as adx
from optimize_ema8_bounce import write_csv


def research(rows,groups,days,events,out):
    out.mkdir(parents=True,exist_ok=True)
    if len(days) < 21:
        message = f'SKIPPED: parameter research needs at least21 complete clean sessions; export provides {len(days)}. Frozen daily validation is unaffected.'
        (out/'status.txt').write_text(message+'\n')
        return message
    parts = dict(development=days[:-11],validation=days[-11:-6],later_check=days[-6:],all_clean=days)
    c,h,l = ([r[key] for r in rows] for key in ('c','h','l'))
    rsi.populate_rsi_features(events,rows,{n:rsi.wilder_rsi(c,n) for n in (5,7,28)})
    stoch.populate_features(events,{cfg:stoch.stochastic(h,l,c,*cfg) for cfg in ((14,3,3),(28,1,3))})
    adx.populate_features(events,{n:adx.adx_dmi(h,l,c,n) for n in (9,14)})
    primitives,fa,fb = original.libraries()
    matchers = dict(rsi=rsi.matches,stoch=stoch.matches,adx=adx.matches)
    passes = {name:[matchers[kind](e,p) for e in events] for name,(kind,p) in primitives.items()}
    eligible8 = {name:{e['event_id'] for e in events if original.filter_matches(e,'8',p,passes)} for name,p in fa.items()}
    eligible24 = {name:{e['event_id'] for e in events if original.filter_matches(e,'24',p,passes)} for name,p in fb.items()}
    policies = [original.Policy(a,b,start,end) for a in fa for b in fb for start,end in original.WINDOWS if (a,b) != ('off','off')]
    policies += [original.Policy(a,b,start,end,'both') for a,b in
        (('baseline','baseline'),('RSI7','RSI5'),('RSI28','RSI5'),('Stoch14','Stoch14_transfer')) for start,end in original.WINDOWS]
    first8 = {(name,start,end):original.first_choices(events,ids,start,end,days) for name,ids in eligible8.items() for start,end in original.WINDOWS}
    first24 = {(name,start,end):original.first_choices(events,ids,start,end,days) for name,ids in eligible24.items() for start,end in original.WINDOWS}
    schedules = []
    for p in policies:
        schedules.append(original.first_choices(events,eligible8[p.ema8]&eligible24[p.ema24],p.start,p.end,days)
            if p.mode == 'both' else original.combine_first(first8[p.ema8,p.start,p.end],first24[p.ema24,p.start,p.end]))
    ids = {p:i for i,p in enumerate(policies)}
    baseline = ids[original.Policy('baseline','baseline')]
    train = [days.index(d) for d in parts['development']]
    val = [days.index(d) for d in parts['validation']]
    pool = [i for i,p in enumerate(policies) if p.ema8 != 'off' and p.ema24 != 'off']
    single8 = [i for i,p in enumerate(policies) if p.ema24 == 'off']
    single24 = [i for i,p in enumerate(policies) if p.ema8 == 'off']
    chosen,locks = {},{}
    for name,ftrain,fval in (('high_coverage',.875,.8),('balanced',.6875,.6),('selective',.5,.6),('very_selective',.375,.4)):
        winner,lock = original.choose_policy(pool,policies,schedules,events,train,val,
            math.ceil(len(train)*ftrain),math.ceil(len(val)*fval),baseline,fa,fb)
        chosen[name],locks[name] = winner,lock
    for name,subset,base,ftrain,fval in (
        ('optimized_8_only',single8,ids[original.Policy('baseline','off')],.5,.6),
        ('optimized_24_only',single24,ids[original.Policy('off','baseline')],.5,.6),
        ('very_selective_8_only',single8,ids[original.Policy('baseline','off')],.375,.4),
        ('very_selective_24_only',single24,ids[original.Policy('off','baseline')],.375,.4)):
        winner,lock = original.choose_policy(subset,policies,schedules,events,train,val,
            math.ceil(len(train)*ftrain),math.ceil(len(val)*fval),base,fa,fb)
        chosen[name],locks[name] = winner,lock
    searched = len(policies)
    for name,a,b in (('combined_selected_legs','optimized_8_only','optimized_24_only'),
                     ('combined_very_selective_legs','very_selective_8_only','very_selective_24_only')):
        ia,ib = chosen[a],chosen[b]
        pa,pb = policies[ia],policies[ib]
        chosen[name] = len(policies)
        policies.append(original.Policy(pa.ema8,pb.ema24,pa.start,pa.end,'either',pb.start,pb.end))
        schedules.append(original.combine_first(schedules[ia],schedules[ib]))
        locks[name] = dict(component_policy_ids=[ia,ib],selected_policy_id=chosen[name])
    # Benchmark the fixed v1 waiting policy separately; this does not refit it.
    frozen = len(policies)
    policies.append(original.Policy('gap11','slope30',405,840,'either',420,840))
    schedules.append(original.combine_first(first8['gap11',405,840],first24['slope30',420,840]))
    chosen = dict(baseline_combined=baseline,frozen_waiting_v1=frozen,**chosen)
    (out/'selection_lock.json').write_text(json.dumps(locks,indent=2)+'\n')
    summary,daily,wf = [],[],[]
    def event(pid,i):
        eid = schedules[pid][i]
        if eid < 0:
            return None
        e,p = events[eid],policies[pid]
        return {**e,'qualified_sources':original.qualified_sources(e,p,eligible8,eligible24)}
    for name,pid in chosen.items():
        selected = [event(pid,i) for i in range(len(days)) if schedules[pid][i] >= 0]
        for part,period in parts.items():
            summary.append(dict(profile=name,period=part,policy_id=pid,**original.daily_score([e for e in selected if e['session'] in period],period)))
        for i,day in enumerate(days):
            e = event(pid,i)
            daily.append(dict(profile=name,session=day,policy_id=pid,bar=e['bar'] if e else '',time=e['time'] if e else '',
                sources=e['qualified_sources'] if e else '',classification=e['outcome'].reason if e else 'NO_TRADE'))
    for name,fraction in (('walkforward70',.7),('walkforward50',.5)):
        selected = []
        for i in range(10,len(days)):
            pid,minimum = original.choose_before_day(pool,policies,schedules,events,i,fraction,fa,fb)
            e = event(pid,i)
            if e:
                selected.append(e)
            wf.append(dict(profile=name,session=days[i],policy_id=pid,minimum_prior_trades=minimum,
                bar=e['bar'] if e else '',classification=e['outcome'].reason if e else 'NO_TRADE'))
        summary.append(dict(profile=name,period='walkforward',policy_id='',**original.daily_score(selected,days[10:])))
    base_wf = [event(baseline,i) for i in range(10,len(days)) if schedules[baseline][i] >= 0]
    summary.append(dict(profile='baseline_combined',period='walkforward',policy_id=baseline,**original.daily_score(base_wf,days[10:])))
    write_csv(out/'summary.csv',summary)
    write_csv(out/'daily.csv',daily)
    write_csv(out/'walkforward.csv',wf)
    write_csv(out/'policies.csv',[dict(policy_id=i,**asdict(p)) for i,p in enumerate(policies)])
    write_csv(out/'development_scan.csv',[dict(policy_id=i,**original.support_stats(schedules[i],train,events)) for i in range(searched)])
    write_csv(out/'schedules.csv',[dict(policy_id=pid,session=day,bar=events[s[i]]['bar'] if s[i] >= 0 else '',
        classification=events[s[i]]['outcome'].reason if s[i] >= 0 else 'NO_TRADE') for pid,s in enumerate(schedules) for i,day in enumerate(days)])
    manifest = dict(as_of=days[-1],partitions=parts,searched_policies=searched,
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),reported_policies=chosen,selection=locks,
        original_library_sha256=hashlib.sha256(Path(original.__file__).read_bytes()).hexdigest(),
        filters8={n:asdict(p) for n,p in fa.items()},filters24={n:asdict(p) for n,p in fb.items()},
        primitives={n:dict(kind=kind,rule=asdict(p)) for n,(kind,p) in primitives.items()},
        notes=['Research suggestions only; no protocol or cumulative frozen result changed.',
               'Earlier dates develop rules, next5 validate, latest6 are a stability check. Prior research may already have used these dates.',
               'Coverage fractions scale the original16/5 selection minimums to the available development length.',
               'At most one first qualifying entry per day; +6/-12 labels. No P&L or hindsight best-signal choice.',
               'Walk-forward uses only earlier-day outcomes conditional on the already-researched filter library.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    lines = ['FIRST TRADE PARAMETER RESEARCH - SEPARATE FROM FROZEN DAILY VALIDATION',
        'As of '+days[-1]+f'; {len(days)} clean sessions; {searched} policies.',
        'These are research comparisons for future consideration. No entry rules were auto-applied.','']
    for s in summary:
        if s['period'] in ('all_clean','walkforward'):
            lines.append(f"{s['profile']} | {s['period']} | {s['successes']}/{s['signals']} = {100*s['success_rate']:.2f}% | skipped {s['skipped_days']}")
    lines += ['', 'Research can overfit this small/reused sample. Review latest-six and walk-forward results, coverage and exact entry choices before considering a separately versioned rule change.']
    (out/'report.txt').write_text('\n'.join(lines)+'\n')
    return f'completed separately in {out}; fixed rules unchanged'
