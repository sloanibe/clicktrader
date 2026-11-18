#!/usr/bin/env python3
"""Audit saved Stochastic study against source bars and independent paths."""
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
    source = Path('RangeEMA8Bounce.cs')
    assert m['primary_target_ticks'] == 6 and m['failure_ticks'] == 12
    assert m['script_sha256'] == hashlib.sha256(Path('tools/study_ema8_stochastic.py').read_bytes()).hexdigest()
    assert m['indicator_sha256'] == hashlib.sha256(source.read_bytes()).hexdigest()
    data = Path(m['dataset'])
    assert m['dataset_sha256'] == hashlib.sha256(data.read_bytes()).hexdigest()
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    assert m['partitions']['all_clean'] == [r['session'] for r in audit if r['eligible']]
    by_bar = {r['bar']:i for i,r in enumerate(rows)}
    with (out/'signals.csv').open() as f:
        ledger = list(csv.DictReader(f))
    assert all(int(r['target_ticks']) == 6 and int(r['failure_ticks']) == 12
               and '06:30' <= r['time'][11:16] < '14:00' for r in ledger)
    with (out/'summary.csv').open() as f:
        summary = list(csv.DictReader(f))
    for s in summary:
        subset = [r for r in ledger if r['profile'] == s['profile'] and r['session'] in m['partitions'][s['period']]]
        counts = Counter(r['classification'] for r in subset)
        assert len(subset) == int(s['signals'])
        assert counts['TARGET'] == int(s['successes'])
        assert counts['SESSION_CLOSE'] == int(s['unresolved'])
        assert len({(r['bar'],r['direction']) for r in subset}) == len(subset)
    baseline = [r for r in ledger if r['profile'] == 'baseline']
    # A simple independent first-touch scan; clean six-tick bars cannot span
    # the 18-tick distance between the target and failure barriers.
    for r in baseline:
        i,d,entry = by_bar[int(r['bar'])],int(r['direction']),float(r['reference_entry'])
        assert entry == rows[i]['c']
        last = groups[r['session']][-1]
        result,exit_index = 'SESSION_CLOSE',last
        for j in range(i+1,last+1):
            a,b = sorted((d*(rows[j]['l']-entry),d*(rows[j]['h']-entry)))
            assert not (a <= -3 and b >= 1.5)
            if a <= -3 or b >= 1.5:
                result,exit_index = ('STOP' if a <= -3 else 'TARGET'),j
                break
        actual = r['classification']
        if actual in ('STOP_GAP','AMBIGUOUS_STOP_FIRST'):
            actual = 'STOP'
        assert (result,rows[exit_index]['bar']) == (actual,int(r['classified_bar']))
    # Independently derive the conventional crossover across every baseline
    # entry, checking all excluded entries as well as the 55 included ones.
    def raw(j):
        h = max(rows[k]['h'] for k in range(j-13,j+1))
        l = min(rows[k]['l'] for k in range(j-13,j+1))
        return 100*(rows[j]['c']-l)/(h-l) if h > l else 50
    def k(j):
        return (raw(j)+raw(j-1)+raw(j-2))/3
    def kd(j):
        return k(j),(k(j)+k(j-1)+k(j-2))/3
    ids = set()
    for r in baseline:
        i,d = by_bar[int(r['bar'])],int(r['direction'])
        nowk,nowd = kd(i)
        prevk,prevd = kd(i-1)
        if d*(nowk-nowd) > 1e-10 and d*(prevk-prevd) <= 1e-10:
            ids.add((r['bar'],r['direction']))
    cross = [r for r in ledger if r['profile'] == 'standard_slow14_cross_D']
    assert ids == {(r['bar'],r['direction']) for r in cross}
    assert len(cross) == 55 and sum(r['classification'] == 'TARGET' for r in cross) == 50
    for r in cross:
        i = by_bar[int(r['bar'])]
        a,b = kd(i)
        c,d = kd(i-1)
        for name,expected in (('profile_stoch_raw_k',a),('profile_stoch_raw_d',b),
                              ('profile_stoch_previous_raw_k',c),('profile_stoch_previous_raw_d',d)):
            assert abs(float(r[name])-expected) < 1e-9
    result = dict(target_ticks=6,failure_ticks=12,baseline_first_touch_paths_checked=len(baseline),
        baseline_crossover_memberships_checked=len(baseline),crossover_signals=len(cross),
        crossover_successes=50,summary_rows_checked=len(summary),ledger_rows_checked=len(ledger),
        mismatches=0,script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        study_script_sha256=m['script_sha256'],indicator_sha256=m['indicator_sha256'],
        dataset_sha256=m['dataset_sha256'],native_platform_stochastic_parity=False)
    (out/'verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--study',type=Path,default=Path('analysis_output/ema8_stochastic_2026_11_11'))
    run(p.parse_args())
