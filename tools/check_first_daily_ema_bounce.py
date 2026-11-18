#!/usr/bin/env python3
"""Audit daily first trades, source outcomes, primitive math and selection."""
import argparse
import csv
import hashlib
import json
from collections import defaultdict
from pathlib import Path

import optimize_ema8_bounce as engine
import optimize_ema24_signal_quality as ema24
import study_ema8_rsi as rsi
import study_ema8_stochastic as stoch
import study_ema8_adx as adx
from compare_ema8_failure_distances import BarrierResult
from study_first_daily_ema_bounce import Filter,Policy,choose_policy,choose_before_day


def read(path):
    with path.open() as f:
        return list(csv.DictReader(f))


def run(args):
    out = args.study
    m = json.loads((out/'manifest.json').read_text())
    assert m['target_ticks'] == 6 and m['failure_ticks'] == 12
    assert m['script_sha256'] == hashlib.sha256(Path('tools/study_first_daily_ema_bounce.py').read_bytes()).hexdigest()
    for name,fingerprint in m['indicator_sha256'].items():
        assert hashlib.sha256(Path(name).read_bytes()).hexdigest() == fingerprint
    data = Path(m['dataset'])
    assert hashlib.sha256(data.read_bytes()).hexdigest() == m['dataset_sha256']
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    days,parts = m['partitions']['all_clean'],m['partitions']
    assert days == [r['session'] for r in audit if r['eligible']]
    by_bar = {r['bar']:i for i,r in enumerate(rows)}
    eight = {f['bar'] for f in engine.make_features(rows,groups,set(days))
             if engine.matches(f,engine.Rule(pattern='any',baseline=True))}
    twentyfour = {f['bar'] for f in ema24.make_features(rows,groups,days) if ema24.matches(f,ema24.Rule24())}
    exported = read(out/'baseline_events.csv')
    assert {int(r['bar']) for r in exported} == eight|twentyfour
    events,paths = [],{}
    for k,r in enumerate(exported):
        bar,d = int(r['bar']),int(r['direction'])
        i = by_bar[bar]
        assert int(r['event_id']) == k and (k == 0 or bar > int(exported[k-1]['bar']))
        assert r['time'] == rows[i]['stamp'] and float(r['entry']) == rows[i]['c']
        assert r['sources'] == ('8+24' if bar in eight&twentyfour else '8' if bar in eight else '24')
        end,entry = groups[r['session']][-1],rows[i]['c']
        result,exit_index = 'SESSION_CLOSE',end
        for j in range(i+1,end+1):
            a,b = sorted((d*(rows[j]['l']-entry),d*(rows[j]['h']-entry)))
            assert not (a <= -3 and b >= 1.5)
            if a <= -3 or b >= 1.5:
                result,exit_index = ('STOP' if a <= -3 else 'TARGET'),j
                break
        normalized = 'STOP' if r['classification'] in ('STOP_GAP','AMBIGUOUS_STOP_FIRST') else r['classification']
        assert normalized == result
        paths[bar] = result,rows[exit_index]['bar']
        source = rows[i]
        if r['ema8_gap']:
            assert abs(float(r['ema8_gap'])-abs(source['e8']-source['e24'])/.25) < 1e-9
        if r['ema24_current3']:
            value = d*ema24.angle([rows[i-j]['e24'] for j in range(3,-1,-1)],3)
            assert abs(float(r['ema24_current3'])-value) < 1e-9
            tail = (min(source['o'],source['c'])-source['l'])/.25 if d > 0 else (source['h']-max(source['o'],source['c']))/.25
            assert abs(float(r['ema24_tail'])-tail) < 1e-9
        events.append(dict(event_id=k,i=i,bar=bar,d=d,session=r['session'],minute=source['time'].hour*60+source['time'].minute,
                           outcome=BarrierResult(exit_index,result)))
    # Independently calculate oscillator inputs; use signed/absolute RSI,
    # direct-window Stochastic and smoothed-sum ADX reference implementations.
    h,l,c = ([r[key] for r in rows] for key in ('h','l','c'))
    rsi.populate_rsi_features(events,rows,{n:rsi.rsi_net_absolute_reference(c,n) for n in (5,7,28)})
    needed = {e['i']-j for e in events for j in range(9)}
    stochastic_series = {}
    for config in ((14,3,3),(28,1,3)):
        ks,ds = [None]*len(rows),[None]*len(rows)
        for i in needed:
            ks[i],ds[i] = stoch.reference_at(h,l,c,i,*config)
        stochastic_series[config] = ks,ds
    stoch.populate_features(events,stochastic_series)
    adx.populate_features(events,{n:adx.adx_reference(h,l,c,n) for n in (9,14)})
    classes = dict(rsi=rsi.RSIRule,stoch=stoch.StochRule,adx=adx.ADXRule)
    matchers = dict(rsi=rsi.matches,stoch=stoch.matches,adx=adx.matches)
    primitive_checks = 0
    for e,r in zip(events,exported):
        expected = set()
        for name,spec in m['primitives'].items():
            if matchers[spec['kind']](e,classes[spec['kind']](**spec['rule'])):
                expected.add(name)
            primitive_checks += 1
        assert expected == set(r['primitive_passes'].split('|'))-{''},e['bar']
    accepted = {}
    for source,key in (('8','filters8'),('24','filters24')):
        accepted[source] = {}
        for name,p in m[key].items():
            eligible = set()
            for k,r in enumerate(exported):
                if p['disabled'] or source not in r['sources'].split('+'):
                    continue
                passed = set(r['primitive_passes'].split('|'))
                if sum(x in passed for x in p['confirmations']) < (p['required'] if p['required'] is not None else len(p['confirmations'])):
                    continue
                if source == '8' and float(r['ema8_gap']) < p['gap8']:
                    continue
                if source == '24' and ((p['current24'] is not None and float(r['ema24_current3']) < p['current24']) or float(r['ema24_tail']) < p['tail24']):
                    continue
                eligible.add(k)
            accepted[source][name] = eligible
    policies = []
    for r in read(out/'policies.csv'):
        policies.append(Policy(r['ema8'],r['ema24'],int(r['start']),int(r['end']),r['mode'],
            int(r['start24']) if r['start24'] else None,int(r['end24']) if r['end24'] else None))
    stored = {(int(r['policy_id']),r['session']):r for r in read(out/'schedules.csv')}
    by_day = {day:[e for e in events if e['session'] == day] for day in days}
    schedules,sources = [],{}
    for pid,p in enumerate(policies):
        schedule = []
        for day in days:
            chosen = -1
            for e in by_day[day]:
                eid = e['event_id']
                a = eid in accepted['8'][p.ema8] and p.start <= e['minute'] < p.end
                b = eid in accepted['24'][p.ema24] and (p.start24 if p.start24 is not None else p.start) <= e['minute'] < (p.end24 if p.end24 is not None else p.end)
                if (a and b) if p.mode == 'both' else (a or b):
                    chosen = eid
                    sources[(pid,day)] = ('8+24' if a and b else '8' if a else '24')
                    break
            schedule.append(chosen)
            r = stored[(pid,day)]
            assert r['bar'] == (str(events[chosen]['bar']) if chosen >= 0 else ''),(pid,day)
            actual = 'STOP' if r['classification'] in ('STOP_GAP','AMBIGUOUS_STOP_FIRST') else r['classification']
            assert actual == (events[chosen]['outcome'].reason if chosen >= 0 else 'NO_TRADE')
        schedules.append(tuple(schedule))
    daily,wf = read(out/'daily.csv'),read(out/'walkforward_daily.csv')
    assert len({(r['profile'],r['session']) for r in daily}) == len(daily)
    assert len({(r['profile'],r['session']) for r in wf}) == len(wf)
    for r in daily+wf:
        pid,day = int(r['policy_id']),r['session']
        eid = schedules[pid][days.index(day)]
        assert r['bar'] == (str(events[eid]['bar']) if eid >= 0 else '')
        if eid >= 0:
            e = events[eid]
            assert r['sources'] == sources[(pid,day)]
            assert paths[e['bar']][1] == int(r['classified_bar'])
            assert float(r['reference_entry']) == rows[e['i']]['c']
    summaries = read(out/'summary.csv')
    for s in summaries:
        period = days[10:] if s['period'] == 'walkforward17' else parts[s['period']]
        collection = wf if s['profile'].startswith('walkforward_') else daily
        selected = [r for r in collection if r['profile'] == s['profile'] and r['session'] in period and r['bar']]
        assert len(selected) == int(s['signals'])
        assert sum(r['classification'] == 'TARGET' for r in selected) == int(s['successes'])
        assert sum(r['classification'] == 'SESSION_CLOSE' for r in selected) == int(s['unresolved'])
        assert len(period)-len(selected) == int(s['skipped_days'])
    fa = {name:Filter(**p) for name,p in m['filters8'].items()}
    fb = {name:Filter(**p) for name,p in m['filters24'].items()}
    combined = [pid for pid,p in enumerate(policies[:m['searched_policies']]) if p.ema8 != 'off' and p.ema24 != 'off']
    train,val = [days.index(d) for d in parts['development']],[days.index(d) for d in parts['validation']]
    for name,lock in m['selection'].items():
        if 'component_policy_ids' in lock:
            a,b = lock['component_policy_ids']
            result = tuple(min(x,y) if x >= 0 and y >= 0 else max(x,y) for x,y in zip(schedules[a],schedules[b]))
            assert result == schedules[lock['selected_policy_id']]
            continue
        source = '8' if name.endswith('_8_only') else '24' if name.endswith('_24_only') else None
        pool = [pid for pid,p in enumerate(policies[:m['searched_policies']]) if
            p.ema24 == 'off'] if source == '8' else [pid for pid,p in enumerate(policies[:m['searched_policies']]) if p.ema8 == 'off'] if source == '24' else combined
        baseline = m['reported_policies']['baseline_8_only' if source == '8' else 'baseline_24_only' if source == '24' else 'baseline_combined']
        winner,_ = choose_policy(pool,policies,schedules,events,train,val,lock['minimum_development_days'],
            lock['minimum_validation_days'],baseline,fa,fb)
        assert winner == lock['selected_policy_id']
    for r in wf:
        fraction = .7 if r['profile'] == 'walkforward_70pct' else .5
        winner,minimum = choose_before_day(combined,policies,schedules,events,days.index(r['session']),fraction,fa,fb)
        assert winner == int(r['policy_id']) and minimum == int(r['minimum_prior_trades'])
    result = dict(target_ticks=6,failure_ticks=12,unique_baseline_events=len(events),source_paths_checked=len(paths),
        independently_calculated_primitive_decisions=primitive_checks,policy_daily_schedules_checked=len(stored),
        selected_daily_records_checked=len(daily),walkforward_choices_checked=len(wf),summary_rows_checked=len(summaries),
        maximum_trades_per_profile_per_day=1,mismatches=0,dataset_sha256=m['dataset_sha256'],
        indicator_sha256=m['indicator_sha256'],study_script_sha256=m['script_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest())
    (out/'verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--study',type=Path,default=Path('analysis_output/first_daily_ema_bounce_2026_11_11'))
    run(p.parse_args())
