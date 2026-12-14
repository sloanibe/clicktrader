"""Build a portable, local trade review from the completed replay."""
from universe import get,write,read,OUT,HERE
from pathlib import Path
import json,zipfile,shutil,sys
dest=Path(sys.argv[1]) if len(sys.argv)>1 else OUT
dest.mkdir(exist_ok=True,parents=True)
data=[]
for p in 'ZU':
    b,days=get(p)
    selected=[]
    def rows(name):return read(OUT/(p+'_'+name+'.csv'))
    groups=[('firsts','EMA plus ADX','EMA + ADX'),('touch','EMA plus ADX touch24','EMA + ADX with 24 touch'),
            ('touch','EMA only touch24','EMA with 24 touch'),('firsts','EMA only','EMA'),('firsts','ADX only','ADX')]
    for source,name,title in groups:
        results=[]
        for r in rows(source):
            if r['name']!=name:continue
            i=int(r['i']);k=int(r['base_exit'])
            assert r['day']==b[i].time[:10] and r['time']==b[i].time[11:]
            assert 4*float(r['entry'])==b[i].c and float(r['entry'])*2==float(r['stop'])+float(r['target'])
            candles=[[z.time[11:23],z.o/4,z.h/4,z.l/4,z.c/4,round(z.fast/4,3),round(z.slow/4,3)] for z in b[i-19:k+1]]
            results.append(dict(**r,candles=candles))
            selected.append(r)
        assert len(results)==len({r['day'] for r in results})
        if source=='touch':
            s=next(q for q in rows('location') if q['lo']=='18' and q['hi']=='24' and q['maximum_distance']=='0' and q['adx']==('35' if 'ADX' in title else '0'))
        else:
            s=next(q for q in rows('shortlist') if q['name']==name and q['policy']=='first')
        assert int(s['net'])==sum(int(t['base_net']) for t in results)
        assert int(s.get('stress',s.get('both')))==sum(int(t['both_net'])-1 for t in results)
        data.append(dict(name='MES'+p+'26 · '+title,results=results,days=len(days)))
    write(OUT/(p+'_selected.csv'),selected)
    if dest!=OUT:shutil.copy(OUT/(p+'_selected.csv'),dest)
html=(HERE/'review.html').read_text().replace('__DATA__',json.dumps(data,separators=(',',':')))
(dest/'index.html').write_text(html)
root=OUT.parents[1]
with zipfile.ZipFile(dest/'research.zip','w',zipfile.ZIP_DEFLATED) as z:
    for f in [*HERE.glob('*.py'),HERE/'review.html',HERE/'README.md',HERE.parent/'study.py',HERE.parent/'balance/prepare.py',
              *(HERE.parent/'retest'/s for s in ('analyze.py','delay.py','interrupted.py')),root/'research/seven/results/coverage.csv',
              *OUT.glob('*.csv'),*(OUT.parent/'retest'/(p+'_paths.csv') for p in 'ZU')]:
        z.write(f,f.relative_to(root))
    z.write(dest/'index.html','index.html')
print(dest,len(data),sum(len(r['results']) for r in data))
