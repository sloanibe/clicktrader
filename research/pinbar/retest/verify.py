"""Independent price-path checks, session resampling and the mirror-level comparison."""
from analyze import *
from datetime import datetime
from statistics import median
import json

def check(panel):
    b,days=get(panel)
    rows=list(csv.DictReader(open(OUT/(panel+'_14_21.csv'))))
    byday=defaultdict(list)
    for i,z in enumerate(b):
        if z.time[:10] in days and regular(z):byday[z.time[:10]].append(i)
    busy=-1
    for r in rows:
        i=int(r['i']);d=int(r['d']);n=int(r['bars']);j=i-n-1;z=b[i]
        assert i>=busy and n in (3,4) and d*(z.c-z.o)>0 and d*(b[j].c-b[j].o)>0
        assert all(d*(v.c-v.o)<0 for v in b[j+1:i])
        assert d*(z.slow-b[i-3].slow)>=0 and min(d*(v.fast-v.slow) for v in b[j:i+1])>0
        assert d*(b[j].slow-b[j-3].slow)>=3-1e-8 and d*(b[j].fast-b[j].slow)>=8
        target=int(4*float(r['origin']));stop=int(4*float(r['stop']))
        assert target+stop==2*z.c and target==int(float(r['first_wick'])*4)
        assert 14<=int(r['room'])==abs(z.c-target)<=21 and int(r['depth'])==int(r['room'])+7
        assert d*(target-int(float(r['prior'])*4))==int(r['margin'])>0
        # Build a separate list of valid future bars to the end of this chart session.
        end=byday[r['day']][-1]+1
        for m in range(i+1,end):
            x=b[m]
            if x.ms-b[m-1].ms>900000 or x.h-x.l!=7 or x.c not in (x.h,x.l):
                end=m;break
        price=b[i+1:end]
        def first(level):
            if level>z.c:return next((idx for idx,x in enumerate(price,i+1) if x.h>=level),None)
            return next((idx for idx,x in enumerate(price,i+1) if x.l<=level),None)
        w=first(target);l=first(stop)
        assert (w is not None)==(r['retest']=='True')
        assert (b[w].time[11:] if w is not None else '')==r['hit_time']
        assert (w is not None and l is not None and l<w)==(r['after_stop']=='True')
        got=sorted([v for v in (w,l) if v is not None])
        if got:
            assert got[0]==int(r['exit_index'])
            assert r['status']==('target' if got[0]==w else 'stop')
            assert int(r['pnl'])+2==(1 if got[0]==w else -1)*int(r['room'])
            busy=got[0]
        else:assert r['status']=='open' and not r['pnl']
        r['adverse_touch']=l is not None
        r['adverse_time']=b[l].time[11:] if l is not None else ''
        r['both_levels']=len(got)==2
        r['first_of_day']=not any(prev['day']==r['day'] for prev in rows[:rows.index(r)])
    write(OUT/(panel+'_paths.csv'),rows)
    rng=np.random.default_rng(241108)
    boot=rng.integers(len(days),size=(20000,len(days)))
    def describe(g):
        a=np.array([[sum(1 for r in g if r['day']==dt and r['status']==s) for s in ('target','stop','open')]+[
            sum(int(r['pnl'] or 0) for r in g if r['day']==dt),sum(r['retest']=='True' for r in g if r['day']==dt),
            sum(r['adverse_touch'] for r in g if r['day']==dt)] for dt in days])
        w,l,o,p,t,m=a[boot].sum(axis=1).T
        ci=lambda v:[round(x,2) for x in np.nanpercentile(v,[2.5,97.5]).tolist()]
        return dict(n=len(g),counts=a.sum(axis=0).tolist(),both=sum(r['both_levels'] for r in g),
                    win_range=ci(100*w/(w+l)),avg_range=ci(p/(w+l)),
                    return_range=ci(100*t/(w+l+o)),difference_range=ci(100*(t-m)/(w+l+o)))
    report={name:describe(g) for name,g in [('all',rows),('first',[r for r in rows if r['first_of_day']]),
                ('later',[r for r in rows if not r['first_of_day']]),('early',[r for r in rows if r['time']<'08:00'])]}
    (OUT/(panel+'_validation.json')).write_text(json.dumps(report,indent=2))
    print(panel,report)
if __name__=='__main__':
    for p in 'ZU':check(p)
