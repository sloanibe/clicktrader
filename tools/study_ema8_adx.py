#!/usr/bin/env python3
"""ADX/DMI versus frozen RSI on the current EMA8 bounce: +6/-12 ticks."""
import argparse
import csv
import hashlib
import itertools
import json
import math
from dataclasses import asdict, dataclass
from pathlib import Path

import optimize_ema8_bounce as engine
import study_ema8_rsi as rsi
from optimize_ema8_signal_quality import score, rate_bootstrap
from study_ema8_stochastic import shortlist

PERIODS = (5,7,9,14,21,28)
EPSILON = 1e-10


def movements(highs,lows,closes):
    if not len(highs) == len(lows) == len(closes):
        raise ValueError('Equal OHLC lengths required')
    if any(not l <= c <= h for h,l,c in zip(highs,lows,closes)):
        raise ValueError('Close outside bar range')
    tr,plus,minus = [],[],[]
    for i in range(1,len(closes)):
        up,down = highs[i]-highs[i-1],lows[i-1]-lows[i]
        plus.append(up if up > 0 and up > down else 0.0)
        minus.append(down if down > 0 and down > up else 0.0)
        tr.append(max(highs[i]-lows[i],abs(highs[i]-closes[i-1]),abs(lows[i]-closes[i-1])))
    return tr,plus,minus


def adx_dmi(highs,lows,closes,length):
    """Wilder initial N-change means, 1/N smoothing, first ADX at 2N-1."""
    if length < 1:
        raise ValueError('Positive ADX length required')
    tr,plus,minus = movements(highs,lows,closes)
    n = len(closes)
    out = {key:[None]*n for key in ('adx','plus','minus','dx')}
    if n <= length:
        return out
    atr,p,m = [math.fsum(x[:length])/length for x in (tr,plus,minus)]
    for i in range(length,n):
        if i > length:
            atr = (atr*(length-1)+tr[i-1])/length
            p = (p*(length-1)+plus[i-1])/length
            m = (m*(length-1)+minus[i-1])/length
        out['plus'][i] = 100*p/atr if atr else 0.0
        out['minus'][i] = 100*m/atr if atr else 0.0
        out['dx'][i] = 100*abs(p-m)/(p+m) if p+m else 0.0
        if i == 2*length-1:
            out['adx'][i] = math.fsum(out['dx'][length:i+1])/length
        elif i >= 2*length:
            out['adx'][i] = (out['adx'][i-1]*(length-1)+out['dx'][i])/length
    return out


def adx_reference(highs,lows,closes,length):
    """Independent smoothed sums and signed-DI calculation for full replay."""
    n = len(closes)
    out = {key:[None]*n for key in ('adx','plus','minus','dx')}
    if n <= length:
        return out
    raw = []
    for i in range(1,n):
        a,b = highs[i]-highs[i-1],lows[i-1]-lows[i]
        pos = max(a,0) if a > b else 0
        neg = max(b,0) if b > a else 0
        raw.append((max(highs[i],closes[i-1])-min(lows[i],closes[i-1]),pos,neg))
    sm = [sum(t[k] for t in raw[:length]) for k in range(3)]
    for i in range(length,n):
        if i > length:
            sm = [v-v/length+raw[i-1][k] for k,v in enumerate(sm)]
        out['plus'][i] = 100*sm[1]/sm[0] if sm[0] else 0
        out['minus'][i] = 100*sm[2]/sm[0] if sm[0] else 0
        total = out['plus'][i]+out['minus'][i]
        out['dx'][i] = 100*abs(out['plus'][i]-out['minus'][i])/total if total else 0
        if i == 2*length-1:
            out['adx'][i] = sum(out['dx'][length:i+1])/length
        elif i >= 2*length:
            previous = out['adx'][i-1]
            out['adx'][i] = previous+(out['dx'][i]-previous)/length
    return out


def populate_features(fs,series):
    for f in fs:
        i,d = f['i'],f['d']
        f['adx'] = {}
        for length,s in series.items():
            assert i >= 10*length and s['adx'][i-5] is not None
            lead = lambda j:d*(s['plus'][j]-s['minus'][j])
            x = dict(value=s['adx'][i],previous=s['adx'][i-1],older=s['adx'][i-2],
                     plus=s['plus'][i],minus=s['minus'][i],lead=lead(i),previous_lead=lead(i-1))
            for bars in (1,3,5):
                x['change_'+str(bars)] = s['adx'][i]-s['adx'][i-bars]
                x['di_change_'+str(bars)] = lead(i)-lead(i-bars)
            f['adx'][length] = x


@dataclass(frozen=True)
class ADXRule:
    length: int = 14
    family: str = 'level'
    minimum: float = 0
    maximum: float = 100
    change_bars: int = 0
    change_sign: int = 1
    change_points: float = 0
    di_minimum: float | None = None
    di_change_bars: int = 0
    di_change_points: float = 0


def matches(f,p):
    if p.family == 'none':
        return True
    x = f['adx'][p.length]
    if x['value'] < p.minimum-EPSILON or x['value'] > p.maximum+EPSILON:
        return False
    if p.change_bars:
        change = p.change_sign*x['change_'+str(p.change_bars)]
        if change <= EPSILON or change < p.change_points-EPSILON:
            return False
    if p.di_minimum is not None and (x['lead'] <= EPSILON or x['lead'] < p.di_minimum-EPSILON):
        return False
    if p.di_change_bars:
        change = x['di_change_'+str(p.di_change_bars)]
        if change <= EPSILON or change < p.di_change_points-EPSILON:
            return False
    if p.family == 'turn_up' and not (x['value'] > x['previous']+EPSILON and x['previous'] <= x['older']+EPSILON):
        return False
    if p.family == 'turn_down' and not (x['value'] < x['previous']-EPSILON and x['previous'] >= x['older']-EPSILON):
        return False
    if p.family == 'cross_adx' and not (x['previous'] < p.minimum-EPSILON and x['value'] >= p.minimum-EPSILON):
        return False
    if p.family == 'di_cross' and not (x['lead'] > EPSILON and x['previous_lead'] <= EPSILON):
        return False
    return True


def complexity(p):
    return sum((p.length != 14,p.family not in ('none','level'),p.minimum > 0,p.maximum < 100,
                p.change_bars > 0,p.change_points > 0,p.di_minimum is not None,
                p.di_minimum is not None and p.di_minimum > 0,p.di_change_bars > 0))


def candidate_rules():
    changes = [(0,1,0)]+[(b,s,p) for b in (1,3,5) for s in (1,-1) for p in (0,2)]
    rules = set()
    for n,lo,hi,(bars,sign,points),di in itertools.product(
            PERIODS,(0,15,20,25,30,40,50),(30,40,50,60,80,100),changes,(None,0,5,10)):
        if lo < hi:
            rules.add(ADXRule(n,'level',lo,hi,bars,sign,points,di))
    for n,lo,di,(bars,sign,points),db,dp in itertools.product(
            PERIODS,(0,20,25,30),(0,5),((0,1,0),(1,1,0),(3,1,0)),(1,3),(0,2)):
        rules.add(ADXRule(n,'level',lo,100,bars,sign,points,di,db,dp))
    for n,lo,di,family in itertools.product(PERIODS,(0,20,25,30,40),(None,0),('turn_up','turn_down')):
        rules.add(ADXRule(n,family,lo,100,di_minimum=di))
    for n,lo,di in itertools.product(PERIODS,(15,20,25,30,40),(None,0)):
        rules.add(ADXRule(n,'cross_adx',lo,100,di_minimum=di))
    for n,lo in itertools.product(PERIODS,(0,20,25,30)):
        rules.add(ADXRule(n,'di_cross',lo,100,di_minimum=0))
    return sorted(rules,key=lambda p:json.dumps(asdict(p),sort_keys=True))


def run(args):
    out = args.output
    out.mkdir(parents=True,exist_ok=True)
    parent = json.loads(Path('analysis_output/ema8_optimization_2026_11_11/manifest.json').read_text())
    proof = json.loads(Path('analysis_output/ema8_pattern_relaxation_2026_11_11/verification.json').read_text())
    old_rsi = json.loads(Path('analysis_output/ema8_rsi_2026_11_11/selection_lock.json').read_text())
    data,source = Path(parent['dataset']),Path('RangeEMA8Bounce.cs')
    assert hashlib.sha256(data.read_bytes()).hexdigest() == parent['sha256'] == proof['dataset_sha256']
    assert hashlib.sha256(source.read_bytes()).hexdigest() == proof['indicator_sha256']
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    days,parts = parent['eligible_sessions'],parent['partitions']
    assert days == [r['session'] for r in audit if r['eligible']]
    fs = [f for f in engine.make_features(rows,groups,set(days))
          if engine.matches(f,engine.Rule(pattern='any',baseline=True))]
    assert (len(fs),sum(f['outcome'].reason == 'TARGET' for f in fs)) == (1531,1114)
    h,l,c = ([r[key] for r in rows] for key in ('h','l','c'))
    series = {n:adx_dmi(h,l,c,n) for n in PERIODS}
    errors = {}
    for n,s in series.items():
        ref = adx_reference(h,l,c,n)
        error = max(abs(v-ref[key][i]) for key,values in s.items() for i,v in enumerate(values) if v is not None)
        assert error < 1e-9,error
        assert all(v is None or -EPSILON <= v <= 100+EPSILON for values in s.values() for v in values)
        errors[n] = error
    populate_features(fs,series)
    rsi.populate_rsi_features(fs,rows,{n:rsi.wilder_rsi(c,n) for n in (7,28)})
    rules = candidate_rules()
    pure = [p for p in rules if p.di_minimum is None and not p.di_change_bars and p.family != 'di_cross']
    directional = [p for p in rules if p.di_minimum is not None]
    print('ADX-only rules',len(pure),'ADX+DMI rules',len(directional),flush=True)
    searches,locks,scans = {},{},{}
    for family,pool in (('ADX',pure),('ADX_DMI',directional)):
        names,lock,scan = shortlist(fs,parts,pool,matches,complexity,ADXRule(family='none'))
        searches[family],locks[family],scans[family] = names,lock,scan
        print(family,'locked',lock['selected'],asdict(names['selected_candidate']),flush=True)
    (out/'selection_lock.json').write_text(json.dumps(locks,indent=2)+'\n')
    entries,rules_manifest = {'baseline':fs},{'baseline':dict(family='none')}
    for name,key in (('RSI28','selected_candidate'),('RSI7','percentage_moderate'),
                     ('RSI_half_frequency','retain_half_frequency'),('RSI_three_quarters','retain_three_quarters')):
        p = rsi.RSIRule(**old_rsi['rules'][key])
        entries[name] = [f for f in fs if rsi.matches(f,p)]
        rules_manifest[name] = dict(indicator='RSI',selection='frozen prior six-tick study',**asdict(p))
    with Path('analysis_output/ema8_rsi_2026_11_11/signals.csv').open() as f:
        cached = list(csv.DictReader(f))
    for name,key in (('RSI28','selected_candidate'),('RSI7','percentage_moderate'),
                     ('RSI_half_frequency','retain_half_frequency'),('RSI_three_quarters','retain_three_quarters')):
        assert {(f['bar'],f['d']) for f in entries[name]} == {
            (int(r['bar']),int(r['direction'])) for r in cached if r['profile'] == key}
    for family,names in searches.items():
        for name,p in names.items():
            if name == 'baseline':
                continue
            label = family+'_'+name
            entries[label] = [f for f in fs if matches(f,p)]
            rules_manifest[label] = dict(indicator=family,selection='development/validation',**asdict(p))
    presets = {
        'standard_ADX14_ge20':ADXRule(minimum=20),
        'standard_ADX14_ge25':ADXRule(minimum=25),
        'standard_ADX14_ge30':ADXRule(minimum=30),
        'standard_ADX14_rising1':ADXRule(change_bars=1),
        'standard_ADX14_rising3':ADXRule(change_bars=3),
        'standard_ADX14_ge25_rising1':ADXRule(minimum=25,change_bars=1),
        'standard_ADX14_turn_up':ADXRule(family='turn_up'),
        'standard_DMI14_aligned':ADXRule(di_minimum=0),
        'standard_ADX14_ge20_DMI':ADXRule(minimum=20,di_minimum=0),
        'standard_ADX14_ge25_DMI':ADXRule(minimum=25,di_minimum=0),
        'standard_ADX14_ge25_rising1_DMI':ADXRule(minimum=25,change_bars=1,di_minimum=0),
        'standard_DMI14_cross_ADX20':ADXRule(family='di_cross',minimum=20,di_minimum=0),
    }
    for name,p in presets.items():
        entries[name] = [f for f in fs if matches(f,p)]
        rules_manifest[name] = dict(indicator='ADX/DMI',selection='fixed conventional comparator',**asdict(p))
    for name in ('RSI28','RSI7'):
        for family in ('ADX','ADX_DMI'):
            label = name+'_AND_'+family
            p = searches[family]['selected_candidate']
            entries[label] = [f for f in entries[name] if matches(f,p)]
            rules_manifest[label] = dict(selection='fixed intersection, no joint fitting',components=[name,family+'_selected_candidate'])
    summary,daily,ledger,directions,overlap = [],[],[],[],[]
    for name,sig in entries.items():
        for part,period in parts.items():
            sub = [f for f in sig if f['session'] in period]
            summary.append(dict(profile=name,target_ticks=6,failure_ticks=12,period=part,**score(sub,period)))
            for d in (1,-1):
                directions.append(dict(profile=name,period=part,direction=d,**score([f for f in sub if f['d'] == d],period)))
        for day in days:
            daily.append(dict(profile=name,session=day,**score([f for f in sig if f['session'] == day],[day])))
        for f in sig:
            p = rules_manifest[name]
            n = p['length'] if p.get('indicator') in ('ADX','ADX_DMI','ADX/DMI') else None
            x = f['adx'][n] if n else None
            o,last = f['outcome'],groups[f['session']][-1]
            ledger.append(dict(profile=name,target_ticks=6,failure_ticks=12,session=f['session'],time=f['time'],
                bar=f['bar'],direction=f['d'],reference_entry=f['entry'],adx_length=n or '',
                adx=x['value'] if x else '',di_plus=x['plus'] if x else '',di_minus=x['minus'] if x else '',
                aligned_di_lead=x['lead'] if x else '',adx_change1=x['change_1'] if x else '',
                adx_change3=x['change_3'] if x else '',adx_change5=x['change_5'] if x else '',
                raw_RSI28=f['raw_28'],raw_RSI7=f['raw_7'],classification=o.reason,
                classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                session_close_distance_ticks=f['d']*(rows[last]['c']-f['entry'])/.25 if o.reason == 'SESSION_CLOSE' else ''))
    uncertainty = {}
    for name in entries:
        for reference in ('baseline','RSI28','RSI7','RSI_half_frequency'):
            uncertainty[name+'_minus_'+reference] = {}
            for part in ('all_clean','test'):
                a = [f for f in entries[reference] if f['session'] in parts[part]]
                b = [f for f in entries[name] if f['session'] in parts[part]]
                enough = all(len(s) >= 20 and len({f['session'] for f in s}) >= 5 for s in (a,b))
                uncertainty[name+'_minus_'+reference][part] = rate_bootstrap(a,b,parts[part]) if enough else None
    for family in ('ADX','ADX_DMI'):
        selected = {f['bar'] for f in entries[family+'_selected_candidate']}
        for reference in ('RSI28','RSI7'):
            other = {f['bar'] for f in entries[reference]}
            for category in ('both','ADX_only','RSI_only','neither'):
                chosen = [f for f in fs if {(True,True):'both',(True,False):'ADX_only',
                    (False,True):'RSI_only',(False,False):'neither'}[(f['bar'] in selected,f['bar'] in other)] == category]
                for part,period in parts.items():
                    overlap.append(dict(adx_family=family,reference=reference,group=category,period=part,
                        **score([f for f in chosen if f['session'] in period],period)))
    installed = Path('/mnt/c/ProgramData/TS Support/MultiCharts .NET64 Special Edition/StudyServer/Techniques/CS')
    manifest = dict(dataset=str(data),dataset_sha256=parent['sha256'],indicator_sha256=proof['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        helper_sha256={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in
            (Path(engine.__file__),Path(rsi.__file__),Path('tools/study_ema8_stochastic.py'),Path('tools/optimize_ema8_signal_quality.py'))},
        target_ticks=6,failure_ticks=12,tick_size=.25,range_bar_ticks=6,
        entry_window='06:30 inclusive to 14:00 exclusive chart timestamps, assumed Pacific local time',
        objective='Success percentage of independent signal-close entries; subsequent bars until target, failure or session close. Unresolved separate and in denominator. No P&L ranking.',
        adx_definition='Strict Wilder directional movement: ties zero both; true range includes previous close. Initial N-change means, then 1/N smoothing. DI=100*smoothedDM/smoothedTR. DX=100*abs(DIplus-DIminus)/(DIplus+DIminus). First ADX at index2N-1 is mean of first N DX, then 1/N smoothing. Zero TR or DI sum returns0.',
        direction='ADX and ADX changes are NOT direction-signed. Only DI lead and DI changes are aligned with long/short direction.',
        periods=PERIODS,adx_only_rules=len(pure),adx_dmi_rules=len(directional),numerical_reference_max_error=errors,
        installed_study_sha256={name:hashlib.sha256((installed/name).read_bytes()).hexdigest() for name in ('ADX.Indicator.CS','DMI.Indicator.CS')},
        native_platform_parity='Installed study defaults length14 inspected. Underlying native ADX/DirMovement functions not executed point-for-point; explicit Wilder research formula only.',
        calculation_references=['https://toslc.thinkorswim.com/center/reference/Tech-Indicators/studies-library/C-D/DMI.html',
            'https://chartschool.stockcharts.com/table-of-contents/technical-indicators-and-overlays/technical-indicators/average-directional-index-adx'],
        partitions=parts,selection=locks,profile_rules=rules_manifest,uncertainty_difference_pp_95=uncertainty,
        notes=['Same previously examined 27 clean MESZ26 sessions; later six days are not a fresh holdout.',
               'Current 8/24 bounce rules and original frozen RSI filters retained; no EMA50 or entry/exit-code changes.',
               'ADX-only and ADX+DMI searches use the same 60/120 development and20 validation sample policy as prior RSI/Stochastic studies, including frequency/evidence profiles.',
               'Changes are net across 1/3/5 bars, not a requirement for monotonic intermediate movements. Rising and falling strength both tested.',
               'Indicators computed continuously across exported overnight history; no evening entries.',
               'RSI intersections are secondary fixed-rule comparisons with no joint optimization.',
               'Day-bootstrap intervals require at least20 signals on five days in both groups; suppressed for smaller samples. They do not correct for scanning many rules or repeated data reuse.',
               'Native platform indicator values must be checked before implementation. No production files changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    for name,records in (('summary',summary),('daily',daily),('signals',ledger),('direction',directions),('overlap',overlap)):
        engine.write_csv(out/(name+'.csv'),records)
    for family,scan in scans.items():
        engine.write_csv(out/(family.lower()+'_development_scan.csv'),[dict(**asdict(p),**s) for p,s in scan])
    engine.write_csv(out/'features.csv',[dict(session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],length=n,**x)
        for f in fs for n,x in f['adx'].items()])
    report(out,manifest,summary)
    print((out/'report.md').read_text())


def report(out,m,summary):
    lines = ['# ADX/DMI versus RSI on the current EMA8 bounce','',
        '**Success +6 ticks before failure −12 ticks; independent signal-close entries, no P&L ranking.**','',
        'Same 27 clean MESZ26 sessions, 06:30–14:00 chart/Pacific timestamps. Current 8/24 bounce rules fixed; no EMA50. '
        'Unresolved at session close remain in the primary percentage denominator.','',
        f"Tested {m['adx_only_rules']:,} ADX-only rules and {m['adx_dmi_rules']:,} ADX+DMI rules. "
        'ADX strength is directionless. DMI confirms direction separately. RSI controls preserve the prior selected entries.','']
    names = ['baseline','RSI28','RSI7','RSI_half_frequency','ADX_selected_candidate','ADX_DMI_selected_candidate',
        'ADX_percentage_selective','ADX_percentage_moderate','ADX_DMI_percentage_selective','ADX_DMI_percentage_moderate',
        'ADX_retain_half_frequency','ADX_DMI_retain_half_frequency',
        'RSI28_AND_ADX','RSI28_AND_ADX_DMI','RSI7_AND_ADX','RSI7_AND_ADX_DMI']
    lines += ['| Confirmation | Successes/signals | Failures | Unresolved | Success % | Signals/day | Later successes/signals | Later % |',
              '|---|---:|---:|---:|---:|---:|---:|---:|']
    def row(name,part):
        return next(s for s in summary if s['profile'] == name and s['period'] == part)
    def pct(s):
        return f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'
    for name in names:
        a,t = row(name,'all_clean'),row(name,'test')
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {a['failures']} | {a['unresolved']} | "
            f"{pct(a)} | {a['signals_per_day']:.2f} | {t['successes']}/{t['signals']} | {pct(t)} |")
    lines += ['', '## Locked rules','']
    for name in ('ADX_selected_candidate','ADX_DMI_selected_candidate'):
        lines += [f'### {name}','','```json',json.dumps(m['profile_rules'][name],indent=2),'```','']
    lines += ['minimum/maximum are inclusive ADX levels. Nonzero change_bars requires a strictly positive '
        'change after multiplication by change_sign (+1 rising, −1 falling), and at least change_points. '
        'di_minimum=null disables DI direction filtering; otherwise aligned DI lead must be positive and at least '
        'the specified number of DI points. DI change requires increasing aligned DI lead. ADX itself is never '
        'multiplied by trade direction.','',
        '## Chronological consistency','', '| Period | Confirmation | Successes/signals | Success % |',
        '|---|---|---:|---:|']
    for part in ('development','validation','test'):
        for name in ('baseline','RSI28','RSI7','ADX_selected_candidate','ADX_DMI_selected_candidate'):
            a = row(name,part)
            lines.append(f"| {part} | {name} | {a['successes']}/{a['signals']} | {pct(a)} |")
    lines += ['', '## Fixed conventional controls','',
        '| Confirmation | Successes/signals | Success % | Signals/day | Later % |','|---|---:|---:|---:|---:|']
    for name in m['profile_rules']:
        if name.startswith('standard_'):
            a,t = row(name,'all_clean'),row(name,'test')
            lines.append(f"| {name} | {a['successes']}/{a['signals']} | {pct(a)} | {a['signals_per_day']:.2f} | {pct(t)} |")
    lines += ['', '## Exploratory improvement intervals','',
        'Paired day-bootstrap 95% success-rate difference in percentage points. These intervals do not adjust '
        'for model selection or repeated data use. Intervals require at least 20 signals on five active days '
        'in each group; n/a marks samples below those minimums. In particular, a 1/1 intersection is not '
        'evidence of a reliable 100% filter.','',
        '| Candidate | Comparator | All 27 days | Later six days |','|---|---|---:|---:|']
    for name in ('ADX_selected_candidate','ADX_DMI_selected_candidate','RSI28_AND_ADX','RSI28_AND_ADX_DMI'):
        for reference in ('baseline','RSI28','RSI7'):
            ci = m['uncertainty_difference_pp_95'][name+'_minus_'+reference]
            def interval(value):
                return f'{value[0]:+.2f} to {value[1]:+.2f}' if value else 'n/a'
            lines.append(f"| {name} | {reference} | {interval(ci['all_clean'])} | {interval(ci['test'])} |")
    lines += ['', '## Method and limits','',
        'Each family uses the same earlier16/next5/later6 partition and sample policy as the prior RSI study. '
        'Earlier development selects 60/120-entry percentage, half/three-quarter frequency and Wilson profiles '
        'across at least eight active days. Validation chooses among these fixed candidates with at least20 '
        'entries on three days. Later outcomes do not select settings. All dates were already examined; '
        'the later check is not fresh holdout. RSI intersections are secondary, with no joint parameter search.','',
        'Wilder ADX and DMI use current/past high-low-close data only. Strict competing directional movement '
        'sets both values to zero on ties. Initial means cover N changes; subsequent smoothing uses1/N. '
        'Independent smoothed-sum replay validates the calculation. Installed study defaults were inspected, '
        'but native platform function parity is not claimed. '
        '[Platform DMI description](https://toslc.thinkorswim.com/center/reference/Tech-Indicators/studies-library/C-D/DMI.html); '
        '[ADX calculation and smoothing](https://chartschool.stockcharts.com/table-of-contents/technical-indicators-and-overlays/technical-indicators/average-directional-index-adx).','',
        '## Reproduce','', '```bash',f'python3 tools/study_ema8_adx.py --output {out}','```','',
        'Saved: summary, daily, direction, overlap, exact entry classifications, features, development scans, '
        'selection lock and source-hashed manifest. No production indicator or trading code changed.']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_adx_2026_11_11'))
    run(p.parse_args())
