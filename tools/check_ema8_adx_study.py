#!/usr/bin/env python3
"""Reconcile the ADX study with source bars, independent math and memberships."""
import argparse
import csv
import hashlib
import json
from collections import Counter
from pathlib import Path

import optimize_ema8_bounce as engine
from study_ema8_adx import ADXRule,adx_reference,populate_features,matches


def run(args):
    out = args.study
    m = json.loads((out/'manifest.json').read_text())
    assert m['target_ticks'] == 6 and m['failure_ticks'] == 12
    assert m['script_sha256'] == hashlib.sha256(Path('tools/study_ema8_adx.py').read_bytes()).hexdigest()
    assert m['indicator_sha256'] == hashlib.sha256(Path('RangeEMA8Bounce.cs').read_bytes()).hexdigest()
    data = Path(m['dataset'])
    assert m['dataset_sha256'] == hashlib.sha256(data.read_bytes()).hexdigest()
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    assert m['partitions']['all_clean'] == [r['session'] for r in audit if r['eligible']]
    by_bar = {r['bar']:i for i,r in enumerate(rows)}
    with (out/'signals.csv').open() as f:
        ledger = list(csv.DictReader(f))
    with (out/'summary.csv').open() as f:
        summary = list(csv.DictReader(f))
    assert all(int(r['target_ticks']) == 6 and int(r['failure_ticks']) == 12 and
               '06:30' <= r['time'][11:16] < '14:00' for r in ledger)
    for s in summary:
        subset = [r for r in ledger if r['profile'] == s['profile'] and r['session'] in m['partitions'][s['period']]]
        counts = Counter(r['classification'] for r in subset)
        assert len(subset) == int(s['signals'])
        assert counts['TARGET'] == int(s['successes'])
        assert counts['SESSION_CLOSE'] == int(s['unresolved'])
        assert len({(r['bar'],r['direction']) for r in subset}) == len(subset)
    base = [r for r in ledger if r['profile'] == 'baseline']
    paths = {}
    for r in base:
        i,d,entry = by_bar[int(r['bar'])],int(r['direction']),float(r['reference_entry'])
        assert entry == rows[i]['c']
        end = groups[r['session']][-1]
        result,exit_index = 'SESSION_CLOSE',end
        for j in range(i+1,end+1):
            a,b = sorted((d*(rows[j]['l']-entry),d*(rows[j]['h']-entry)))
            assert not (a <= -3 and b >= 1.5)
            if a <= -3 or b >= 1.5:
                result,exit_index = ('STOP' if a <= -3 else 'TARGET'),j
                break
        paths[r['bar']] = result,str(rows[exit_index]['bar'])
    for r in ledger:
        result = r['classification']
        if result in ('STOP_GAP','AMBIGUOUS_STOP_FIRST'):
            result = 'STOP'
        assert paths[r['bar']] == (result,r['classified_bar'])
    # Reconstruct features independently with smoothed sums from source OHLC.
    h,l,c = ([r[key] for r in rows] for key in ('h','l','c'))
    reference = {n:adx_reference(h,l,c,n) for n in m['periods']}
    fs = [dict(i=by_bar[int(r['bar'])],d=int(r['direction']),bar=r['bar']) for r in base]
    populate_features(fs,reference)
    features = {f['bar']:f for f in fs}
    with (out/'features.csv').open() as f:
        exported = list(csv.DictReader(f))
    maximum_error = 0
    for r in exported:
        x = features[r['bar']]['adx'][int(r['length'])]
        for key,value in x.items():
            maximum_error = max(maximum_error,abs(float(r[key])-value))
    assert maximum_error < 1e-9
    entry_sets = {name:{r['bar'] for r in ledger if r['profile'] == name} for name in m['profile_rules']}
    membership_checks = 0
    for name,p in m['profile_rules'].items():
        if p.get('indicator') in ('ADX','ADX_DMI','ADX/DMI'):
            rule = ADXRule(**{k:v for k,v in p.items() if k not in ('indicator','selection')})
            assert {f['bar'] for f in fs if matches(f,rule)} == entry_sets[name]
            membership_checks += len(fs)
        elif 'components' in p:
            a,b = p['components']
            assert entry_sets[name] == entry_sets[a] & entry_sets[b]
    with Path('analysis_output/ema8_rsi_2026_11_11/signals.csv').open() as f:
        old = list(csv.DictReader(f))
    for name,prior in (('RSI28','selected_candidate'),('RSI7','percentage_moderate'),
                       ('RSI_half_frequency','retain_half_frequency'),('RSI_three_quarters','retain_three_quarters')):
        assert entry_sets[name] == {r['bar'] for r in old if r['profile'] == prior}
    result = dict(target_ticks=6,failure_ticks=12,baseline_paths_checked=len(base),ledger_rows_checked=len(ledger),
        summary_rows_checked=len(summary),feature_rows_checked=len(exported),membership_checks=membership_checks,
        independent_feature_max_error=maximum_error,mismatches=0,
        dataset_sha256=m['dataset_sha256'],indicator_sha256=m['indicator_sha256'],
        study_script_sha256=m['script_sha256'],script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        native_platform_parity=False)
    (out/'verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--study',type=Path,default=Path('analysis_output/ema8_adx_2026_11_11'))
    run(p.parse_args())
