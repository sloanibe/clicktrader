#!/usr/bin/env python3
"""Replace EMA24 average-slope gate with the signal bar's one-interval slope."""
import argparse
import csv
import hashlib
import json
import math
from dataclasses import asdict,dataclass,replace
from pathlib import Path

import optimize_ema8_bounce as engine
import optimize_ema24_signal_quality as ema24
from optimize_ema8_signal_quality import score,rate_bootstrap
from study_ema24_slopes import add_features


@dataclass(frozen=True)
class CurrentRule:
    minimum: float | None = 0
    average_min: float | None = None


def matches(f,p):
    return ((p.minimum is None or f['current1'] >= p.minimum) and
            (p.average_min is None or f['slow_5'] >= p.average_min))


def choose(fs,parts,rules):
    baseline = CurrentRule(None,20)
    train = [f for f in fs if f['session'] in parts['development']]
    scan = [(p,score([f for f in train if matches(f,p)],parts['development'])) for p in rules]
    base = score([f for f in train if matches(f,baseline)],parts['development'])
    names = {'baseline':baseline}
    for name,minimum,evidence in (('selective',60,False),('moderate',120,False),('broad',240,False),
            ('retain_half',math.ceil(base['signals']*.5),False),('evidence',60,True)):
        valid = [(p,s) for p,s in scan if s['signals'] >= minimum and s['active_days'] >= 8]
        valid.sort(key=lambda x:((x[1]['wilson_low'] if evidence else x[1]['success_rate']),
                                  x[1]['wilson_low'],-x[0].minimum),reverse=True)
        if valid:
            names[name] = valid[0][0]
    val = [f for f in fs if f['session'] in parts['validation']]
    statistics = {name:score([f for f in val if matches(f,p)],parts['validation']) for name,p in names.items()}
    viable = [name for name,s in statistics.items() if s['signals'] >= 20 and s['active_days'] >= 3]
    key = lambda name:(statistics[name]['success_rate'],statistics[name]['wilson_low'],name == 'baseline')
    chosen = max(viable,key=key)
    replacement = max([name for name in viable if name != 'baseline'],key=key)
    names['selected_with_baseline'] = names[chosen]
    names['selected_replacement'] = names[replacement]
    return names,dict(selected_with_baseline=chosen,selected_replacement=replacement,
        rules={name:asdict(p) for name,p in names.items()},validation_scores=statistics),scan


def run(args):
    out = args.output
    out.mkdir(parents=True,exist_ok=True)
    parent = json.loads(Path('analysis_output/ema8_optimization_2026_11_11/manifest.json').read_text())
    prior = Path('analysis_output/ema24_slopes_2026_11_11')
    proof = json.loads((prior/'verification.json').read_text())
    old_manifest = json.loads((prior/'manifest.json').read_text())
    source,data = Path('RangeEMA24Bounce.cs'),Path(parent['dataset'])
    assert hashlib.sha256(source.read_bytes()).hexdigest() == proof['indicator_sha256']
    assert hashlib.sha256(data.read_bytes()).hexdigest() == parent['sha256'] == proof['dataset_sha256']
    assert old_manifest['script_sha256'] == proof['study_script_sha256'] == hashlib.sha256(Path('tools/study_ema24_slopes.py').read_bytes()).hexdigest()
    assert proof['mismatches'] == 0
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    days,parts = parent['eligible_sessions'],parent['partitions']
    assert days == [r['session'] for r in audit if r['eligible']]
    fs = [f for f in ema24.make_features(rows,groups,days)
          if ema24.matches(f,replace(ema24.Rule24(),slow_min=-999))]
    add_features(fs,rows)
    geometry_error = 0
    for f in fs:
        r = rows[f['i']]
        f['actual_touch'] = r['l'] <= r['e24'] <= r['h']
        f['close_distance_ticks'] = f['d']*(r['c']-r['e24'])/.25
        geometry_error = max(geometry_error,abs(11.5*f['current1_ticks_per_bar']-f['close_distance_ticks']))
    assert geometry_error < 1e-4  # Exported EMA values are rounded to six decimals.
    with (prior/'features.csv').open() as f:
        cached = {int(r['bar']):r for r in csv.DictReader(f)}
    assert len(fs) == len(cached) == 2283
    error = max(abs(f['current1']-float(cached[f['bar']]['current24_1bar'])) for f in fs)
    assert error < 1e-12
    assert all(f['current1'] > 0 for f in fs)
    baseline = [f for f in fs if matches(f,CurrentRule(None,20))]
    assert (len(baseline),sum(f['outcome'].reason == 'TARGET' for f in baseline)) == (1768,1224)
    rules = [CurrentRule(t/2) for t in range(71)]
    profiles,lock,scan = choose(fs,parts,rules)
    (out/'selection_lock.json').write_text(json.dumps(lock,indent=2)+'\n')
    print('Locked current-bar replacement:',asdict(profiles['selected_replacement']),flush=True)
    print('Overall control choice:',lock['selected_with_baseline'],flush=True)
    profiles['no_24_slope_gate'] = CurrentRule(None,None)
    for t in (0,5,10,15,20,25,27,28,29,30,31,32,33,35):
        profiles['current_only_'+str(t)] = CurrentRule(t)
    profiles['selected_plus_old_average20'] = replace(profiles['selected_replacement'],average_min=20)
    populations = {name:[f for f in fs if matches(f,p)] for name,p in profiles.items()}
    summary,daily,ledger,direction,curve,bins = [],[],[],[],[],[]
    for name,sig in populations.items():
        for part,period in parts.items():
            subset = [f for f in sig if f['session'] in period]
            summary.append(dict(profile=name,period=part,**asdict(profiles[name]),**score(subset,period),
                actual_touch_signals=sum(f['actual_touch'] for f in subset),
                near_touch_signals=sum(not f['actual_touch'] for f in subset)))
            for d in (1,-1):
                direction.append(dict(profile=name,period=part,direction=d,**score([f for f in subset if f['d'] == d],period)))
        for day in days:
            daily.append(dict(profile=name,session=day,**score([f for f in sig if f['session'] == day],[day])))
        for f in sig:
            o,last = f['outcome'],groups[f['session']][-1]
            ledger.append(dict(profile=name,target_ticks=6,failure_ticks=12,session=f['session'],time=f['time'],
                bar=f['bar'],direction=f['d'],reference_entry=f['entry'],current_bar_degrees=f['current1'],
                current_bar_ticks=f['current1_ticks_per_bar'],average_degrees_reference_only=f['slow_5'],
                close_distance_ticks=f['close_distance_ticks'],actual_touch=f['actual_touch'],
                classification=o.reason,classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                session_close_distance_ticks=f['d']*(rows[last]['c']-f['entry'])/.25 if o.reason == 'SESSION_CLOSE' else ''))
    for p in rules:
        sig = [f for f in fs if matches(f,p)]
        for part,period in parts.items():
            subset = [f for f in sig if f['session'] in period]
            curve.append(dict(minimum=p.minimum,period=part,**score(subset,period),
                actual_touch_signals=sum(f['actual_touch'] for f in subset)))
    edges = (0,5,10,15,20,22,24,26,28,30,32,35)
    for low,high in zip(edges,edges[1:]):
        sig = [f for f in fs if low <= f['current1'] < high]
        for part,period in parts.items():
            bins.append(dict(lower_inclusive=low,upper_exclusive=high,period=part,
                **score([f for f in sig if f['session'] in period],period)))
    uncertainty = {}
    for name in ('selected_replacement','selected_plus_old_average20','no_24_slope_gate'):
        uncertainty[name] = {}
        for part in ('all_clean','test'):
            a = [f for f in baseline if f['session'] in parts[part]]
            b = [f for f in populations[name] if f['session'] in parts[part]]
            uncertainty[name][part] = rate_bootstrap(a,b,parts[part]) if len(b) >= 20 else None
    manifest = dict(dataset=str(data),dataset_sha256=parent['sha256'],indicator_sha256=proof['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        helper_sha256={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in
            (Path(engine.__file__),Path(ema24.__file__),Path('tools/study_ema24_slopes.py'),Path('tools/optimize_ema8_signal_quality.py'))},
        target_ticks=6,failure_ticks=12,tick_size=.25,range_bar_ticks=6,partitions=parts,
        entry_window='06:30 inclusive to 14:00 exclusive chart timestamps assumed Pacific local time',
        slope_formula='direction*atan2(EMA24[current]-EMA24[previous],.25)*180/pi; one interval only, evaluated at signal close.',
        primary_gate='Only current-bar minimum; average_min=null explicitly removes the average gate, including for entries whose previous average slope is negative.',
        baseline_gate='Original five-reading average of three-bar angles >=20 in direction; no added one-bar threshold.',
        thresholds='0..35 degrees in half-degree steps; current-slope replacement candidates only.',
        geometry=dict(identity='Aligned one-bar EMA24 change in ticks = (2/23) * aligned signal-close distance from current EMA24 in ticks.',
            identity_max_error_ticks=geometry_error,actual_touch_max_degrees=math.degrees(math.atan(12/23)),
            one_tick_near_touch_max_degrees=math.degrees(math.atan(14/23)),
            consequence='A current-one-bar minimum above27.552812 degrees excludes actual contacts on six-tick bars; it selects only the existing one-tick near-touch allowance.'),
        selection=lock,profile_rules={name:asdict(p) for name,p in profiles.items()},
        uncertainty_difference_pp_95=uncertainty,
        prior_compiled_verification=str(prior/'verification.json'),prior_verified_feature_error=error,
        prior_feature_sha256=hashlib.sha256((prior/'features.csv').read_bytes()).hexdigest(),
        prior_verification_sha256=hashlib.sha256((prior/'verification.json').read_bytes()).hexdigest(),
        notes=['Same reused 27 clean MESZ26 sessions. Later six days are a stability check, not a fresh holdout.',
               'Other existing EMA8/24 entry gates remain fixed, including the EMA8 slope and original average separation filter. Only EMA24 slope measurement changes.',
               'Independent signal-close entries; subsequent bars until +6, -12 or session close. Unresolved separate and in denominator. No P&L ranking.',
               'No three-bar or averaged EMA24 slope is required in current-only profiles. EMA24 itself remains a 24-period average.',
               'Direction is mirrored: positive EMA24 one-bar movement for longs, negative for shorts. Baseline close-on-trend-side gate already implies positive aligned one-bar EMA change.',
               'Earlier16 development/next5 validation/later6 reporting. Five development sample/evidence profiles form the validation shortlist; later outcomes never tune thresholds.',
               'Bootstrap intervals are descriptive, without correction for selection or prior date reuse.',
               'No production indicator code or settings changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    for name,records in (('summary',summary),('daily',daily),('signals',ledger),('direction',direction),('threshold_curve',curve),('angle_bins',bins)):
        engine.write_csv(out/(name+'.csv'),records)
    engine.write_csv(out/'development_scan.csv',[dict(**asdict(p),**s) for p,s in scan])
    engine.write_csv(out/'features.csv',[dict(bar=f['bar'],session=f['session'],time=f['time'],direction=f['d'],
        current_bar_degrees=f['current1'],current_bar_ticks=f['current1_ticks_per_bar'],
        average_degrees=f['slow_5'],close_distance_ticks=f['close_distance_ticks'],
        actual_touch=f['actual_touch'],classification=f['outcome'].reason) for f in fs])
    report(out,manifest,summary,curve,bins)
    print((out/'report.md').read_text())


def report(out,m,summary,curve,bins):
    def row(name,part):
        return next(s for s in summary if s['profile'] == name and s['period'] == part)
    def pct(s):
        return f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'
    lines = ['# EMA24 bounce with the signal bar slope only','',
        '**Remove the averaged EMA24 slope gate; measure EMA24[current] minus EMA24[previous] only.**','',
        'Current-only profiles require no five-reading average or three-bar EMA24 slope. Other entry rules remain fixed. '
        'Target +6 ticks before -12 ticks; independent signal-close entries through daily close; unresolved remain in denominator. '
        'Same 27 clean MESZ26 sessions, 06:30–14:00 chart/Pacific timestamps.','',
        '| Profile | Successes/signals | Failures | Unresolved | Success % | Signals/day | Later successes/signals | Later % |',
        '|---|---:|---:|---:|---:|---:|---:|---:|']
    names = ['baseline','no_24_slope_gate','selected_replacement','selected_plus_old_average20']
    names += ['current_only_'+str(t) for t in (10,15,20,25,27,28,29,30,31,32)]
    for name in names:
        a,t = row(name,'all_clean'),row(name,'test')
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {a['failures']} | {a['unresolved']} | "
            f"{pct(a)} | {a['signals_per_day']:.2f} | {t['successes']}/{t['signals']} | {pct(t)} |")
    lines += ['', '## Selection','',
        f"Overall validation control choice: {m['selection']['selected_with_baseline']}. "
        f"Best eligible current-only shortlist profile: {m['selection']['selected_replacement']}.",'',
        '```json',json.dumps(m['selection']['rules'],indent=2),'```','',
        'Earlier16 development chooses percentage profiles with60/120/240 or half-baseline entries over eight '
        'active days, plus a Wilson evidence profile. The next five sessions select among those fixed profiles '
        'with20 signals across three active days. The old averaged baseline remains a separate control, not '
        'a requirement on replacement candidates. Later six days do not select parameters.','',
        '## Chronological comparison','', '| Period | Profile | Successes/signals | Success % |',
        '|---|---|---:|---:|']
    for part in ('development','validation','test'):
        for name in ('baseline','no_24_slope_gate','selected_replacement'):
            a = row(name,part)
            lines.append(f"| {part} | {name} | {a['successes']}/{a['signals']} | {pct(a)} |")
    lines += ['', '## Disjoint current-bar slope bins (average gate removed)','',
        '| One-bar angle band | Successes/signals | Success % |','|---|---:|---:|']
    for s in bins:
        if s['period'] == 'all_clean':
            lines.append(f"| [{s['lower_inclusive']}, {s['upper_exclusive']}) | {s['successes']}/{s['signals']} | {pct(s)} |")
    lines += ['', '## Difference from old baseline','',
        '| Profile | All-days paired day-bootstrap95%, pp | Later95%, pp |','|---|---:|---:|']
    for name,ci in m['uncertainty_difference_pp_95'].items():
        def interval(v):
            return f'{v[0]:+.2f} to {v[1]:+.2f}' if v else 'n/a'
        lines.append(f"| {name} | {interval(ci['all_clean'])} | {interval(ci['test'])} |")
    lines += ['', '## Interpretation and reproducibility','',
        'These are tick-scaled mathematical angles, not screen angles. EMA24 itself still uses its 24-bar '
        'smoothing; only its slope is measured over one bar. The existing trend-side close requirement '
        'already implies the one-bar EMA movement agrees with trade direction. A zero minimum therefore '
        'adds no strength test. All dates were previously studied; intervals do not adjust for repeated '
        'data use or searching thresholds. This finite scan does not establish a universal optimum.','',
        'For EMA24, one-bar EMA movement in ticks equals (2/23) times the close distance from the '
        'current EMA24 in ticks. On a six-tick bar that actually touches EMA24, the maximum one-bar '
        'angle is about27.55°. With the existing one-tick near-touch tolerance, it is about31.33°. '
        'All current-only profiles at28° or above contain zero actual contacts; their entries are near-touches. '
        'High one-bar cutoffs therefore select close distance/contact geometry along with slope.','',
        'Current slope values and the non-slope entry universe exactly match the earlier compiled C# '
        'verification for the same source/data hashes. Exact entries, threshold curves, disjoint bins, '
        'development choices and daily/direction summaries are saved. No indicator code changed.','',
        '```bash',f'python3 tools/study_ema24_current_bar_slope.py --output {out}','```']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema24_current_bar_slope_2026_11_11'))
    run(p.parse_args())
