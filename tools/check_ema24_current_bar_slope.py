#!/usr/bin/env python3
"""Audit one-bar-only gates against prior C#-verified features and raw paths."""
import argparse
import csv
import hashlib
import json
from collections import Counter
from pathlib import Path

import optimize_ema8_bounce as engine


def run(args):
    out = args.study
    m = json.loads((out/'manifest.json').read_text())
    assert m['target_ticks'] == 6 and m['failure_ticks'] == 12
    assert m['script_sha256'] == hashlib.sha256(Path('tools/study_ema24_current_bar_slope.py').read_bytes()).hexdigest()
    assert m['indicator_sha256'] == hashlib.sha256(Path('RangeEMA24Bounce.cs').read_bytes()).hexdigest()
    prior = Path(m['prior_compiled_verification'])
    assert m['prior_verification_sha256'] == hashlib.sha256(prior.read_bytes()).hexdigest()
    proof = json.loads(prior.read_text())
    assert proof['mismatches'] == 0 and proof['indicator_sha256'] == m['indicator_sha256']
    feature_path = prior.parent/'features.csv'
    assert m['prior_feature_sha256'] == hashlib.sha256(feature_path.read_bytes()).hexdigest()
    with feature_path.open() as f:
        reference = {r['bar']:r for r in csv.DictReader(f)}
    data = Path(m['dataset'])
    assert m['dataset_sha256'] == proof['dataset_sha256'] == hashlib.sha256(data.read_bytes()).hexdigest()
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    assert m['partitions']['all_clean'] == [r['session'] for r in audit if r['eligible']]
    by_bar = {str(r['bar']):i for i,r in enumerate(rows)}
    with (out/'features.csv').open() as f:
        features = list(csv.DictReader(f))
    assert set(reference) == {r['bar'] for r in features}
    paths = {}
    for f in features:
        old = reference[f['bar']]
        assert float(f['current_bar_degrees']) == float(old['current24_1bar'])
        assert float(f['average_degrees']) == float(old['average24'])
        i,d = by_bar[f['bar']],int(f['direction'])
        row = rows[i]
        touch = row['l'] <= row['e24'] <= row['h']
        assert (f['actual_touch'] == 'True') == touch
        assert abs(float(f['close_distance_ticks'])-d*(row['c']-row['e24'])/.25) < 1e-9
        if float(f['current_bar_degrees']) >= 28:
            assert not touch
        end,entry = groups[f['session']][-1],row['c']
        result,exit_index = 'SESSION_CLOSE',end
        for j in range(i+1,end+1):
            a,b = sorted((d*(rows[j]['l']-entry),d*(rows[j]['h']-entry)))
            assert not (a <= -3 and b >= 1.5)
            if a <= -3 or b >= 1.5:
                result,exit_index = ('STOP' if a <= -3 else 'TARGET'),j
                break
        paths[f['bar']] = result,str(rows[exit_index]['bar'])
    with (out/'signals.csv').open() as f:
        ledger = list(csv.DictReader(f))
    with (out/'summary.csv').open() as f:
        summary = list(csv.DictReader(f))
    for r in ledger:
        assert r['target_ticks'] == '6' and r['failure_ticks'] == '12'
        assert '06:30' <= r['time'][11:16] < '14:00'
        assert float(r['reference_entry']) == rows[by_bar[r['bar']]]['c']
        actual = 'STOP' if r['classification'] in ('STOP_GAP','AMBIGUOUS_STOP_FIRST') else r['classification']
        assert paths[r['bar']] == (actual,r['classified_bar'])
    memberships = {}
    for name,p in m['profile_rules'].items():
        expected = {bar for bar,r in reference.items() if
            (p['minimum'] is None or float(r['current24_1bar']) >= p['minimum']) and
            (p['average_min'] is None or float(r['average24']) >= p['average_min'])}
        actual = {r['bar'] for r in ledger if r['profile'] == name}
        assert actual == expected,name
        memberships[name] = expected
    for s in summary:
        sub = [r for r in ledger if r['profile'] == s['profile'] and r['session'] in m['partitions'][s['period']]]
        counts = Counter(r['classification'] for r in sub)
        assert len(sub) == int(s['signals']) and counts['TARGET'] == int(s['successes'])
        assert counts['SESSION_CLOSE'] == int(s['unresolved'])
        assert sum(r['actual_touch'] == 'True' for r in sub) == int(s['actual_touch_signals'])
        assert len({(r['bar'],r['direction']) for r in sub}) == len(sub)
    with (out/'threshold_curve.csv').open() as f:
        curve = list(csv.DictReader(f))
    for r in curve:
        selected = [bar for bar,f in reference.items() if f['session'] in m['partitions'][r['period']]
                    and float(f['current24_1bar']) >= float(r['minimum'])]
        assert len(selected) == int(r['signals'])
        assert sum(paths[bar][0] == 'TARGET' for bar in selected) == int(r['successes'])
    result = dict(target_ticks=6,failure_ticks=12,prior_compiled_feature_rows=len(features),
        profile_memberships_checked=len(reference)*len(memberships),raw_source_paths_checked=len(paths),
        ledger_records_checked=len(ledger),summary_rows_checked=len(summary),threshold_curve_rows_checked=len(curve),
        mismatches=0,dataset_sha256=m['dataset_sha256'],indicator_sha256=m['indicator_sha256'],
        study_script_sha256=m['script_sha256'],script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        verification='One-bar gates and curves reconciled with prior compiled-C#-verified features for identical source/data hashes; average gate absent from replacement rules. Subsequent-bar paths scanned independently.')
    (out/'verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--study',type=Path,default=Path('analysis_output/ema24_current_bar_slope_2026_11_11'))
    run(p.parse_args())
