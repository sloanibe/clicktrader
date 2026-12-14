"""Build an offline review from the session study and matching source bars."""
import csv
import json
import sys
from pathlib import Path
from mes_session_study import load, sessions

root=Path(sys.argv[1])
days={}
for file in sys.argv[2:]:
    days.update(sessions(load(Path(file))))
labels={
 'active-cap2':'8 EMA · 2–3 bars, active market',
 'pace-cap2':'8 EMA · Lab, active market',
 'morning-8-cap2':'8 EMA · Lab, morning',
 'relaxed-cap2':'8 EMA · 2–3 bars, morning',
 'lab-8':'8 EMA · recovery to close',
 'lab-24':'24 EMA · recovery to close',
 'lab-both':'Both EMAs · recovery to close',
 'morning-both-normal':'Both EMAs · morning',
 'both/simulator':'Both EMAs · simulator fills',
 'active-cap2-net7':'Active 2–3 · goal after fees',
 'active-cap2-stress':'Active 2–3 · adverse fills',
 'lab8-cap2-stress':'Lab 8 morning · adverse fills'}
def read(name):
    with (root/name).open() as f:
        yield from csv.DictReader(f)
ledger={k:{} for k in labels}
for r in read('daily.csv'):
    if r['case'] in ledger:
        ledger[r['case']][r['day']]={**r,'fills':[]}
windows={}
for t in read('trades.csv'):
    if t['case'] not in labels:continue
    day=t['day']; b=days[day]; n=int(t['bar'])
    k=day+'-'+str(n)
    if k not in windows:
        pos=next(i for i,z in enumerate(b) if z.n==n)
        windows[k]=[[z.o,z.h,z.l,z.c,round(z.f,3),round(z.s,3)] for z in b[pos-79:pos+17]]
    ledger[t['case']][day]['fills'].append({**t,'key':k})
for group in ledger.values():
    for d in group.values():assert sum(int(t['net_ticks']) for t in d['fills'])==int(d['net'])
tpl=Path(__file__).with_suffix('.html').read_text()
(root/'MES-session-review.html').write_text(tpl.replace('/*PAYLOAD*/',json.dumps([labels,ledger,windows],separators=(',',':'))))
