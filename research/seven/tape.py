"""Stress the fitted rule against recorded quote updates. No bid/ask pairing assumed."""
from pathlib import Path
import numpy as np
import pandas as pd
from numba import njit
from engine import load,OUT,log,Panel,run
from prepare import ASK,integer,quotes,native
from validate import read
from signals import Bank

@njit(cache=True)
def nextquote(a,i):
    # Read one row from a quote file at a verified row boundary.
    while a[i]!=44: i+=1
    h,i=integer(a,i+1)
    m,i=integer(a,i+1)
    s,i=integer(a,i+1)
    p,i=integer(a,i+1)
    p*=4
    if a[i]==46:
        start=i+1
        cents,i=integer(a,start)
        if i-start==1: cents*=10
        p+=cents//25
    while i<len(a) and a[i]!=10: i+=1
    return 3600*h+60*m+s,p,i+1

@njit(cache=True)
def tape_exit(a,offset,ask,ts,d,tp,wait,through):
    t=ts
    while t<ts+wait:
        t,ask,offset=nextquote(a,offset)
    while offset<len(a):
        t,p,offset=nextquote(a,offset)
        distance=(p-ask)*d
        if distance<=-23: return distance-3,ask,t,offset
        if distance>=tp+through: return tp-3,ask,t,offset
        if t>=46800: return distance-3,ask,t,offset
    raise ValueError('incomplete tape')

def replay_quotes(p,files):
    sig=Bank(p).signal(read(OUT/'in_sample.json')[0]['rule'])
    records=[]
    offsets=p.df.offset.to_numpy(dtype=np.int64)
    for day,(st,cut,end) in zip(p.days,p.bounds):
        a=files[0] if day<=20260702 else files[-1]
        for wait,through in [(0,0),(0,1),(1,0),(1,1)]:
            pnl=0
            i=st
            for attempt in [1,2]:
                while i<cut and not sig[i]: i+=1
                if i>=cut or pnl-26 < -63: break
                side=sig[i]
                price=p.data[i+1,0]
                ts=int(p.data[i,4])
                ask=int(p.df.ask.iat[i])
                # Fill at confirming quote or at the first quote in the next
                # stamped second. Stops include any overshoot and limits fill at target.
                gain,fill,tm,off=tape_exit(a,offsets[i],ask,ts,side,10-pnl,wait,through)
                pnl+=gain
                records.append(dict(day=day,wait=wait,through=through,attempt=attempt,
                     signal_sec=ts,exit_sec=tm,side=side,chart=price,quote=fill,
                     slippage=(fill-price)*side,pnl=gain,net=pnl))
                if pnl>=7: break
                # Count the bar containing the exit before skipping the next 12.
                i=i+1+np.searchsorted(offsets[i+1:end+1],off)+13
    return pd.DataFrame(records)

def check_partial():
    z=native()
    rows=[]
    traces=[]
    for day in [20261030,20261105,20261126]:
        y=z[z.day==day]
        start=y.index[y.t>=23400][0]
        ix=y.loc[start:]
        gaps=np.flatnonzero(ix.t.diff()>900)
        last=start+gaps[0]-1 if len(gaps) else ix.index[-1]
        df=z.loc[start-160:last].reset_index(drop=True)
        data=df[['o','h','l','c','t']].to_numpy()
        s=read(OUT/'in_sample.json')[0]
        poly=s['policy']
        p=Panel(df,data,np.array([[160,len(df)-1,len(df)-1]]),np.array([day]))
        x,t=run(p,Bank(p).signal(s['rule']),poly)
        traces.append(t)
        resolved=bool(len(t) and t.reason.iloc[-1]!=0 and (x.goal.iloc[0]>=0 or x.net.iloc[0]<=-52))
        finished=bool(len(t) and t.reason.iloc[-1]!=0 and x.goal.iloc[0]>=0)
        rows.append(dict(day=day,through=df.t.iat[-1],trades=len(t),
                      hit=finished,resolved=resolved,net_so_far=x.net.iloc[0] if len(t) and t.reason.iloc[-1]!=0 else None))
    pd.DataFrame(rows).to_csv(OUT/'partial.csv',index=False)
    pd.concat(traces).to_csv(OUT/"partial_trades.csv",index=False)
    log("Outside the full sample",rows)

def verify():
    p=load('discovery')
    fs=[np.memmap(f,dtype=np.uint8,mode='r') for f in ASK]
    tape=replay_quotes(p,fs)
    tape.to_csv(OUT/'quote_audit.csv',index=False)
    for (wait,through),x in tape.groupby(['wait','through']):
        end=x.groupby('day').net.last()
        log('Quote replay next-second',wait,'through',through,'hits',sum(end>=7),'of',len(end),
            'total',end.sum(),'worst',end.min(),'entry price changed',sum(x.slippage!=0))
    check_partial()
    # External diagnostic only. This older, single-session file has only bids
    # and the timezone is unconfirmed. Use the same clock assumption throughout.
    path=Path('/mnt/e/MultiChartsExports/MESM26-CQG-CME-Futures-Tick-Bid.csv')
    if path.exists():
        df=quotes(path)
        st=df.index[df.t>=23400][0]
        cut=df.index[df.t>=39600][0]
        end=df.index[df.t>=46800][0]
        q=Panel(df,df[['o','h','l','c','t']].to_numpy(),np.array([[st,cut,end]]),np.array([20260504]))
        sample=replay_quotes(q,[np.memmap(path,dtype=np.uint8,mode='r')])
        sample.to_csv(OUT/'may_bid.csv',index=False)
        print(sample.to_string(index=False))

if __name__=='__main__': verify()
