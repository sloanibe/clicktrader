"""Compare a fresh MESZ26 V4 chart export to the independent displacement study."""
import csv
import sys
from collections import Counter
from pathlib import Path

root = Path('/mnt/c/rangebar_diagnostics/ema8_feedback')
study = Path(sys.argv[1]) if len(sys.argv) > 1 else root / 'displacement_30'


def read(path, key):
    with path.open(encoding='utf-8-sig', newline='') as f:
        rows = list(csv.DictReader(f))
    result = {int(r[key]): r for r in rows}
    assert len(rows) == len(result) and all(None not in r for r in rows)
    return result


old = read(root / 'Ema8Feedback_MESZ26.csv', 'BarIndex')
new = read(root / 'Ema8FeedbackV4_MESZ26.csv', 'BarIndex')
expected = read(study / 'candidates.csv', 'index')
assert all(r['Label'] == 'UNGRADED' for r in new.values())
assert [int(new[i]['Id']) for i in sorted(new)] == list(range(1, len(new)+1))
original = {i: r['QualityV3'] for i, r in old.items() if r['Source'] == 'AutoCandidate'}
research = {i: r['watch'] for i, r in expected.items() if r['watch'] in ('R1','R3')}
assert {i: r['QualityV4'] for i, r in new.items()} == {**original, **research}
active = {i for i, r in new.items() if r['ReplayV4'] in ('Target','Stop','Opposite')}
assert active == {i for i, r in expected.items() if r['hybrid_in_sequence'] == 'True'}
for i, r in new.items():
    if i in original:
        assert r['Time'] == old[i]['Time'] and r['ReasonV4'] == old[i]['ReasonV3']
    if i not in expected:
        assert r['ReasonV4'] == 'PreOpenImpulse'
        continue
    x = expected[i]
    assert r['Time'] == x['time'] and r['Direction'] == x['side']
    for field in ('Close','Wick','Full','Swing'):
        assert float(r[field+'DisplacementTicks']) == float(x[field.lower()+'_ticks']), (i, field)
    if x['gap_retraced']:
        assert abs(float(r['GapReachedPct']) - 100*float(x['gap_retraced'])) <= .00501
    else:
        assert not r['GapReachedPct']
    if i in active:
        assert r['ReplayV4'] == x['exit'] and r['ExitTime'] == x['end_time']
        assert float(r['ExitTicks']) == float(x['ticks'])

print(len(original), Counter(research.values()), len(active), Counter(new[i]['QualityV4'] for i in active))
with (root / 'MESZ26_V3_V4_ids.csv').open('w', newline='') as f:
    writer = csv.writer(f)
    writer.writerow(['BarIndex','Time','V3Id','V4Id','QualityV4','BlockedByV4'])
    for i in sorted(old.keys() | new.keys()):
        r = new.get(i, {})
        writer.writerow([i, (r or old[i])['Time'], old.get(i, {}).get('Id'), r.get('Id'),
                         r.get('QualityV4'), r.get('BlockedById')])
