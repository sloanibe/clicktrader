"""Check the selected research hypothesis, sensitivity and chart levels independently."""
from check import *
from analyze import extreme
import math

def corroborate(b,i):
    # Recompute Wilder DM, TR, DX and ADX from the prior 250 bars in a distinct implementation.
    avg=None
    up=down=tr=0.
    vals=[]
    for m in range(i-249,i+1):
        x,y=b[m],b[m-1]
        a=x.h-y.h;j=y.l-x.l
        if m>i-236:
            up*=13/14;down*=13/14;tr*=13/14
        up+=max(0,a) if a>j else 0
        down+=max(0,j) if j>a else 0
        tr+=max(x.h-x.l,abs(x.h-y.c),abs(x.l-y.c))
        if m>=i-236:
            dx=100*abs(up-down)/max(1e-10,up+down)
            vals.append(dx)
            if len(vals)==14:avg=sum(vals)/14
            elif len(vals)>14:avg=(13*avg+dx)/14
    return avg,100*(up-down)/tr

def audit(b,r):
    i=r['i'];j=i-r['bars']-1;d=r['d']
    assert i>250
    adx,diff=corroborate(b,j)
    assert abs(adx-r['adx'])<0.01 and abs(diff*d-r['di'])<0.01
    assert r['target']==(max(b[j].h,b[j+1].h) if d>0 else min(b[j].l,b[j+1].l))/4
    assert r['depth']==r['room']+7 and abs(r['entry']-r['stop'])==abs(r['entry']-r['target'])
    for name,slip,thru in [('base',0,0),('entry',1,0),('through',0,1),('both',1,1)]:
        entry=4*r['entry']+d*slip;target=4*r['target'];risk=2*entry-target
        finish=r[name+'_exit']
        if not finish:continue
        path=b[i+1:finish+1]
        highs=[v.h if d==1 else -v.l for v in path]
        lows=[v.l if d==1 else -v.h for v in path]
        assert max(highs[:-1],default=-1e10)<target*d+thru and min(lows[:-1],default=1e10)>risk*d
        if highs[-1]>=target*d+thru:assert r[name+'_net']==r['room']-slip-2
        else:assert lows[-1]<=risk*d and r[name+'_net']==min(risk*d,path[-1].o*d)-entry*d-2

def decide(p):
    ev,days=generate(p);b,_=get(p)
    table=[];ledger=[];groups=[]
    # All rules below require a fresh swing, retained EMA order and trend-side or flat slow slope.
    def choice(th=35,lo=18,hi=24,gap=12):
        return [r for r in local(ev,threshold=th,lo=lo,hi=hi) if r['gap']>=gap and r['a8']>=40 and r['a24']>=45]
    focus=choice()
    names={'EMA plus ADX':focus,'EMA only':[r for r in local(ev,threshold=0,guard='EMA only') if r['gap']>=12],
           'ADX only':local(ev),'EMA wide 14-21':[r for r in ev if r['bars']<=6 and r['end_slope']>=0 and 14<=r['room']<=21 and rules(r)['EMA wide']],
           'Morning ADX20':[r for r in local(ev,threshold=20,lo=14,hi=18) if r['time']<'08:00'],
           'Reference':[r for r in local(ev,lo=14,hi=21,guard='EMA only',count=(3,4))]}
    assert len(names['EMA plus ADX']) in (34,10)
    checks={'base':focus,'Exclude 3 irregular dates':[r for r in focus if r['day'] not in ('2026-11-05','2026-11-26','2026-11-27')],
            'Pace >= 15s':[r for r in focus if r['pace6']>=15],
            'Breakout >= 8':[r for r in focus if r['new_by']>=8],
            '24 touch':[r for r in focus if r['touch']=='24'],
            '3-4 bars':[r for r in focus if r['bars'] in (3,4)]}
    for gap in [8,10,11,13,14,15]:checks['gap '+str(gap)]=choice(gap=gap)
    for th in [20,25,30,32,33,34,36,37,38,40]:checks['ADX '+str(th)]=choice(th=th)
    for lo,hi in [(9,13),(14,17),(14,21),(16,24),(17,24),(19,24),(20,24),(18,22),(18,23),(18,25),(18,26),(25,30)]:
        checks[str(lo)+' to '+str(hi)]=choice(lo=lo,hi=hi)
    checked=set()
    for name,raw in list(names.items())+list(checks.items()):
        for pol in ('first','am','all','plan'):
            ts=list(trades(raw,pol));base=metrics(ts)
            a=[r for r in ts if r['day']<days[20 if p=='Z' else 16]]
            stress={}
            for method in ['entry','through','both','old']:
                mm=metrics(list(trades(raw,pol,method)),method)
                stress[method]=mm['net']-(mm['n']-mm['open'] if method=='both' else 0) if mm['open']==0 else None
            row=dict(name=name,policy=pol,**base,earlier=metrics(a)['net'],later=base['net']-metrics(a)['net'],**stress)
            (groups if name in names else table).append(row)
            if name in names and pol=='first':
                for r in ts:
                    if r['i'] not in checked:
                        audit(b,r)
                        checked.add(r['i'])
                    ledger.append(dict(name=name,**r))
    print(p,'audited',len(checked),'distinct entries')
    for suffix,rows in [('shortlist',groups),('sensitivity',table),('firsts',ledger)]:
        write(OUT/(p+'_'+suffix+'.csv'),rows)
    # Day resampling preserves skipped sessions. Estimates are conditional on the selected rule.
    rng=np.random.default_rng(181824)
    res=[]
    for name,g in names.items():
        t=list(trades(g));daily={r['day']:r for r in t}
        a=np.array([[int(d in daily),int(d in daily and daily[d]['base_net']>0),daily[d]['base_net'] if d in daily else 0] for d in days])
        n,w,x=a[rng.integers(len(days),size=(20000,len(days)))].sum(axis=1).T
        ok=n>0
        l,h=np.percentile(w[ok]/n[ok]*100,[2.5,97.5])
        lo,hi=np.percentile(x[ok]/n[ok],[2.5,97.5])
        res.append(dict(name=name,rate_low=l,rate_high=h,mean_low=lo,mean_high=hi,minus_best=a[:,2].sum()-a[:,2].max()))
    write(OUT/(p+'_bootstrap.csv'),res)
if __name__=='__main__':
    for p in 'ZU':decide(p)
