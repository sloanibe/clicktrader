"""Diagnostics on fixed finalists, including a matched random-side control."""
from itertools import product
import numpy as np
import pandas as pd
from engine import load, run, OUT, log
from evaluate import ruleset,extended
from alternative import alternative_signals
from signals import Bank,lag

def regime(b,k=6,n=12,threshold=1.5):
    moves=lag(b.d,k)*(b.c-lag(b.c,k))
    edge=pd.Series(moves).rolling(n).mean().to_numpy()
    return np.where((np.abs(edge)>threshold)&(b.run>=2),-b.d*np.sign(edge),0).astype(np.int8)

def control(p,sig,pol):
    # Four equally probable first/second directions. Each path consumes its own
    # exit time and waits for the next permitted trigger. Sum over independent days.
    prob=np.array([1.])
    detail=[]
    for day,(st,cut,end) in zip(p.days,p.bounds):
        times=np.flatnonzero(sig[st:cut])+st
        assert len(times)
        hits=[]
        for first,second in product([1,-1],repeat=2):
            s=np.zeros_like(sig)
            s[times]=second
            s[times[0]]=first
            from engine import replay
            v=np.zeros(9)
            replay(p.data,st,cut,end,s,np.array(pol),v,np.empty((0,0)))
            assert v[2]<=2
            hits.append(v[0]>=7)
        odds=float(np.mean(hits))
        prob=np.convolve(prob,[1-odds,odds])
        detail.append(dict(day=day,random_probability=odds))
    return prob,detail

def robustness():
    rows=[]
    scenarios=[]
    ctrl=[]
    locked=ruleset()
    for split in ['discovery','validation','test']:
        p=load(split)
        b=Bank(p)
        pol=locked['regime']['policy']
        sig=regime(b)
        assert np.array_equal(sig,next(s for r,s in alternative_signals(p) if r==locked['regime']['rule']))
        x=run(p,sig,pol)[0]
        prob,days=control(p,sig,pol)
        ctrl+=days
        log(split,'random direction at regime triggers, expected hits',round(np.arange(len(prob))@prob,2),
            'P(at least observed) conditional on this price history',round(sum(prob[sum(x.goal>=0):]),4))
        for a,n,t in product([5,6,7],[10,12,14],[1.25,1.5,1.75]):
            s=regime(b,a,n,t)
            for wait in [3,4,5]:
                alt=pol.copy()
                alt[4]=wait
                z=run(p,s,alt)[0]
                rows.append(dict(split=split,k=a,window=n,threshold=t,wait=wait,**extended(z)))
        for tag,cap,risk,cost,through,wait in [
            ('base',2,62,3,0,0),('one_try',1,62,3,0,0),('two_tries_extra_cost',2,64,4,0,0),
            ('two_tries_extra_through',2,64,4,1,0),('skip_first_minute',2,62,3,0,60),
            ('skip_first_5minutes',2,62,3,0,300),('skip_first_15seconds',2,62,3,0,15)]:
            alt=pol.copy()
            alt[2]=cap
            alt[3]=risk
            s=sig.copy()
            s[b.t<23400+wait]=0
            x=run(p,s,alt,cost,through)[0]
            scenarios.append(dict(split=split,scenario=tag,**extended(x)))
    frame=pd.DataFrame(rows)
    frame.to_csv(OUT/'neighbors.csv',index=False)
    pd.DataFrame(scenarios).to_csv(OUT/'control.csv',index=False)
    pd.DataFrame(ctrl).to_csv(OUT/'random_side.csv',index=False)
    print(frame.groupby('split').net.describe())
    print(pd.DataFrame(scenarios).to_string(index=False))
if __name__=='__main__': robustness()
