#!/usr/bin/env python3
"""Focused EMA24 slope study: current bounce rules, independent +6/-12 labels."""
import argparse
import csv
import hashlib
import itertools
import json
import math
from dataclasses import asdict,dataclass,replace
from pathlib import Path

import optimize_ema8_bounce as engine
import optimize_ema24_signal_quality as ema24
from optimize_ema8_signal_quality import score,rate_bootstrap


@dataclass(frozen=True)
class SlopeRule:
    average_min: float = 20
    current3_min: float | None = None
    current1_min: float | None = None
    recent_min: float | None = None


def matches(f,p):
    return (f['slow_5'] >= p.average_min
        and (p.current3_min is None or f['current24'] >= p.current3_min)
        and (p.current1_min is None or f['current1'] >= p.current1_min)
        and (p.recent_min is None or f['recent_min'] >= p.recent_min))


def add_features(fs,rows):
    values = [r['e24'] for r in rows]
    for f in fs:
        i,d = f['i'],f['d']
        f['current1'] = d*math.degrees(math.atan2(values[i]-values[i-1],.25))
        f['recent_min'] = min(d*ema24.angle(values,i-j) for j in range(5))
        f['current3_ticks_per_bar'] = d*(values[i]-values[i-3])/.75
        f['current1_ticks_per_bar'] = d*(values[i]-values[i-1])/.25


def candidate_families():
    return {
        'average': [SlopeRule(average_min=t) for t in range(76)],
        'current3': [SlopeRule(current3_min=t) for t in range(76)],
        'current1': [SlopeRule(current1_min=t) for t in range(76)],
        'sustained': [SlopeRule(recent_min=t) for t in range(76)],
        'joint': [SlopeRule(average_min=a,current3_min=c) for a,c in itertools.product(range(0,76,5),repeat=2)],
    }


def complexity(p):
    return sum((p.average_min != 20,p.current3_min is not None,p.current1_min is not None,p.recent_min is not None))


def choose(universe,parts,rules):
    train = [f for f in universe if f['session'] in parts['development']]
    baseline = SlopeRule()
    scan = [(p,score([f for f in train if matches(f,p)],parts['development'])) for p in rules]
    base = score([f for f in train if matches(f,baseline)],parts['development'])
    if baseline not in rules:
        scan.append((baseline,base))
    profiles = {'baseline':baseline}
    for name,minimum,evidence in (('selective',60,False),('moderate',120,False),('broad',240,False),
            ('retain_half',math.ceil(base['signals']*.5),False),('evidence',60,True)):
        valid = [(p,s) for p,s in scan if s['signals'] >= minimum and s['active_days'] >= 8]
        valid.sort(key=lambda x:((x[1]['wilson_low'] if evidence else x[1]['success_rate']),
                                  x[1]['wilson_low'],-complexity(x[0])),reverse=True)
        if valid:
            profiles[name] = valid[0][0]
    val = [f for f in universe if f['session'] in parts['validation']]
    stats = {name:score([f for f in val if matches(f,p)],parts['validation']) for name,p in profiles.items()}
    viable = [n for n,s in stats.items() if s['signals'] >= 20 and s['active_days'] >= 3]
    chosen = max(viable,key=lambda n:(stats[n]['success_rate'],stats[n]['wilson_low'],-complexity(profiles[n]))) if viable else 'baseline'
    profiles['selected'] = profiles[chosen]
    return profiles,dict(selected_profile=chosen,rules={n:asdict(p) for n,p in profiles.items()},validation_scores=stats),scan


def run(args):
    out = args.output
    out.mkdir(parents=True,exist_ok=True)
    parent = json.loads(Path('analysis_output/ema8_optimization_2026_11_11/manifest.json').read_text())
    proof = json.loads(Path('analysis_output/ema24_signal_quality_full_day_2026_11_11/manifest.json').read_text())
    data,source = Path(parent['dataset']),Path('RangeEMA24Bounce.cs')
    assert hashlib.sha256(data.read_bytes()).hexdigest() == parent['sha256'] == proof['dataset_sha256']
    assert hashlib.sha256(source.read_bytes()).hexdigest() == proof['indicator_sha256']
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    days,parts = parent['eligible_sessions'],parent['partitions']
    assert days == [r['session'] for r in audit if r['eligible']]
    broad = ema24.make_features(rows,groups,days)
    parity = ema24.verify_csharp(rows,broad,source)
    print('Current source C# baseline parity:',parity,flush=True)
    # Only the original slow-slope gate is removed in this discovery universe.
    universe = [f for f in broad if ema24.matches(f,replace(ema24.Rule24(),slow_min=-999))]
    add_features(universe,rows)
    baseline = [f for f in universe if matches(f,SlopeRule())]
    assert (len(baseline),sum(f['outcome'].reason == 'TARGET' for f in baseline)) == (1768,1224)
    with Path('analysis_output/ema24_signal_quality_full_day_2026_11_11/signals.csv').open() as f:
        old = list(csv.DictReader(f))
    assert {(f['bar'],f['d']) for f in baseline} == {
        (int(r['bar']),int(r['direction'])) for r in old if r['rule'] == 'baseline'}
    families = candidate_families()
    all_rules = sorted(set(p for rules in families.values() for p in rules),key=lambda p:json.dumps(asdict(p),sort_keys=True))
    families['all'] = all_rules
    profiles,locks,scans = {},{},{}
    for family,rules in families.items():
        names,lock,scan = choose(universe,parts,rules)
        locks[family],scans[family] = lock,scan
        for name,p in names.items():
            if name != 'baseline':
                profiles[family+'_'+name] = p
        print(family,'selected',asdict(names['selected']),flush=True)
    (out/'selection_lock.json').write_text(json.dumps(locks,indent=2)+'\n')
    profiles = {'baseline':SlopeRule(),**profiles}
    # Fixed coarse reference points make the entire threshold tradeoff visible.
    for family in ('average','current3','current1','sustained'):
        for threshold in (0,10,20,25,30,35,40,45,50,55,60,65,70):
            profiles[family+'_fixed_'+str(threshold)] = families[family][threshold]
    # A retrospective curve highlight, not added to the selection shortlist.
    profiles['current3_fixed_33'] = SlopeRule(current3_min=33)
    populations = {name:[f for f in universe if matches(f,p)] for name,p in profiles.items()}
    summary,daily,ledger,directions,curves,bins = [],[],[],[],[],[]
    for name,sig in populations.items():
        for part,period in parts.items():
            sub = [f for f in sig if f['session'] in period]
            summary.append(dict(profile=name,period=part,**asdict(profiles[name]),**score(sub,period)))
            for d in (1,-1):
                directions.append(dict(profile=name,period=part,direction=d,**score([f for f in sub if f['d'] == d],period)))
        for day in days:
            daily.append(dict(profile=name,session=day,**score([f for f in sig if f['session'] == day],[day])))
        for f in sig:
            o,last = f['outcome'],groups[f['session']][-1]
            ledger.append(dict(profile=name,target_ticks=6,failure_ticks=12,session=f['session'],time=f['time'],bar=f['bar'],
                direction=f['d'],reference_entry=f['entry'],average24=f['slow_5'],current24_3bar=f['current24'],
                current24_1bar=f['current1'],minimum_recent_3bar=f['recent_min'],classification=o.reason,
                classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                session_close_distance_ticks=f['d']*(rows[last]['c']-f['entry'])/.25 if o.reason == 'SESSION_CLOSE' else ''))
    for family in ('average','current3','current1','sustained'):
        for threshold,p in enumerate(families[family]):
            sig = [f for f in universe if matches(f,p)]
            for part,period in parts.items():
                curves.append(dict(family=family,threshold_degrees=threshold,period=part,
                    **score([f for f in sig if f['session'] in period],period)))
    # Disjoint bins use existing baseline entries, so denominators do not drift.
    edges = (-90,0,10,15,20,25,30,35,40,45,50,55,60,70,90.000001)
    for metric in ('slow_5','current24','current1','recent_min'):
        for low,high in zip(edges,edges[1:]):
            sig = [f for f in baseline if low <= f[metric] < high]
            for part,period in parts.items():
                bins.append(dict(metric=metric,lower_inclusive=low,upper_exclusive=high,period=part,
                    **score([f for f in sig if f['session'] in period],period)))
    uncertainty = {}
    for name,sig in populations.items():
        if '_fixed_' in name or name == 'baseline':
            continue
        uncertainty[name] = {}
        for part in ('all_clean','test'):
            a = [f for f in baseline if f['session'] in parts[part]]
            b = [f for f in sig if f['session'] in parts[part]]
            enough = all(len(s) >= 20 and len({f['session'] for f in s}) >= 5 for s in (a,b))
            uncertainty[name][part] = rate_bootstrap(a,b,parts[part]) if enough else None
    manifest = dict(dataset=str(data),dataset_sha256=parent['sha256'],indicator_sha256=proof['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        helper_sha256={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in
            (Path(engine.__file__),Path(ema24.__file__),Path('tools/optimize_ema8_signal_quality.py'))},
        target_ticks=6,failure_ticks=12,tick_size=.25,range_bar_ticks=6,partitions=parts,
        entry_window='06:30 inclusive to 14:00 exclusive chart timestamps assumed Pacific local time',
        baseline_signals=1768,baseline_successes=1224,non_slope_universe=len(universe),csharp_parity=parity,
        unique_rules=len(all_rules),family_counts={name:len(rules) for name,rules in families.items()},
        slope_definition='Directional angle = direction*atan2(EMA24[i]-EMA24[i-bars],bars*.25)*180/pi. Existing slow gate is arithmetic mean of five trailing three-bar angles, including current. These are tick-scaled angles, not screen angles.',
        family_definitions={'average':'Replace the original average-five threshold, keeping every other gate.',
            'current3':'Keep average >=20 and add a current three-bar slope minimum.',
            'current1':'Keep average >=20 and add a current one-bar slope minimum.',
            'sustained':'Keep average >=20 and require every one of the last five three-bar angles above the minimum.',
            'joint':'Vary average and current-three-bar minima together; other gates unchanged.'},
        search_grid='Single thresholds 0..75 degrees every1 degree. Joint average/current3 thresholds 0..75 every5 degrees.',
        descriptive_extra_profile='current3_fixed_33 is a post-scan small-sample curve highlight; it did not influence any chronological selection.',
        selection=locks,profile_rules={name:asdict(p) for name,p in profiles.items()},uncertainty_difference_pp_95=uncertainty,
        notes=['Pure EMA24-slope study; no RSI/ADX/Stochastic, EMA lengths, fast-EMA slope, gap, candle or exit tuning.',
               'Current baseline reconstructed from actual indicator, not obsolete diagnostic EMA24 flag.',
               'Independent overlapping signal-close entries, subsequent bars only until target, failure or daily close. Unresolved separate and in percentage denominator; no P&L ranking.',
               'Earlier16 development/next5 validation/later6 consistency check; all dates previously examined, not fresh holdout.',
               'Development profiles require60/120/240 or half baseline entries, eight active days; validation choice requires20 entries on three days. Later results do not choose thresholds.',
               'Threshold curves and bins are descriptive; searching many thresholds and reusing dates can inflate apparent improvements.',
               'Day-bootstrap intervals descriptive, not corrected for model selection; suppressed below20 signals on five active days.',
               'No production indicator code or default changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    for name,records in (('summary',summary),('daily',daily),('signals',ledger),('direction',directions),('threshold_curves',curves),('angle_bins',bins)):
        engine.write_csv(out/(name+'.csv'),records)
    engine.write_csv(out/'development_scan.csv',[dict(**asdict(p),**s) for p,s in scans['all']])
    engine.write_csv(out/'features.csv',[dict(session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],
        baseline=matches(f,SlopeRule()),average24=f['slow_5'],current24_3bar=f['current24'],current24_1bar=f['current1'],
        minimum_recent_3bar=f['recent_min'],current3_ticks_per_bar=f['current3_ticks_per_bar'],
        current1_ticks_per_bar=f['current1_ticks_per_bar'],classification=f['outcome'].reason) for f in universe])
    report(out,manifest,summary,curves,bins)
    print((out/'report.md').read_text())


def report(out,m,summary,curves,bins):
    def get(name,part):
        return next(s for s in summary if s['profile'] == name and s['period'] == part)
    def pct(s):
        return f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'
    lines = ['# Focused slope study for the current EMA24 bounce','',
        '**Success +6 ticks before failure −12 ticks, 06:30–14:00, same 27 clean MESZ26 sessions.**','',
        'Only EMA24 slope criteria change; all other current indicator gates stay fixed. No RSI or other confirming indicator. '
        'Independent signals; unresolved at daily close remain in the percentage denominator.','',
        'Baseline requires the mean of five trailing three-bar EMA24 angles to be at least20° in the trade direction. '
        'An angle is atan2(EMA change,bars × tick size). These are tick-scaled mathematical angles, not display angles.','',
        f"Tested {m['unique_rules']} distinct slope rules. Baseline source parity: {m['csharp_parity']}.",'',
        '## Chronologically selected comparisons','',
        '| Profile | Successes/signals | Failures | Unresolved | Success % | Signals/day | Later successes/signals | Later % |',
        '|---|---:|---:|---:|---:|---:|---:|---:|']
    names = ['baseline']+[family+'_selected' for family in ('average','current3','current1','sustained','joint','all')]
    for name in names:
        a,t = get(name,'all_clean'),get(name,'test')
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {a['failures']} | {a['unresolved']} | "
            f"{pct(a)} | {a['signals_per_day']:.2f} | {t['successes']}/{t['signals']} | {pct(t)} |")
    lines += ['', '## Exact selected slope settings','', '```json',json.dumps({n:m['profile_rules'][n] for n in names},indent=2),'```','',
        'null disables an additional current/minimum gate. average_min always applies. Raising only average_min changes '
        'the existing source slope gate. Current3/current1/sustained families retain average_min20. Joint rules can '
        'raise or lower the average minimum while requiring a current-three-bar minimum.','',
        '## Existing average-five threshold curve','',
        '| Minimum degrees | Successes/signals | Success % | Signals/day | Later % |','|---:|---:|---:|---:|---:|']
    for threshold in (0,10,20,25,30,35,40,45,50,55,60,65,70):
        a = next(s for s in curves if s['family'] == 'average' and s['threshold_degrees'] == threshold and s['period'] == 'all_clean')
        t = next(s for s in curves if s['family'] == 'average' and s['threshold_degrees'] == threshold and s['period'] == 'test')
        lines.append(f"| {threshold} | {a['successes']}/{a['signals']} | {pct(a)} | {a['signals_per_day']:.2f} | {pct(t)} |")
    lines += ['', '## Additional current-three-bar minimum','',
        '| Current minimum degrees | Successes/signals | Success % | Signals/day | Later % |','|---:|---:|---:|---:|---:|']
    for threshold in (0,10,20,25,30,33,35,40,45,50,55,60):
        a = get('current3_fixed_'+str(threshold),'all_clean')
        t = get('current3_fixed_'+str(threshold),'test')
        lines.append(f"| {threshold} | {a['successes']}/{a['signals']} | {pct(a)} | {a['signals_per_day']:.2f} | {pct(t)} |")
    lines += ['', 'The 33° row is a retrospective small-sample highlight, not a chronologically selected optimum. '
        'It had only24 development entries and eight validation entries, below the60/20 selection minimums. '
        'Its entry records are saved as current3_fixed_33 for review.','']
    lines += ['', '## Disjoint average-slope bins within baseline entries','',
        '| Average angle band | Successes/signals | Success % | Signals/day |','|---|---:|---:|---:|']
    for s in bins:
        if s['metric'] == 'slow_5' and s['period'] == 'all_clean' and s['lower_inclusive'] >= 20:
            lines.append(f"| [{s['lower_inclusive']}, {min(90,s['upper_exclusive'])}) | {s['successes']}/{s['signals']} | "
                         f"{pct(s)} | {s['signals_per_day']:.2f} |")
    lines += ['', '## Chronological consistency','',
        '| Period | Profile | Successes/signals | Success % |','|---|---|---:|---:|']
    for part in ('development','validation','test'):
        for name in ('baseline','average_selected','current3_selected','all_selected'):
            a = get(name,part)
            lines.append(f"| {part} | {name} | {a['successes']}/{a['signals']} | {pct(a)} |")
    lines += ['', '## Improvement uncertainty','',
        '| Profile | All-days difference vs baseline, pp | Later difference, pp |','|---|---:|---:|']
    for name in names[1:]:
        ci = m['uncertainty_difference_pp_95'][name]
        def interval(v):
            return f'{v[0]:+.2f} to {v[1]:+.2f}' if v else 'n/a'
        lines.append(f"| {name} | {interval(ci['all_clean'])} | {interval(ci['test'])} |")
    lines += ['', '## Method and reproduction','',
        'Development selects percentage profiles with60/120/240 or half-baseline signals across eight days plus '
        'a Wilson profile; validation chooses among the fixed profiles with20 signals on three days. Baseline '
        'is always included. All dates were previously examined; later outcomes are a consistency check, not '
        'fresh holdout. Bootstrap intervals do not adjust for selection or repeated data use. Tiny samples '
        'are shown in the descriptive curves but are not sufficient to establish an optimum.','',
        'For a single three-bar angle, ticks/bar = tan(angle). Thus45° corresponds to one tick per bar, '
        '30° to about0.577 ticks/bar. An average of angles is not identical to the angle of an average price change.','',
        '```bash',f'python3 tools/study_ema24_slopes.py --output {out}',
        f'python3 tools/check_ema24_slope_study.py --study {out}','```','',
        'Artifacts include exact entry classifications, daily/direction summaries, all one-degree threshold '
        'curves, disjoint angle bins, development scan, feature values, selection lock and source hashes. '
        'No production indicator code or default setting changed.']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema24_slopes_2026_11_11'))
    run(p.parse_args())
