"""Independent opening-range, regime and aggregate-signal experiments."""
import json
import numpy as np
import pandas as pd
from engine import load, sweep, run, OUT,log
from signals import Bank, lag
from validate import read, utility, stats
from itertools import product

def alternative_signals(p):
    b=Bank(p)
    d=b.d
    # Signal agreement. For each family take one vote per bar, using only the
    # strongest discovery rule. The outcome of an open trade is never a feature.
    by_family={}
    for s in read(OUT/'shortlist.json'):
        family=s['rule'][0]
        if family not in by_family: by_family[family]=b.signal(s['rule'])
    votes=np.stack(list(by_family.values())).sum(axis=0)
    for threshold,wait,agree in product([1,2,3,4,5,6],[0,5,15],[0,1,-1]):
        side=np.sign(votes)
        use=(np.abs(votes)>=threshold)&(b.t>=23400+wait*60)
        if agree: use&=(side*d==agree)
        yield ['vote',threshold,wait,agree],np.where(use,side,0).astype(np.int8)

    # Capture the opening range using only completed bars. Look for a fresh
    # crossing or the first rejection after a return into the range.
    for minutes in [1,3,5,10,15,30,45]:
        hi=np.full(len(d),np.nan)
        lo=hi.copy()
        for st,cut,end in p.bounds:
            ix=np.where(b.t[st:cut]<23400+60*minutes)[0]
            if not len(ix): continue
            j=st+ix[-1]+1
            hi[j:end]=b.h[st:j].max()
            lo[j:end]=b.l[st:j].min()
        for scale,mode,side in product([0,.125,.25,.5,1],['cross','reject'],[1,-1]):
            h=hi+scale*(hi-lo)
            l=lo-scale*(hi-lo)
            if mode=='cross':
                direction=(b.c>h).astype(int)-(b.c<l)
            else:
                direction=((b.h>=h)&(b.c<h)).astype(int)-((b.l<=l)&(b.c>l))
            yield ['range',minutes,scale,mode,side],(direction*side).astype(np.int8)

    # Is the current session persistent or reversing? Estimate on a trailing
    # window, then trade the prevailing behavior or a regime transition.
    for k in [1,3,6]:
        step=d*(b.c-lag(b.c,k))
        past=lag(d,k)*(b.c-lag(b.c,k))
        for n in [12,32,64,120]:
            value=pd.Series(past).rolling(n).mean().fillna(0).to_numpy()
            for boundary,orientation,kind in product([0,.75,1.5,2.25],[1,-1],['start','extend','extreme']):
                if kind=='start': use=b.flip
                elif kind=='extend': use=(b.run>=2)
                else: use=(step>=7)
                yield ['regime',k,n,boundary,orientation,kind],np.where(
                    use&(np.abs(value)>boundary),d*np.sign(value)*orientation,0).astype(np.int8)

# Prefer the exact deficit after losses. Include fixed 7-tick net wins,
# smaller wins, wider runners, and timeouts. Per-day planned loss <= 62 ticks.
ALT=np.array([(tp,sl,cap,risk,cool,bars,mins)
    for tp,sl in [(7,7),(8,10),(10,7),(10,14),(10,21),(10,28),(14,14),(21,14),(28,21),
                  (0,7),(0,10),(0,14),(0,18),(0,21),(0,24),(0,28)]
    for cap,risk,cool,bars,mins in [(1,35,0,0,270),(4,52,0,0,270),(6,62,4,0,270),
        (4,52,0,0,90),(5,62,8,0,90),(4,52,0,6,270)]])
def explore():
    disc=load('discovery')
    specs,sigs=zip(*alternative_signals(disc))
    v=sweep(disc.data,disc.bounds,np.stack(sigs),ALT)
    net,hits,early,num,first,active,worst,low,wins,losses,squares=np.moveaxis(v,-1,0)
    score=(net.clip(max=224)+hits*10+early*7-num*.4)/32 + .05*low
    val=load('validation')
    signals=dict((tuple(k),v) for k,v in alternative_signals(val))
    picked={}
    records=[]
    for family in ['vote','range','regime']:
        mask=np.array([s[0]==family for s in specs])
        z=np.where(mask[:,None]&(active>=24),score,-np.inf)
        used=set()
        for pos in np.argsort(-z.ravel()):
            i,j=map(int,divmod(pos,len(ALT)))
            if i in used or not np.isfinite(z[i,j]): continue
            used.add(i)
            policy=ALT[j]
            sig=signals[tuple(specs[i])]
            x=run(val,sig,policy)[0]
            u=.6*utility(x)+.25*utility(run(val,sig,policy,through=1)[0])+.15*utility(run(val,sig,policy,delay=1)[0])
            records.append(dict(family=family,i=i,j=j,utility=u,discovery_hits=int(hits[i,j]),
                discovery_net=int(net[i,j]),**stats(x)))
            if len(used)==8: break
        best=max([r for r in records if r['family']==family],key=lambda r:r['utility'])
        i,j=best['i'],best['j']
        picked[family]=dict(rule=specs[i],policy=ALT[j].tolist(),id=i,pid=j,discovery=v[i,j].tolist())
    pd.DataFrame(records).to_csv(OUT/'alternative.csv',index=False)
    (OUT/'other_locked.json').write_text(json.dumps(picked,indent=1))
    log('Additional discovery tests',hits.size,'max completions',int(hits.max()),'of 32. Locked one per family.')
if __name__=='__main__': explore()
