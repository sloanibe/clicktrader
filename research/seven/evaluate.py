"""Replay frozen strategies. Never choose parameters using these results."""
import hashlib
import numpy as np
import pandas as pd
from engine import load, run, OUT, CACHE, log
from signals import Bank
from learned import ml_signals
from validate import read,forecasting,stats,stream
from alternative import alternative_signals

def ruleset():
    lock=read(OUT/'locked.json')
    assert lock.pop('pullback')==lock['primary']
    lock.update(read(OUT/'other_locked.json'))
    return lock

def streams(p,ml):
    b=Bank(p)
    other={tuple(k):s for k,s in alternative_signals(p)}
    locked=ruleset()
    for name,s in locked.items():
        if name in ('vote','regime','range'): sig=other[tuple(s['rule'])]
        else: sig=stream(b,ml,s)
        yield name,sig,s['policy']
    for name,sg in [('follow',1),('fade',-1)]:
        yield name,(b.d*sg).astype(np.int8),[10,28,1,35,0,0,270]

def extended(x):
    m=stats(x)
    curve=np.cumsum(np.r_[0,x.net])
    peak=np.maximum.accumulate(curve)
    m.update(by7=sum(x.goal.between(0,25200)),by730=sum(x.goal.between(0,27000)),
             gross_hits=sum(x.gross_goal>=0),gross=int(x.gross.sum()),
             loss_days=sum(x.net<0),streak=int(x.streak.max()),
             drawdown=int(max(peak-curve)),marked_dd=int(max(peak[:-1]-curve[:-1]-x.low.to_numpy())),
             mean=round(x.net.mean(),3))
    return m

def evaluate():
    digest=hashlib.sha256(b''.join((OUT/f).read_bytes() for f in ['locked.json','other_locked.json'])).hexdigest()
    log('Opening chronological test with frozen file hash',digest)
    daily=[]
    trades=[]
    results=[]
    for split in ['discovery','validation','test']:
        if split=='discovery':
            p=load('discovery')
            ml=[s for r,s in ml_signals(np.load(CACHE/'walk.npy'))]
        else: p,ml=forecasting(split=='test')
        for name,sig,policy in streams(p,ml):
            for scenario,cost,through,delay in [('base',3,0,0),('trade_through',3,1,0),('delay_bar',3,0,1),
                                                ('extra_cost',4,0,0),('combined',4,1,0)]:
                pol=policy.copy()
                if cost>3 and pol[0]: pol[0]+=cost-3
                x,t=run(p,sig,pol,cost,through,delay)
                if name=='model' and split=='discovery': x=x.iloc[12:]
                results.append(dict(split=split,strategy=name,scenario=scenario,**extended(x)))
                if scenario=='base':
                    daily.append(x.assign(split=split,strategy=name))
                    trades.append(t.assign(split=split,strategy=name))
                    if split=='test': log('Test',name,stats(x))
    df=pd.concat(daily,ignore_index=True)
    df.to_csv(OUT/'daily.csv',index=False)
    pd.concat(trades,ignore_index=True).to_csv(OUT/'trades.csv',index=False)
    pd.DataFrame(results).to_csv(OUT/'scorecard.csv',index=False)
    print(pd.DataFrame(results).query('scenario=="base"').to_string(index=False))
    print(df.query('strategy=="primary" and split=="test"').to_string(index=False))
if __name__=='__main__': evaluate()
