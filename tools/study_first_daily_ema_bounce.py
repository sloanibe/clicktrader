#!/usr/bin/env python3
"""First qualifying EMA8/EMA24 trade per day, causal waits and +6/-12 labels.

Use prior research filter definitions, never the best future signal of a day.
Rank first-trade success percentage, showing skipped days and uncertainty.
"""
import argparse
import csv
import hashlib
import itertools
import json
import math
import statistics
from dataclasses import asdict,dataclass
from pathlib import Path

import optimize_ema8_bounce as engine
import optimize_ema24_signal_quality as ema24
import study_ema8_rsi as rsi
import study_ema8_stochastic as stoch
import study_ema8_adx as adx
from optimize_ema8_signal_quality import score,rate_bootstrap,wilson


@dataclass(frozen=True)
class Filter:
    name: str
    confirmations: tuple = ()
    gap8: float = 4
    current24: float | None = None
    tail24: float = 0
    required: int | None = None
    disabled: bool = False


@dataclass(frozen=True)
class Policy:
    ema8: str
    ema24: str
    start: int = 390
    end: int = 840
    mode: str = 'either'
    start24: int | None = None
    end24: int | None = None


WINDOWS = ((390,840),(390,540),(390,600),(405,840),(420,840))


def libraries():
    primitives = {
        'rsi8_28':('rsi',rsi.RSIRule(28,momentum_bars=3,mean_bars=3)),
        'rsi8_7':('rsi',rsi.RSIRule(7,minimum=60,mean_bars=3)),
        'rsi24_5':('rsi',rsi.RSIRule(5,maximum=65,momentum_bars=5)),
        'rsi24_5_recovery':('rsi',rsi.RSIRule(5,momentum_bars=5)),
        'rsi24_7_reclaim':('rsi',rsi.RSIRule(7,'dip_reclaim',45,100,dip_bars=3,dip_level=40)),
        'stoch14_cross':('stoch',stoch.StochRule(family='cross_d')),
        'stoch28_side':('stoch',stoch.StochRule(28,1,3,above_d=True)),
        'adx9':('adx',adx.ADXRule(9,minimum=40,change_bars=5)),
        'adx14':('adx',adx.ADXRule(14,minimum=25,change_bars=1)),
    }
    a = [Filter('off',disabled=True),Filter('baseline'),Filter('gap6',gap8=6),
         Filter('gap9',gap8=9),Filter('gap11',gap8=11)]
    for name,conf in (
        ('RSI28',('rsi8_28',)),('RSI7',('rsi8_7',)),('Stoch14',('stoch14_cross',)),
        ('ADX9',('adx9',)),('ADX14',('adx14',)),('RSI7_ADX9',('rsi8_7','adx9')),
        ('RSI28_Stoch28',('rsi8_28','stoch28_side')),
        ('RSI28_Stoch14',('rsi8_28','stoch14_cross')),
        ('RSI7_Stoch14',('rsi8_7','stoch14_cross')),
        ('ADX9_Stoch14',('adx9','stoch14_cross')),
        ('RSI7_ADX9_Stoch14',('rsi8_7','adx9','stoch14_cross'))):
        a.append(Filter(name,conf))
    for name,primitive in (('RSI28','rsi8_28'),('RSI7','rsi8_7'),('Stoch14','stoch14_cross'),('ADX9','adx9')):
        for gap in (6,9):
            a.append(Filter(name+'_gap'+str(gap),(primitive,),gap8=gap))
    a.append(Filter('two_of_RSI7_ADX9_Stoch14',('rsi8_7','adx9','stoch14_cross'),required=2))
    b = [Filter('off',disabled=True),Filter('baseline')]
    for name,conf in (
        ('RSI5',('rsi24_5',)),('RSI5_recovery',('rsi24_5_recovery',)),
        ('RSI7_reclaim',('rsi24_7_reclaim',)),('RSI7_transfer',('rsi8_7',)),
        ('Stoch14_transfer',('stoch14_cross',)),('ADX9_transfer',('adx9',)),
        ('RSI5_Stoch14',('rsi24_5','stoch14_cross')),('RSI5_ADX9',('rsi24_5','adx9')),
        ('RSI7_Stoch14',('rsi8_7','stoch14_cross')),('RSI7_ADX9',('rsi8_7','adx9'))):
        b.append(Filter(name,conf))
    for threshold in (27,30,33):
        b.append(Filter('slope'+str(threshold),current24=threshold))
    for threshold in (27,30):
        b.append(Filter('RSI5_slope'+str(threshold),('rsi24_5',),current24=threshold))
    b += [Filter('tail2',tail24=2),Filter('RSI5_tail2',('rsi24_5',),tail24=2),
          Filter('two_of_RSI5_ADX9_Stoch14',('rsi24_5','adx9','stoch14_cross'),required=2)]
    return primitives,{f.name:f for f in a},{f.name:f for f in b}


def filter_matches(event,bounce,p,passes):
    if p.disabled or bounce not in event['sources']:
        return False
    if bounce == '8' and event['f8']['gap'] < p.gap8:
        return False
    if bounce == '24':
        f = event['f24']
        if p.current24 is not None and f['current24'] < p.current24:
            return False
        if f['tail'] < p.tail24:
            return False
    count = sum(passes[name][event['event_id']] for name in p.confirmations)
    return count >= (p.required if p.required is not None else len(p.confirmations))


def first_choices(events,eligible,start,end,days):
    """Only the first eligible event, in bar-ID order, can be entered per day."""
    result = {day:-1 for day in days}
    for e in events:
        if e['event_id'] in eligible and start <= e['minute'] < end and result[e['session']] < 0:
            result[e['session']] = e['event_id']
    return tuple(result[day] for day in days)


def combine_first(a,b):
    return tuple(min(x,y) if x >= 0 and y >= 0 else max(x,y) for x,y in zip(a,b))


def qualified_sources(event,p,eligible8,eligible24):
    event_id = event['event_id']
    result = []
    if event_id in eligible8[p.ema8] and p.start <= event['minute'] < p.end:
        result.append('8')
    start24 = p.start24 if p.start24 is not None else p.start
    end24 = p.end24 if p.end24 is not None else p.end
    if event_id in eligible24[p.ema24] and start24 <= event['minute'] < end24:
        result.append('24')
    return '+'.join(result)


def support_stats(schedule,indices,events):
    chosen = [events[schedule[i]] for i in indices if schedule[i] >= 0]
    n = len(chosen)
    wins = sum(e['outcome'].reason == 'TARGET' for e in chosen)
    return dict(trades=n,wins=wins,rate=wins/n if n else 0,wilson_low=wilson(wins,n)[0])


def complexity(p,fa,fb):
    def cost(f):
        return len(f.confirmations)+int(f.gap8 > 4)+int(f.current24 is not None)+int(f.tail24 > 0)
    return (cost(fa[p.ema8])+cost(fb[p.ema24])+int(p.start != 390)+int(p.end != 840)+int(p.mode == 'both')
        +int(p.start24 is not None and p.start24 != p.start)+int(p.end24 is not None and p.end24 != p.end))


def choose_before_day(pool,policies,schedules,events,day_index,fraction,fa,fb):
    history = list(range(day_index))
    minimum = max(6,math.ceil(day_index*fraction))
    scored = [(pid,support_stats(schedules[pid],history,events)) for pid in pool]
    valid = [(pid,s) for pid,s in scored if s['trades'] >= minimum]
    pid = max(valid,key=lambda item:(item[1]['rate'],item[1]['wilson_low'],
        -complexity(policies[item[0]],fa,fb),-item[0]))[0]
    return pid,minimum


def choose_policy(pool,policies,schedules,events,train,val,min_train,min_val,base,fa,fb):
    stats = {p:support_stats(schedules[p],train,events) for p in pool}
    eligible = [p for p in pool if stats[p]['trades'] >= min_train]
    eligible.sort(key=lambda p:(stats[p]['rate'],stats[p]['wilson_low'],-complexity(policies[p],fa,fb),-p),reverse=True)
    shortlist,seen = [],set()
    for p in eligible:
        signature = tuple(schedules[p][i] for i in train)
        if signature in seen:
            continue
        seen.add(signature)
        shortlist.append(p)
        if len(shortlist) == 5:
            break
    if base not in shortlist:
        shortlist.append(base)
    validation = {p:support_stats(schedules[p],val,events) for p in shortlist}
    viable = [p for p in shortlist if validation[p]['trades'] >= min_val]
    chosen = max(viable,key=lambda p:(validation[p]['rate'],validation[p]['wilson_low'],
                                     -complexity(policies[p],fa,fb),-p)) if viable else base
    return chosen,dict(minimum_development_days=min_train,minimum_validation_days=min_val,
        shortlist_policy_ids=shortlist,development={str(p):stats.get(p,support_stats(schedules[p],train,events)) for p in shortlist},
        validation=validation,selected_policy_id=chosen)


def daily_score(selected,days):
    s = score(selected,days)
    times = [e['minute'] for e in selected]
    return dict(**s,skipped_days=len(days)-len(selected),day_coverage=len(selected)/len(days) if days else 0,
        median_entry_minute=statistics.median(times) if times else '',
        first_from8=sum(e['qualified_sources'] == '8' for e in selected),
        first_from24=sum(e['qualified_sources'] == '24' for e in selected),
        first_from_both=sum(e['qualified_sources'] == '8+24' for e in selected))


def run(args):
    out = args.output
    out.mkdir(parents=True,exist_ok=True)
    parent = json.loads(Path('analysis_output/ema8_optimization_2026_11_11/manifest.json').read_text())
    proof8 = json.loads(Path('analysis_output/ema8_pattern_relaxation_2026_11_11/verification.json').read_text())
    proof24 = json.loads(Path('analysis_output/ema24_signal_quality_full_day_2026_11_11/manifest.json').read_text())
    data = Path(parent['dataset'])
    assert hashlib.sha256(data.read_bytes()).hexdigest() == parent['sha256'] == proof8['dataset_sha256'] == proof24['dataset_sha256']
    hashes = {name:hashlib.sha256(Path(name).read_bytes()).hexdigest() for name in ('RangeEMA8Bounce.cs','RangeEMA24Bounce.cs')}
    assert hashes['RangeEMA8Bounce.cs'] == proof8['indicator_sha256']
    assert hashes['RangeEMA24Bounce.cs'] == proof24['indicator_sha256']
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    days,parts = parent['eligible_sessions'],parent['partitions']
    assert days == [r['session'] for r in audit if r['eligible']]
    eight = [f for f in engine.make_features(rows,groups,set(days)) if engine.matches(f,engine.Rule(pattern='any',baseline=True))]
    twentyfour = [f for f in ema24.make_features(rows,groups,days) if ema24.matches(f,ema24.Rule24())]
    assert (len(eight),sum(f['outcome'].reason == 'TARGET' for f in eight)) == (1531,1114)
    assert (len(twentyfour),sum(f['outcome'].reason == 'TARGET' for f in twentyfour)) == (1768,1224)
    merged = {}
    for source,features in (('8',eight),('24',twentyfour)):
        for f in features:
            if f['i'] not in merged:
                merged[f['i']] = dict(i=f['i'],bar=f['bar'],time=f['time'],session=f['session'],d=f['d'],
                    entry=f['entry'],minute=f['minute'],outcome=f['outcome'],sources=[],f8=None,f24=None)
            e = merged[f['i']]
            assert (e['d'],e['entry'],e['outcome'].reason,e['outcome'].exit_index) == (f['d'],f['entry'],f['outcome'].reason,f['outcome'].exit_index)
            e['sources'].append(source)
            e['f8' if source == '8' else 'f24'] = f
    events = [merged[i] for i in sorted(merged)]
    for event_id,e in enumerate(events):
        e['event_id'] = event_id
    closes = [r['c'] for r in rows]
    rsi.populate_rsi_features(events,rows,{n:rsi.wilder_rsi(closes,n) for n in (5,7,28)})
    stoch.populate_features(events,{(14,3,3):stoch.stochastic([r['h'] for r in rows],[r['l'] for r in rows],closes,14,3,3),
        (28,1,3):stoch.stochastic([r['h'] for r in rows],[r['l'] for r in rows],closes,28,1,3)})
    adx.populate_features(events,{n:adx.adx_dmi([r['h'] for r in rows],[r['l'] for r in rows],closes,n) for n in (9,14)})
    primitives,fa,fb = libraries()
    matchers = {'rsi':rsi.matches,'stoch':stoch.matches,'adx':adx.matches}
    passes = {name:[matchers[kind](e,p) for e in events] for name,(kind,p) in primitives.items()}
    eligible8 = {name:{e['event_id'] for e in events if filter_matches(e,'8',p,passes)} for name,p in fa.items()}
    eligible24 = {name:{e['event_id'] for e in events if filter_matches(e,'24',p,passes)} for name,p in fb.items()}
    # Prior research identities remain exact; no alternate entry engine is used.
    prior_checks = [('analysis_output/ema8_rsi_2026_11_11/signals.csv','selected_candidate',eligible8['RSI28']),
        ('analysis_output/ema8_rsi_2026_11_11/signals.csv','percentage_moderate',eligible8['RSI7']),
        ('analysis_output/ema24_rsi_2026_11_11/signals.csv','selected_candidate',eligible24['RSI5']),
        ('analysis_output/ema8_stochastic_2026_11_11/signals.csv','standard_slow14_cross_D',eligible8['Stoch14']),
        ('analysis_output/ema8_adx_2026_11_11/signals.csv','ADX_selected_candidate',eligible8['ADX9'])]
    for path,name,ids in prior_checks:
        with Path(path).open() as f:
            cached = {int(r['bar']) for r in csv.DictReader(f) if r['profile'] == name}
        assert {events[i]['bar'] for i in ids} == cached,(path,name)
    policies = [Policy(a,b,start,end) for a,b,(start,end) in itertools.product(fa,fb,WINDOWS) if (a,b) != ('off','off')]
    policies += [Policy(a,b,start,end,'both') for a,b in
        (('baseline','baseline'),('RSI7','RSI5'),('RSI28','RSI5'),('Stoch14','Stoch14_transfer')) for start,end in WINDOWS]
    first8 = {(name,start,end):first_choices(events,ids,start,end,days) for name,ids in eligible8.items() for start,end in WINDOWS}
    first24 = {(name,start,end):first_choices(events,ids,start,end,days) for name,ids in eligible24.items() for start,end in WINDOWS}
    schedules = []
    for p in policies:
        if p.mode == 'both':
            schedule = first_choices(events,eligible8[p.ema8]&eligible24[p.ema24],p.start,p.end,days)
        else:
            schedule = combine_first(first8[(p.ema8,p.start,p.end)],first24[(p.ema24,p.start,p.end)])
        schedules.append(schedule)
    policy_ids = {p:i for i,p in enumerate(policies)}
    baseline_id = policy_ids[Policy('baseline','baseline')]
    train = [days.index(d) for d in parts['development']]
    val = [days.index(d) for d in parts['validation']]
    combined = [i for i,p in enumerate(policies) if p.ema8 != 'off' and p.ema24 != 'off']
    singles8 = [i for i,p in enumerate(policies) if p.ema24 == 'off']
    singles24 = [i for i,p in enumerate(policies) if p.ema8 == 'off']
    chosen,locks = {},{}
    for name,ntrain,nval in (('high_coverage',14,4),('balanced',11,3),('selective',8,3),('very_selective',6,2)):
        winner,lock = choose_policy(combined,policies,schedules,events,train,val,ntrain,nval,baseline_id,fa,fb)
        chosen[name],locks[name] = winner,lock
    for name,pool,base,ntrain,nval in (
            ('optimized_8_only',singles8,policy_ids[Policy('baseline','off')],8,3),
            ('optimized_24_only',singles24,policy_ids[Policy('off','baseline')],8,3),
            ('very_selective_8_only',singles8,policy_ids[Policy('baseline','off')],6,2),
            ('very_selective_24_only',singles24,policy_ids[Policy('off','baseline')],6,2)):
        winner,lock = choose_policy(pool,policies,schedules,events,train,val,ntrain,nval,base,fa,fb)
        chosen[name],locks[name] = winner,lock
    # A second way to combine the sources: select each leg on development /
    # validation first, then take the earliest of those two waiting streams.
    # Each leg retains its own entry window; no test-day tuning is performed.
    original_policy_count = len(policies)
    for name,name8,name24 in (
            ('combined_selected_legs','optimized_8_only','optimized_24_only'),
            ('combined_very_selective_legs','very_selective_8_only','very_selective_24_only')):
        leg8,leg24 = chosen[name8],chosen[name24]
        p8,p24 = policies[leg8],policies[leg24]
        composite = Policy(p8.ema8,p24.ema24,p8.start,p8.end,'either',p24.start,p24.end)
        composite_id = len(policies)
        policies.append(composite)
        schedules.append(combine_first(schedules[leg8],schedules[leg24]))
        chosen[name] = composite_id
        locks[name] = dict(component_policy_ids=[leg8,leg24],selected_policy_id=composite_id,
            method='Each leg selected on its own development/validation results; combine first qualifying events with the leg-specific entry windows. No later-day selection.')
    (out/'selection_lock.json').write_text(json.dumps(locks,indent=2)+'\n')
    fixed = {'baseline_combined':Policy('baseline','baseline'),'baseline_8_only':Policy('baseline','off'),
        'baseline_24_only':Policy('off','baseline'),'prior_RSI_combined':Policy('RSI28','RSI5'),
        'Stoch8_RSI24':Policy('Stoch14','RSI5'),'ADX8_RSI24':Policy('ADX9','RSI5'),
        'Stoch8_only':Policy('Stoch14','off'),'RSI7_ADX8_only':Policy('RSI7_ADX9','off'),
        'coincident_baselines':Policy('baseline','baseline',mode='both')}
    chosen = {**{name:policy_ids[p] for name,p in fixed.items()},**chosen}
    # Explicitly retrospective report-only highlight from the all-date frontier.
    # It never participates in the chronological selection or derived composites.
    chosen['retrospective_Stoch8_after0645'] = policy_ids[Policy('Stoch14','off',405,840)]
    print('Combined unique baseline signals',len(events),'policies',len(policies),flush=True)
    for name,pid in chosen.items():
        print(name,asdict(policies[pid]),flush=True)
    summary,daily,ledger,uncertainty = [],[],[],{}
    def event_for(pid,index):
        event_id = schedules[pid][index]
        if event_id < 0:
            return None
        e,p = events[event_id],policies[pid]
        return {**e,'qualified_sources':qualified_sources(e,p,eligible8,eligible24)}
    def record(name,pid,index):
        e = event_for(pid,index)
        if e is None:
            return dict(profile=name,session=days[index],policy_id=pid,traded=False,bar='',time='',direction='',
                sources='',classification='NO_TRADE',reference_entry='',classified_bar='',classified_at='',
                baseline_opportunities_skipped='',minutes_after_0630='',close_distance_ticks_if_unresolved='')
        o,last = e['outcome'],groups[e['session']][-1]
        return dict(profile=name,session=days[index],policy_id=pid,traded=True,bar=e['bar'],time=e['time'],direction=e['d'],
            sources=e['qualified_sources'],classification=o.reason,reference_entry=e['entry'],
            classified_bar=rows[o.exit_index]['bar'],classified_at=rows[o.exit_index]['stamp'],
            baseline_opportunities_skipped=sum(x['session'] == e['session'] and x['event_id'] < e['event_id'] for x in events),
            minutes_after_0630=e['minute']-390,
            close_distance_ticks_if_unresolved=e['d']*(rows[last]['c']-e['entry'])/.25 if o.reason == 'SESSION_CLOSE' else '')
    for name,pid in chosen.items():
        sig = [event_for(pid,i) for i in range(len(days)) if schedules[pid][i] >= 0]
        for part,period in parts.items():
            summary.append(dict(profile=name,period=part,policy_id=pid,**daily_score([e for e in sig if e['session'] in period],period)))
        for i in range(len(days)):
            r = record(name,pid,i)
            daily.append(r)
            if r['traded']:
                ledger.append(r)
        uncertainty[name] = {}
        for part in ('all_clean','test'):
            a = [event_for(baseline_id,i) for i,d in enumerate(days) if d in parts[part] and schedules[baseline_id][i] >= 0]
            b = [e for e in sig if e['session'] in parts[part]]
            uncertainty[name][part] = rate_bootstrap(a,b,parts[part]) if len(b) >= 5 else None
    # Operational expanding-window simulation: choose a policy before each day
    # from prior completed days only. Filter library itself is reused research.
    wf_records = []
    for name,fraction in (('walkforward_70pct',.7),('walkforward_50pct',.5)):
        sig = []
        for i in range(10,len(days)):
            pid,minimum = choose_before_day(combined,policies,schedules,events,i,fraction,fa,fb)
            e = event_for(pid,i)
            if e:
                sig.append(e)
            r = record(name,pid,i)
            r.update(history_sessions=i,minimum_prior_trades=minimum)
            wf_records.append(r)
        period = days[10:]
        summary.append(dict(profile=name,period='walkforward17',policy_id='',**daily_score(sig,period)))
    baseline_wf = [event_for(baseline_id,i) for i in range(10,len(days)) if schedules[baseline_id][i] >= 0]
    summary.append(dict(profile='baseline_combined',period='walkforward17',policy_id=baseline_id,**daily_score(baseline_wf,days[10:])))
    # Descriptive full-sample maxima expose how easily the tiny daily sample
    # can be overfit. They never feed back into any selected or walk-forward rule.
    all_stats = {pid:support_stats(schedules[pid],range(len(days)),events) for pid in range(original_policy_count)}
    retrospective = []
    for minimum in (10,15,20,24,27):
        valid = [pid for pid,s in all_stats.items() if s['trades'] >= minimum]
        best = max(valid,key=lambda pid:(all_stats[pid]['rate'],all_stats[pid]['wilson_low'],
                   -complexity(policies[pid],fa,fb),-pid))
        retrospective.append(dict(minimum_traded_days=minimum,policy_id=best,**asdict(policies[best]),
            **all_stats[best],status='Selected using all27 dates; retrospective only, not validated'))
    manifest = dict(dataset=str(data),dataset_sha256=parent['sha256'],indicator_sha256=hashes,
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        helper_sha256={Path(mod.__file__).name:hashlib.sha256(Path(mod.__file__).read_bytes()).hexdigest()
            for mod in (engine,ema24,rsi,stoch,adx,__import__('optimize_ema8_signal_quality'))},
        target_ticks=6,failure_ticks=12,tick_size=.25,range_bar_ticks=6,
        entry_window='06:30 inclusive to 14:00 exclusive chart timestamps assumed Pacific local time',partitions=parts,
        signal_counts=dict(ema8=len(eight),ema24=len(twentyfour),unique_union=len(events),shared=len(eight)+len(twentyfour)-len(events)),
        filters8={name:asdict(p) for name,p in fa.items()},filters24={name:asdict(p) for name,p in fb.items()},
        primitives={name:dict(kind=kind,rule=asdict(p)) for name,(kind,p) in primitives.items()},
        windows=WINDOWS,policies=len(policies),searched_policies=original_policy_count,selection=locks,reported_policies=chosen,
        retrospective_reported_profiles=['retrospective_Stoch8_after0645'],
        uncertainty_difference_pp_95=uncertainty,
        definition='At most one first qualifying event per clean session. Same-bar sources deduplicated; bar IDs determine order even when timestamps tie. Skip session if no qualifying entry. No choice based on later signals or outcomes.',
        notes=['Optimize percentage of successful FIRST daily entries; no P&L or winning-count ranking.',
               'Existing baseline entry rules fixed; only confirming filters, extra gap/slope/tail conditions, source choice and entry windows vary. No EMA50 or EMA-length changes.',
               'Skipped days excluded from trade success denominator but always reported as coverage; unresolved entries remain in denominator.',
               'Each development shortlist contains top five distinct training entry schedules at a preset coverage tier, plus baseline. Validation requires preset coverage and selects percentage; later six days do not select.',
               'Combined candidate policies can configure both sources but their observed first entries may come mostly or entirely from one source; source counts are reported.',
               'Two additional composites merge separately selected single-leg policies at two coverage tiers and retain different start times; they are not included as future-informed extra options in walk-forward selection.',
               'Retrospective frontier maxima use all27 dates solely to expose hindsight/coverage tradeoffs; they do not feed any selected policy or walk-forward choice.',
               'Walk-forward chooses before each day using prior-day labels only, starting after ten sessions. Its filter library was informed by earlier reused-data studies, so it is not an unbiased fresh out-of-sample estimate.',
               'Only27 possible first trades, and many policies tested; high percentages on few days can easily be selection noise. No fresh holdout in this dataset.',
               'Bootstrap and Wilson intervals are descriptive, without correction for selection or reused dates.',
               'Indicator math uses explicit research formulas; native RSI/Stochastic/ADX chart parity remains unclaimed. Baseline engine identities and prior frozen-profile identities are verified.',
               'No production indicator or trading code changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    engine.write_csv(out/'summary.csv',summary)
    engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'trades.csv',ledger)
    engine.write_csv(out/'walkforward_daily.csv',wf_records)
    engine.write_csv(out/'policies.csv',[dict(policy_id=i,**asdict(p),complexity=complexity(p,fa,fb)) for i,p in enumerate(policies)])
    engine.write_csv(out/'development_scan.csv',[dict(policy_id=i,**support_stats(schedules[i],train,events)) for i in range(len(policies))])
    engine.write_csv(out/'schedules.csv',[dict(policy_id=pid,session=day,bar=events[schedule[i]]['bar'] if schedule[i] >= 0 else '',
        classification=events[schedule[i]]['outcome'].reason if schedule[i] >= 0 else 'NO_TRADE')
        for pid,schedule in enumerate(schedules) for i,day in enumerate(days)])
    engine.write_csv(out/'baseline_events.csv',[dict(event_id=e['event_id'],bar=e['bar'],time=e['time'],session=e['session'],
        direction=e['d'],entry=e['entry'],sources='+'.join(e['sources']),classification=e['outcome'].reason,
        ema8_gap=e['f8']['gap'] if e['f8'] else '',ema24_current3=e['f24']['current24'] if e['f24'] else '',
        ema24_tail=e['f24']['tail'] if e['f24'] else '',
        primitive_passes='|'.join(name for name in primitives if passes[name][e['event_id']])) for e in events])
    engine.write_csv(out/'retrospective_frontier.csv',retrospective)
    comparisons = []
    for day in days:
        r = dict(session=day)
        for name in ('baseline_combined','combined_selected_legs','Stoch8_only','retrospective_Stoch8_after0645'):
            d = next(item for item in daily if item['profile'] == name and item['session'] == day)
            for key in ('time','bar','sources','classification'):
                r[name+'_'+key] = d[key]
        comparisons.append(r)
    engine.write_csv(out/'daily_comparison.csv',comparisons)
    report(out,manifest,summary)
    print((out/'report.md').read_text())


def report(out,m,summary):
    def pct(s):
        return f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'
    def get(name,part):
        return next(s for s in summary if s['profile'] == name and s['period'] == part)
    lines = ['# First daily trade: combined baseline EMA8/EMA24 bounces','',
        '**First qualifying signal only, at most one trade/day. Success +6 ticks before −12 ticks.**','',
        f"Same27 clean MESZ26 sessions; {m['searched_policies']:,} searched waiting/filter policies plus two combinations of separately selected legs. Full chart-time eligibility06:30–14:00; "
        'some candidate policies restrict this window. Skipped days are explicit; unresolved stay in trade denominator. '
        'No hindsight selection of the best signal later in a day.','',
        '| Profile | Successes/traded days | Failures | Unresolved | Success % | Traded/skipped days | Median entry | Later successes/traded days | Later % |',
        '|---|---:|---:|---:|---:|---:|---|---:|---:|']
    for name in m['reported_policies']:
        a,t = get(name,'all_clean'),get(name,'test')
        minute = a['median_entry_minute']
        clock = f'{int(minute)//60:02d}:{int(minute)%60:02d}' if minute != '' else 'n/a'
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {a['failures']} | {a['unresolved']} | {pct(a)} | "
            f"{a['signals']}/{a['skipped_days']} | {clock} | {t['successes']}/{t['signals']} | {pct(t)} |")
    lines += ['', '## Selected rules','']
    policies = {}
    with (out/'policies.csv').open() as f:
        policies = {int(r['policy_id']):r for r in csv.DictReader(f)}
    for name in ('high_coverage','balanced','selective','very_selective','optimized_8_only','optimized_24_only',
                 'very_selective_8_only','very_selective_24_only','combined_selected_legs','combined_very_selective_legs'):
        p = policies[m['reported_policies'][name]]
        lines += [f'### {name}','','```json',json.dumps(dict(policy=p,
            ema8=m['filters8'][p['ema8']],ema24=m['filters24'][p['ema24']]),indent=2),'```','']
    lines += ['## Chronological consistency','',
        '| Period | Profile | Successes/trades | Skipped days | Success % |','|---|---|---:|---:|---:|']
    for part in ('development','validation','test'):
        for name in ('baseline_combined','prior_RSI_combined','high_coverage','balanced','selective','very_selective',
                     'combined_selected_legs','combined_very_selective_legs'):
            s = get(name,part)
            lines.append(f"| {part} | {name} | {s['successes']}/{s['signals']} | {s['skipped_days']} | {pct(s)} |")
    lines += ['', '## Expanding-window operational check','',
        'After the first ten sessions, choose a policy before each new day using only preceding sessions. '
        'Require70% or50% historical day coverage and at least six prior trades. The library itself comes from '
        'earlier studies on these dates; this is operationally causal conditional on that library, not a fresh unbiased holdout.','',
        '| Profile | Successes/trades | Skipped /17 days | Success % |','|---|---:|---:|---:|']
    for s in summary:
        if s['period'] == 'walkforward17':
            lines.append(f"| {s['profile']} | {s['successes']}/{s['signals']} | {s['skipped_days']} | {pct(s)} |")
    lines += ['', '## Interpretation and reproducibility','',
        'Success percentage is conditional on taking a trade. A100% result from a handful of sessions is not '
        'evidence of a reliable100% strategy. Trade count, skipped sessions, coverage, Wilson intervals and '
        'later-date results must remain visible. Training and validation contain only16 and5 possible first '
        'trades, respectively; the search can overfit. Day-bootstrap intervals in the manifest do not correct '
        'for model selection or reuse of dates. Every same-bar duplicate counts once.','',
        'A first trade cannot be selected by reviewing all future opportunities that day. Each fixed rule '
        'waits for the first matching event, using completed-bar features only. Walk-forward daily decisions '
        'are recorded before looking at that day’s result. No actual profit-taking strategy or P&L is modeled.','',
        'retrospective_Stoch8_after0645 and retrospective_frontier.csv are explicitly all-date highlights. '
        'They never influence the frozen chronological selections or walk-forward decisions. Their percentages '
        'must not be described as untouched validation results.','',
        '```bash',f'python3 tools/study_first_daily_ema_bounce.py --output {out}','```','',
        'Saved: full policy definitions, first-event schedules, development scan, selection lock, exact daily '
        'trade/no-trade records, walk-forward choices, baseline event identities and primitives, source hashes '
        'and summaries. No production code changed.']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output',type=Path,default=Path('analysis_output/first_daily_ema_bounce_2026_11_11'))
    run(p.parse_args())
