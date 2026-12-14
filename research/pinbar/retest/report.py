"""Build a self-contained, offline review. All chart prices come from the original MESZ26 export."""
import json
from pathlib import Path
import zipfile
from shutil import copy2
from analyze import OUT,HERE,get,D,write
from prepare import read
def build():
    b,days=get('Z')
    def load(name):return read(OUT/('Z_'+name+'.csv'))
    base=load('paths')
    second=load('second')
    wait=[r for r in load('waiting') if r['accepted']=='True' and r['lookback']=='3' and int(r['bars'])<=4]
    legs=load('interrupted')
    assert list(map(len,[base,second,wait,legs]))==[373,32,14,168]
    examples=[]
    for name,g in [('standard',base),('second',second),('wait',wait),('legs',legs)]:
        for r in g:
            i=int(r['i']);end=int(r['exit_index'])
            d=int(r['d']);j=int(r.get('initial_i',r.get('first_i',i-int(r.get('wait_bars',0)))))
            assert b[i].time==r['day']+' '+r['time'] and b[i].c==float(r['entry'])*4
            assert d*(float(r['origin'])-float(r['entry']))==d*(float(r['entry'])-float(r['stop']))
            assert b[end].time[11:]==r['exit_time']
            assert (b[end].h>=float(r['origin'])*4 if d==1 else b[end].l<=float(r['origin'])*4)==(r['status']=='target')
            for k in range(i+1,end):
                assert b[k].l>min(float(r['stop']),float(r['origin']))*4 and b[k].h<max(float(r['stop']),float(r['origin']))*4
            assert int(r['pnl'])+2==(1 if r['status']=='target' else -1)*int(r['room'])
            series=[[x.time[11:],x.o/4,x.h/4,x.l/4,x.c/4,round(x.fast/4,3),round(x.slow/4,3)] for x in b[i-15:end+1]]
            examples.append(dict(group=name,**{k:r[k] for k in ['day','time','entry','origin','stop','side','room','bars','exit_time','pnl','status','hit_time']},
                                first=r.get('first_of_day')=='True',initial=15+j-i,series=series))
    (OUT/'index.html').write_text((HERE/'index.html').read_text().replace('ALL_SIGNALS',json.dumps(examples,separators=(',',':'))))
    first=[r for r in base if r['first_of_day']=='True']
    assert len(first)==30 and sum(int(r['pnl']) for r in first)==107
    write(OUT/'Z_first.csv',first)
    copy2(HERE/'README.md',OUT/'README.md')
    archive=OUT/'retest.zip'
    with zipfile.ZipFile(archive,'w',zipfile.ZIP_DEFLATED) as z:
        for p in [*OUT.glob('*.csv'),*OUT.glob('*.json'),OUT/'index.html',OUT/'README.md',
                  *HERE.glob('*.py'),HERE/'index.html',HERE.parent/'balance/prepare.py',HERE.parent/'study.py']:
            z.write(p,p.relative_to(D.parents[1]))
    dest=Path('/mnt/c/rangebar_diagnostics/pinbar_review/retest')
    dest.mkdir(exist_ok=True)
    for p in OUT.iterdir():
        if p.is_file():copy2(p,dest/p.name)
    print(len(examples),'verified chart examples, some shared across tests')
if __name__=='__main__':build()
