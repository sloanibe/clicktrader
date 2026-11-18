#!/usr/bin/env python3
"""Stochastic versus RSI on unchanged EMA8 entries; +6/-12 ticks.

No alternate success targets. No profit ranking,
EMA tuning, evening entries, position lock, or indicator source changes.
"""
import argparse
import csv
import hashlib
import itertools
import json
import math
from collections import deque
from dataclasses import asdict, dataclass
from pathlib import Path

import optimize_ema8_bounce as engine
import study_ema8_rsi as rsi
from compare_ema8_failure_distances import classify
from optimize_ema8_signal_quality import score, rate_bootstrap

PERIODS = (5, 7, 9, 14, 21, 28)
SMOOTHING = ((1, 3), (3, 3), (5, 3), (3, 5))
EPSILON = 1e-10


def sma(values, length):
    if length < 1:
        raise ValueError('Smoothing length must be positive')
    out = [None]*len(values)
    for i in range(length-1,len(values)):
        window = values[i-length+1:i+1]
        if all(v is not None for v in window):
            # Recompute short windows rather than accumulate rolling-sum drift.
            out[i] = math.fsum(window)/length
    return out


def stochastic(highs, lows, closes, length, k_smooth=3, d_smooth=3):
    """Full stochastic: SMA(raw %K,k_smooth), then SMA(%K,d_smooth)."""
    if length < 1 or len(highs) != len(lows) or len(lows) != len(closes):
        raise ValueError('Positive lookback and equal OHLC series required')
    raw = [None]*len(closes)
    highq, lowq = deque(), deque()
    for i,(high,low,close) in enumerate(zip(highs,lows,closes)):
        if not low <= close <= high:
            raise ValueError('Close outside bar range')
        while highq and highq[0] <= i-length:
            highq.popleft()
        while lowq and lowq[0] <= i-length:
            lowq.popleft()
        while highq and highs[highq[-1]] <= high:
            highq.pop()
        while lowq and lows[lowq[-1]] >= low:
            lowq.pop()
        highq.append(i)
        lowq.append(i)
        if i >= length-1:
            top,bottom = highs[highq[0]],lows[lowq[0]]
            raw[i] = 100*(close-bottom)/(top-bottom) if top > bottom else 50.0
    k = sma(raw,k_smooth)
    return k,sma(k,d_smooth)


def reference_at(highs,lows,closes,index,length,k_smooth,d_smooth):
    """Independent direct-window formula for validation at a selected bar."""
    def raw(j):
        h = max(highs[j-length+1:j+1])
        l = min(lows[j-length+1:j+1])
        return 100*(closes[j]-l)/(h-l) if h > l else 50.0
    def k(j):
        return sum(raw(j-back) for back in range(k_smooth))/k_smooth
    return k(index),sum(k(index-back) for back in range(d_smooth))/d_smooth


@dataclass(frozen=True)
class StochRule:
    length: int = 14
    k_smooth: int = 3
    d_smooth: int = 3
    family: str = 'level'
    minimum: float = 0
    maximum: float = 100
    momentum_bars: int = 0
    momentum_points: float = 0
    above_d: bool = False
    dip_bars: int = 5
    dip_level: float = 20


def populate_features(fs,series):
    for f in fs:
        i,d = f['i'],f['d']
        f['stoch'] = {}
        for config,(ks,ds) in series.items():
            assert ks[i-8] is not None and ds[i-8] is not None
            def aligned(values,j):
                return values[j] if d > 0 else 100-values[j]
            x = dict(k=aligned(ks,i),d=aligned(ds,i),previous=aligned(ks,i-1),
                     previous_d=aligned(ds,i-1),older=aligned(ks,i-2))
            for bars in (1,3,5):
                x['delta_'+str(bars)] = d*(ks[i]-ks[i-bars])
            for bars in (3,5,8):
                x['recent_low_'+str(bars)] = min(aligned(ks,i-j) for j in range(1,bars+1))
            f['stoch'][config] = x


def matches(f,p):
    if p.family == 'none':
        return True
    x = f['stoch'][(p.length,p.k_smooth,p.d_smooth)]
    if x['k'] < p.minimum-EPSILON or x['k'] > p.maximum+EPSILON:
        return False
    if p.momentum_bars:
        delta = x['delta_'+str(p.momentum_bars)]
        if delta <= EPSILON or delta < p.momentum_points-EPSILON:
            return False
    if p.above_d and x['k'] <= x['d']+EPSILON:
        return False
    if p.family == 'cross_d' and not (x['k'] > x['d']+EPSILON and
                                                   x['previous'] <= x['previous_d']+EPSILON):
        return False
    if p.family == 'crossback' and not (x['previous'] < p.minimum-EPSILON and
                                                       x['k'] >= p.minimum-EPSILON):
        return False
    if p.family == 'dip_reclaim' and x['recent_low_'+str(p.dip_bars)] > p.dip_level+EPSILON:
        return False
    if p.family == 'turn' and not (x['k'] > x['previous']+EPSILON and
                                                   x['previous'] <= x['older']+EPSILON):
        return False
    return True


def complexity(p):
    return sum((p.length != 14,p.k_smooth != 3,p.d_smooth != 3,
        p.family not in ('none','level'),p.minimum > 0,p.maximum < 100,
        p.momentum_bars > 0,p.momentum_points > 0,p.above_d))


def candidate_rules():
    rules = set()
    momentum = [(0,0)]+[(b,points) for b in (1,3,5) for points in (0,2)]
    for n,(ks,ds),lo,hi,(bars,points),above in itertools.product(
            PERIODS,SMOOTHING,(0,40,50,60,70),(60,70,80,90,100),momentum,(False,True)):
        if lo < hi:
            rules.add(StochRule(n,ks,ds,'level',lo,hi,bars,points,above))
    for n,(ks,ds),family in itertools.product(PERIODS,SMOOTHING,('cross_d','turn')):
        for lo,hi in ((0,100),(0,80),(40,100),(50,100),(60,100)):
            rules.add(StochRule(n,ks,ds,family,lo,hi))
    for n,(ks,ds),level in itertools.product(PERIODS,SMOOTHING,(20,40,50,60)):
        rules.add(StochRule(n,ks,ds,'crossback',level))
    for n,(ks,ds),window,dip,reclaim in itertools.product(
            PERIODS,SMOOTHING,(3,5,8),(20,40,50),(40,50,60)):
        if reclaim >= dip:
            rules.add(StochRule(n,ks,ds,'dip_reclaim',reclaim,100,0,0,False,window,dip))
    return sorted(rules,key=lambda p:json.dumps(asdict(p),sort_keys=True))


def shortlist(fs,parts,rules,match,complexity_fn,baseline):
    """Replay the original RSI sample/selection policy for both indicators."""
    train = [f for f in fs if f['session'] in parts['development']]
    scan = [(p,score([f for f in train if match(f,p)],parts['development'])) for p in rules]
    scan.append((baseline,score(train,parts['development'])))
    names = {'baseline':baseline}
    for name,minimum,evidence in (('percentage_selective',60,False),('percentage_moderate',120,False),
            ('retain_half_frequency',math.ceil(len(train)*.5),False),
            ('retain_three_quarters',math.ceil(len(train)*.75),False),('evidence_weighted',60,True)):
        pool = [(p,s) for p,s in scan if s['signals'] >= minimum and s['active_days'] >= 8]
        pool.sort(key=lambda x:((x[1]['wilson_low'] if evidence else x[1]['success_rate']),
                                  x[1]['wilson_low'],-complexity_fn(x[0])),reverse=True)
        if pool:
            names[name] = pool[0][0]
    val = [f for f in fs if f['session'] in parts['validation']]
    statistics = {name:score([f for f in val if match(f,p)],parts['validation']) for name,p in names.items()}
    viable = [name for name,s in statistics.items() if s['signals'] >= 20 and s['active_days'] >= 3]
    chosen = max(viable,key=lambda n:(statistics[n]['success_rate'],statistics[n]['wilson_low'],
                                    -complexity_fn(names[n]))) if viable else 'baseline'
    names['selected_candidate'] = names[chosen]
    return names,dict(selected=chosen,rules={n:asdict(p) for n,p in names.items()},
                      validation_scores=statistics),scan


def run(args):
    out = args.output
    out.mkdir(parents=True,exist_ok=True)
    original = json.loads(Path('analysis_output/ema8_optimization_2026_11_11/manifest.json').read_text())
    proof = json.loads(Path('analysis_output/ema8_pattern_relaxation_2026_11_11/verification.json').read_text())
    old_rsi = json.loads(Path('analysis_output/ema8_rsi_2026_11_11/selection_lock.json').read_text())
    data,source = Path(original['dataset']),Path('RangeEMA8Bounce.cs')
    assert hashlib.sha256(data.read_bytes()).hexdigest() == original['sha256'] == proof['dataset_sha256']
    assert hashlib.sha256(source.read_bytes()).hexdigest() == proof['indicator_sha256']
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    days,parts = original['eligible_sessions'],original['partitions']
    assert days == [r['session'] for r in audit if r['eligible']]
    fs = [f for f in engine.make_features(rows,groups,set(days))
          if engine.matches(f,engine.Rule(pattern='any',baseline=True))]
    assert (len(fs),sum(f['outcome'].reason == 'TARGET' for f in fs)) == (1531,1114)
    for f in fs:
        f['target6'] = f['outcome']
        check = classify(rows,f['i'],f['d'],groups[f['session']][-1],12,target_ticks=6)
        assert (check.reason,check.exit_index) == (f['outcome'].reason,f['outcome'].exit_index)
    closes = [r['c'] for r in rows]
    highs,lows = [r['h'] for r in rows],[r['l'] for r in rows]
    rsi.populate_rsi_features(fs,rows,{n:rsi.wilder_rsi(closes,n) for n in rsi.PERIODS})
    configs = [(n,ks,ds) for n in PERIODS for ks,ds in SMOOTHING]
    print('Computing 24 Stochastic configurations; target +6 / failure -12 ticks.',flush=True)
    series = {c:stochastic(highs,lows,closes,*c) for c in configs}
    errors = {}
    for config,(ks,ds) in series.items():
        error = 0
        for f in fs:
            a,b = reference_at(highs,lows,closes,f['i'],*config)
            error = max(error,abs(a-ks[f['i']]),abs(b-ds[f['i']]))
        assert error < 1e-9
        errors[str(config)] = error
    populate_features(fs,series)
    stoch_rules = candidate_rules()
    stoch_names,stoch_lock,stoch_scan = shortlist(fs,parts,stoch_rules,matches,complexity,StochRule(family='none'))
    print('Stochastic',len(stoch_rules),'rules; locked',stoch_lock['selected'],flush=True)
    rsi_rules = rsi.candidate_rules()
    rsi_names,rsi_lock,rsi_scan = shortlist(fs,parts,rsi_rules,rsi.matches,rsi.complexity,rsi.RSIRule(family='none'))
    print('RSI',len(rsi_rules),'rules; locked',rsi_lock['selected'],flush=True)
    assert rsi_lock['rules']['selected_candidate'] == old_rsi['rules']['selected_candidate']
    assert rsi_lock['rules']['percentage_moderate'] == old_rsi['rules']['percentage_moderate']
    assert rsi_lock['rules'] == old_rsi['rules']
    lock = dict(primary_target_ticks=6,failure_ticks=12,stochastic=stoch_lock,rsi_replay=rsi_lock,
        policy='Same as prior RSI study: select percentage profiles with 60/120 development signals on eight days, half/three-quarter frequency profiles and Wilson evidence profile. Choose validation percentage with at least 20 signals on three days. No later fitting.')
    (out/'selection_lock.json').write_text(json.dumps(lock,indent=2)+'\n')
    frozen = {name:rsi.RSIRule(**old_rsi['rules'][key]) for name,key in
              (('RSI28_frozen','selected_candidate'),('RSI7_frozen','percentage_moderate'))}
    entries = {'baseline':fs}
    rules_manifest = {'baseline':dict(family='none')}
    for name,p in frozen.items():
        entries[name] = [f for f in fs if rsi.matches(f,p)]
        rules_manifest[name] = dict(indicator='RSI',selection='frozen from +6 target study',**asdict(p))
    assert len(entries['RSI28_frozen']) == 150 and len(entries['RSI7_frozen']) == 386
    with Path('analysis_output/ema8_rsi_2026_11_11/signals.csv').open() as f:
        cached = list(csv.DictReader(f))
    for name,old_name in (('RSI28_frozen','selected_candidate'),('RSI7_frozen','percentage_moderate')):
        assert {(f['bar'],f['d']) for f in entries[name]} == {
            (int(r['bar']),int(r['direction'])) for r in cached if r['profile'] == old_name}
    for prefix,names,match in (('Stoch',stoch_names,matches),('RSIfit',rsi_names,rsi.matches)):
        for name,p in names.items():
            if name == 'baseline':
                continue
            label = prefix+'_'+name
            entries[label] = [f for f in fs if match(f,p)]
            rules_manifest[label] = dict(indicator=prefix,selection='target-six development/validation',**asdict(p))
    # Fixed conventional controls, not added to the model-selection shortlist.
    for name,p in {
        'standard_slow14_K_above_D':StochRule(above_d=True),
        'standard_slow14_K_rising3':StochRule(momentum_bars=3),
        'standard_slow14_rising3_above_D':StochRule(momentum_bars=3,above_d=True),
        'standard_slow14_cross_D':StochRule(family='cross_d'),
        'standard_slow14_crossback20':StochRule(family='crossback',minimum=20),
        'standard_fast14_rising3_above_D':StochRule(k_smooth=1,momentum_bars=3,above_d=True),
    }.items():
        entries[name] = [f for f in fs if matches(f,p)]
        rules_manifest[name] = dict(indicator='Stochastic',selection='fixed standard comparator',**asdict(p))
    # Test fixed intersections only; do not run a joint two-indicator search.
    stoch_ids = {f['bar'] for f in entries['Stoch_selected_candidate']}
    for name in ('RSI28_frozen','RSI7_frozen','RSIfit_selected_candidate'):
        label = name+'_AND_Stoch_selected'
        entries[label] = [f for f in entries[name] if f['bar'] in stoch_ids]
        rules_manifest[label] = dict(selection='secondary intersection; no joint fitting',components=[name,'Stoch_selected_candidate'])
    summary,daily,ledger,uncertainty,overlap,by_direction = [],[],[],{},[],[]
    populations = {}
    for name,entry in entries.items():
        for target in (6,):
            sig = [{**f,'outcome':f['target'+str(target)]} for f in entry]
            populations[(name,target)] = sig
            for part,period in parts.items():
                subset = [f for f in sig if f['session'] in period]
                summary.append(dict(profile=name,target_ticks=target,failure_ticks=12,period=part,**score(subset,period)))
                for direction in (1,-1):
                    by_direction.append(dict(profile=name,target_ticks=target,period=part,direction=direction,
                        **score([f for f in subset if f['d'] == direction],period)))
            for day in days:
                daily.append(dict(profile=name,target_ticks=target,session=day,
                    **score([f for f in sig if f['session'] == day],[day])))
            for f in sig:
                o,last = f['outcome'],groups[f['session']][-1]
                chosen_stoch = stoch_names['selected_candidate']
                x = f['stoch'][(chosen_stoch.length,chosen_stoch.k_smooth,chosen_stoch.d_smooth)]
                p = rules_manifest[name]
                config = (p['length'],p['k_smooth'],p['d_smooth']) if 'k_smooth' in p else None
                profile_stoch = f['stoch'][config] if config else None
                def raw_profile(key):
                    if profile_stoch is None:
                        return ''
                    return profile_stoch[key] if f['d'] > 0 else 100-profile_stoch[key]
                ledger.append(dict(profile=name,target_ticks=target,failure_ticks=12,session=f['session'],
                    time=f['time'],bar=f['bar'],direction=f['d'],reference_entry=f['entry'],
                    profile_stoch_length=config[0] if config else '',
                    profile_stoch_k_smooth=config[1] if config else '',
                    profile_stoch_d_smooth=config[2] if config else '',
                    profile_stoch_raw_k=raw_profile('k'),profile_stoch_raw_d=raw_profile('d'),
                    profile_stoch_previous_raw_k=raw_profile('previous'),
                    profile_stoch_previous_raw_d=raw_profile('previous_d'),
                    selected_stoch_raw_k=x['k'] if f['d'] > 0 else 100-x['k'],
                    selected_stoch_raw_d=x['d'] if f['d'] > 0 else 100-x['d'],
                    raw_RSI28=f['raw_28'],raw_RSI7=f['raw_7'],classification=o.reason,
                    classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                    session_close_distance_ticks=f['d']*(rows[last]['c']-f['entry'])/.25
                        if o.reason == 'SESSION_CLOSE' else ''))
    for target in (6,):
        for name in entries:
            for reference in ('baseline','RSI28_frozen','RSI7_frozen','RSIfit_selected_candidate'):
                key = f'{target}_{name}_minus_{reference}'
                uncertainty[key] = {}
                for part in ('all_clean','test'):
                    a = [f for f in populations[(reference,target)] if f['session'] in parts[part]]
                    b = [f for f in populations[(name,target)] if f['session'] in parts[part]]
                    uncertainty[key][part] = rate_bootstrap(a,b,parts[part]) if a and b else None
        for reference in ('RSI28_frozen','RSI7_frozen','RSIfit_selected_candidate'):
            other = {f['bar'] for f in entries[reference]}
            for group in ('both','Stoch_only','RSI_only','neither'):
                chosen = [f for f in populations[('baseline',target)] if {
                    (True,True):'both',(True,False):'Stoch_only',
                    (False,True):'RSI_only',(False,False):'neither'}[(f['bar'] in stoch_ids,f['bar'] in other)] == group]
                for part,period in parts.items():
                    overlap.append(dict(reference=reference,target_ticks=target,group=group,period=part,
                        **score([f for f in chosen if f['session'] in period],period)))
    uncertainty['6_Stoch_selected_candidate_minus_RSIfit_retain_half_frequency'] = {
        part:rate_bootstrap(
            [f for f in populations[('RSIfit_retain_half_frequency',6)] if f['session'] in parts[part]],
            [f for f in populations[('Stoch_selected_candidate',6)] if f['session'] in parts[part]],parts[part])
        for part in ('all_clean','test')}
    installed_root = Path('/mnt/c/ProgramData/TS Support/MultiCharts .NET64 Special Edition/StudyServer/Techniques/CS')
    installed = {name:str(installed_root/name) for name in ('Stochastic_Fast.Indicator.CS','Stochastic_Slow.Indicator.CS')}
    manifest = dict(dataset=str(data),dataset_sha256=original['sha256'],indicator_sha256=proof['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        helper_sha256={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in
            (Path(engine.__file__),Path(rsi.__file__),Path('tools/compare_ema8_failure_distances.py'),
             Path('tools/optimize_ema8_signal_quality.py'))},
        primary_target_ticks=6,failure_ticks=12,tick_size=.25,
        range_bar_ticks=6,primary_target_points=1.5,entry_window='06:30 inclusive to 14:00 exclusive chart/Pacific time',
        classification='Independent signal-close entries; subsequent bars only until target, failure or session close. Unresolved separate and retained in percentage denominator. No P&L ranking.',
        stochastic_definition='Raw K=100*(close-lowest low N)/(highest high N-lowest low N), including current bar. K=SMA(raw K,k_smooth); D=SMA(K,d_smooth). Zero high-low span=50. Short features oriented as 100-K,100-D.',
        periods=PERIODS,smoothing=SMOOTHING,stochastic_rules_tested=len(stoch_rules),rsi_rules_tested=len(rsi_rules),
        numerical_reference_max_error=errors,installed_studies=installed,
        installed_study_sha256={name:hashlib.sha256(Path(path).read_bytes()).hexdigest() for name,path in installed.items()},
        installed_defaults='Fast/slow study defaults N14, smoothing lengths3/3, smoothingtype1; native function not executed point-for-point. Research uses explicitly specified SMA-of-ratios full stochastic.',
        formula_references=['https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/fast-stochastic',
                            'https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/slow-stochastic'],
        partitions=parts,selection=lock,profile_rules=rules_manifest,uncertainty_difference_pp_95=uncertainty,
        notes=['Same previously examined 27 sessions and source exclusions; later six days are not a fresh holdout.',
               'Current EMA8/24 entries fixed; no EMA50, candle pattern, tail minimum, or EMA-length tuning.',
               'All model selection and reporting use target six, with earlier16 development and next5 validation. No eight/twelve-tick target.',
               'Frozen RSI controls preserve previous entry IDs. Replayed RSI selection exactly reproduces previous chosen/selective and moderate rules; same sample/selection policy as Stochastic.',
               'Stochastic and RSI search spaces differ; intervals are descriptive and not corrected for multiple testing or reused dates.',
               'RSI+Stochastic intersections are secondary comparisons without joint parameter optimization.',
               'Native Stochastic/RSI function parity not claimed; mathematical formulas explicitly defined and tested.',
               'No production indicator or trading code changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    for name,records in (('summary',summary),('daily',daily),('signals',ledger),('overlap',overlap),('direction',by_direction)):
        engine.write_csv(out/(name+'.csv'),records)
    for name,scan in (('stochastic',stoch_scan),('rsi',rsi_scan)):
        engine.write_csv(out/(name+'_development_scan.csv'),[dict(**asdict(p),**s) for p,s in scan])
    engine.write_csv(out/'features.csv',[dict(bar=f['bar'],time=f['time'],session=f['session'],direction=f['d'],
        length=n,k_smooth=ks,d_smooth=ds,**x) for f in fs for (n,ks,ds),x in f['stoch'].items()])
    report(out,manifest,summary)
    print((out/'report.md').read_text())


def report(out,m,summary):
    lines = ['# Stochastic versus RSI on the current EMA8 bounce','',
        '**Classification: +6 ticks before −12 ticks. Same 27 clean MESZ26 sessions; 06:30–14:00.**','',
        'Six ticks = 1.5 MES points; chart range remains six ticks. '
        'Current 8/24 EMA entry rules are fixed. Independent entries, no P&L ranking, no earlier time horizon. '
        'Unresolved session-close signals remain separate and in the denominator.','',
        f"Development tested {m['stochastic_rules_tested']:,} Stochastic rules and {m['rsi_rules_tested']:,} RSI rules. "
        'Both use the same sample floors and chronological selection policy. Existing RSI28/RSI7 rules are also frozen controls.','']
    profiles = ['baseline','RSI28_frozen','RSI7_frozen','standard_slow14_cross_D','RSIfit_selected_candidate',
        'RSIfit_retain_half_frequency',
        'Stoch_selected_candidate','Stoch_percentage_selective','Stoch_percentage_moderate',
        'Stoch_retain_half_frequency','Stoch_retain_three_quarters',
        'RSI28_frozen_AND_Stoch_selected','RSI7_frozen_AND_Stoch_selected','RSIfit_selected_candidate_AND_Stoch_selected']
    for target in (6,):
        lines += [f'## Target +{target} / failure −12 ticks','',
            '| Confirmation | Successes/signals | Failures | Unresolved | Success % | Signals/day | Later six-day successes/signals | Later % |',
            '|---|---:|---:|---:|---:|---:|---:|---:|']
        for name in profiles:
            a = next(s for s in summary if s['profile'] == name and s['target_ticks'] == target and s['period'] == 'all_clean')
            later = next(s for s in summary if s['profile'] == name and s['target_ticks'] == target and s['period'] == 'test')
            lines.append(f"| {name} | {a['successes']}/{a['signals']} | {a['failures']} | {a['unresolved']} | "
                f"{100*a['success_rate']:.2f} | {a['signals_per_day']:.2f} | {later['successes']}/{later['signals']} | {100*later['success_rate']:.2f} |")
    lines += ['', '## Selected rules','']
    for name in ('Stoch_selected_candidate','standard_slow14_cross_D','Stoch_percentage_moderate','RSIfit_selected_candidate'):
        lines += [f'### {name}','','```json',json.dumps(m['profile_rules'][name],indent=2),'```','']
    lines += ['All thresholds use direction-aligned values: raw K/RSI for longs and 100−raw for shorts. '
        'Momentum requires a strictly positive change and, where specified, a minimum point increase. '
        'above_d requires K>D for longs and K<D for shorts at the signal close. Smoothing is SMA; '
        'dip/reclaim only examines preceding bars. Family level means no extra cross/turn event is imposed.','',
        '## Primary chronological comparison','',
        '| Period | Confirmation | Successes/signals | Success % |',
        '|---|---|---:|---:|']
    for part in ('development','validation','test'):
        for name in ('baseline','RSI28_frozen','RSI7_frozen','standard_slow14_cross_D','RSIfit_selected_candidate','Stoch_selected_candidate'):
            s = next(s for s in summary if s['profile'] == name and s['target_ticks'] == 6 and s['period'] == part)
            lines.append(f"| {part} | {name} | {s['successes']}/{s['signals']} | {100*s['success_rate']:.2f} |")
    lines += ['', '## Standard Stochastic controls (+6/−12)','',
        '| Condition | Successes/signals | Success % | Signals/day | Later % |',
        '|---|---:|---:|---:|---:|']
    for s in summary:
        if s['profile'].startswith('standard_') and s['target_ticks'] == 6 and s['period'] == 'all_clean':
            later = next(r for r in summary if r['profile'] == s['profile'] and r['target_ticks'] == 6 and r['period'] == 'test')
            overall_rate = f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'
            later_rate = f"{100*later['success_rate']:.2f}" if later['signals'] else 'n/a'
            lines.append(f"| {s['profile']} | {s['successes']}/{s['signals']} | {overall_rate} | "
                         f"{s['signals_per_day']:.2f} | {later_rate} |")
    lines += ['', '## Small-sample standard crossover finding','',
        'The fixed standard 14/3/3 slow-Stochastic cross condition was specified as a conventional control '
        'before the search ran. It confirms an existing long EMA8 signal when smoothed K crosses from '
        'at/below D on the preceding bar to strictly above D now; reverse for shorts. '
        'No 20/80 or other level requirement is imposed. It is a crossing event, not merely K remaining above D.','',
        'This is not the winner of the sample-guarded search: only 25 development signals and nine validation '
        'signals fall below that search’s minimums of 60 and 20. Its favorable results remain exploratory '
        'and do not demonstrate a stable 90% rate. It is reported because percentage, rather than total signal '
        'count, is the user’s primary objective.','',
        'Crossover-minus-frozen-RSI28 paired day-bootstrap intervals:']
    for part in ('all_clean','test'):
        ci = m['uncertainty_difference_pp_95']['6_standard_slow14_cross_D_minus_RSI28_frozen'][part]
        lines.append(f'- {part}: {ci[0]:+.2f} to {ci[1]:+.2f} percentage points.')
    lines += ['', '## Exploratory uncertainty','',
        'Selected Stochastic minus comparator success rate, paired day-bootstrap 95% intervals in percentage points. '
        'These do not correct for model selection, differing search spaces, or repeated reuse of the dates.','',
        '| Comparator | All 27 days | Later six days |','|---|---:|---:|']
    for name in ('baseline','RSI28_frozen','RSI7_frozen','RSIfit_selected_candidate','RSIfit_retain_half_frequency'):
        ci = m['uncertainty_difference_pp_95']['6_Stoch_selected_candidate_minus_'+name]
        def interval(value):
            return f'{value[0]:+.2f} to {value[1]:+.2f}' if value else 'n/a'
        lines.append(f"| {name} | {interval(ci['all_clean'])} | {interval(ci['test'])} |")
    lines += ['', '## Method and limitations','',m['selection']['policy'],'',
        'Only six-tick success outcomes select settings. '
        'Frozen RSI28 and RSI7 preserve previous selection; replaying the RSI search verifies the same selection policy. '
        'The two search spaces are not identical, so this is not a proof that one entire indicator family dominates.','',
        'Fast stochastic uses K smoothing1; slow/full uses K smoothing3 or5. D smoothing3 or5. '
        'Raw K uses the close relative to trailing highs/lows, including the current bar. '
        '[Fast stochastic formula](https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/fast-stochastic); '
        '[slow stochastic explanation](https://www.fidelity.com/learning-center/trading-investing/technical-analysis/technical-indicator-guide/slow-stochastic). '
        'Installed MultiCharts study defaults were inspected; underlying native function value parity is not claimed. '
        'Research uses the explicit SMA formula recorded in the manifest and independent direct-window checks.','',
        'All sessions were previously studied. The later check is not a fresh untouched holdout. '
        'Intersections of RSI and Stochastic are secondary fixed-rule comparisons, not a new joint optimization. '
        'Confirmation filters can only remove baseline signals; they do not create extra entries.','',
        '## Reproduce','', '```bash',f'python3 tools/study_ema8_stochastic.py --output {out}','```','',
        'Files: `summary.csv`, `daily.csv`, `signals.csv`, `direction.csv`, `overlap.csv`, `features.csv`, '
        'both development scans, `selection_lock.json`, and `manifest.json`. No production indicator code changed.']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_stochastic_2026_11_11'))
    run(p.parse_args())
