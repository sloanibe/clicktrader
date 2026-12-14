"""Build an offline comparison of the MESZ26 morning replays."""
from pathlib import Path
import json, zipfile, shutil
from timing import HERE,D,OUT,read,write
from collections import defaultdict
labels={
 'baseline / none':'Current +12',
 'open / trigger_fast':'Require faster trigger',
 'at_entry / faster_than_last / 12:14':'Selective +14',
 'fixed / none / 14:14':'Always +14',
 'fixed / none / 7:7':'Always +7',
 'later_ema / trigger_fast':'Faster recovery EMA',
 'later_pin / trigger_fast':'Faster recovery pin',
 'after_close / two_positive / 14:12':'Two favorable closes',
 'after_close / two_accelerating / 14:12':'Two faster bars',
}
base,fast,stretch,wide,*_=labels
desc=[
 'Open at +12. After an exit below the daily goal, target the amount left to reach +7 for the day.',
 'Only open if the signal bar took less time than the mean of both pullback bars. Skipped signals leave the next eligible EMA available.',
 'Use +14 if the signal took at least as long as the last pullback bar. Otherwise keep +12.',
 'Use +14 on every opening trade. Two mornings needed recovery when +12 would have finished on the opener.',
 'Use +7 on every opening trade.',
 'Apply the faster trigger test only to EMA recovery trades.',
 'Apply the faster trigger test only to pin bar recovery trades, using the prior two bars as a reference.',
 'If still open after two consecutive favorable close changes, extend from +12 to +14.',
 'If still open, extend to +14 if both bars since entry took successively less time than the trigger and then the preceding bar, and the second close is favorable relative to entry.'
]
summary,older=[{r['name']:r for r in read(OUT/(p+'_summary.csv'))} for p in 'ZU']
signals={s['id']:s for s in read(OUT/'Z_signals.csv')}
trades=defaultdict(list)
for r in read(OUT/'Z_ledger.csv'):
    if r['name'] in labels:
        trades[r['name'],r['day']].append({k:r[k] for k in 'time id side grade target pnl reason end net'.split()})
dates=[r['day'] for r in read(OUT/'Z_daily.csv') if r['name']==base]
rows=[];data=[]
for d in dates:
    sets=[trades[k,d] for k in labels]
    first=signals[sets[0][0]['id']] if sets[0] else {}
    times=[int(first[f'ms{i}'])/1000 for i in [4,5,6]] if first else []
    vals=[int(s[-1]['net']) if s else 0 for s in sets]
    data.append(dict(day=d,times=times,sets=sets,vals=vals))
    rows.append(dict(day=d,opening=first.get('id',''),time=first.get('time',''),
                     pb1_sec=times[0] if times else '',pb2_sec=times[1] if times else '',
                     trigger_sec=times[2] if times else '',faster_than_mean=times[2]*2<sum(times[:2]) if times else '',
                     current=vals[0],faster_open=sets[1][0]['id'] if sets[1] else '',faster=vals[1],
                     selective_target=sets[2][0]['target'] if sets[2] else '',selective=vals[2],always14=vals[3],
                     always7=vals[4]))
assert len(rows)==30 and all(sum(d['vals'][i] for d in data)==int(summary[k]['net']) for i,k in enumerate(labels))
write(OUT/'mornings.csv',rows)
shutil.copy2(D/'timing.csv',OUT/'pace.csv')
metrics=[dict(label=v,description=desc[i],old=older[k]['net'],**summary[k]) for i,(k,v) in enumerate(labels.items())]
html=(HERE/'review.html').read_text().replace('DATA_ROWS',json.dumps(data)).replace('DATA_SUMMARY',json.dumps(metrics))
(OUT/'index.html').write_text(html)
shutil.copy2(HERE/'README.md',OUT/'README.md')
root=D.parents[1]
archive=OUT/'acceleration.zip'
with zipfile.ZipFile(archive,'w',compression=zipfile.ZIP_DEFLATED) as z:
    for f in [*OUT.glob('*.csv'),OUT/'index.html',OUT/'README.md',*HERE.glob('*.py'),HERE/'review.html',
              HERE.parent/'study.py',HERE.parent/'balance/engine.py',HERE.parent/'balance/prepare.py',
              *D.glob('*_events.csv'),*D.glob('*_selected.csv'),D/'inputs.sha256']:
        z.write(f,f.relative_to(root))
dest=Path('/mnt/c/rangebar_diagnostics/pinbar_review/acceleration')
dest.mkdir(exist_ok=True)
for f in OUT.iterdir():
    if f.is_file():shutil.copy2(f,dest/f.name)
