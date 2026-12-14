"""Independent readable implementation of the fitted rule plus stress tests."""
import numpy as np
import pandas as pd
from itertools import product
from engine import load, run, sweep, OUT, log
from signals import Bank
from evaluate import extended
from validate import read
from robustness import control

def independent(b):
    days=[]
    trades=[]
    for day,(st,cut,end) in zip(b.days,b.bounds):
        pnl=0
        i=st
        while i<cut and pnl>=-26:
            o,h,l,c,t=b.data[i]
            side=1 if c==h else -1
            highs=b.data[i-48:i,1]
            lows=b.data[i-48:i,2]
            local=max(highs[-10:])-min(lows[-10:])
            wide=max(highs)-min(lows)
            distance=max(highs[-10:])-c if side==1 else c-min(lows[-10:])
            path=b.data[i-48:i+1,3]
            travel=sum(abs(v-u) for u,v in zip(path,path[1:]))
            prev=b.data[i-5:i]
            if (100*local>35*wide or 20*distance>local or
                4*(c-path[0])*side < -travel or all((v[3]==v[1])==(side==1) for v in prev)):
                i+=1
                continue
            d=-side
            entry=b.data[i+1,0]
            tp=10-pnl
            for j in range(i+1,end+1):
                _,high,low,cl,tm=b.data[j]
                if min(d*(high-entry),d*(low-entry))<=-23:
                    amount=-26
                    break
                if max(d*(high-entry),d*(low-entry))>=tp:
                    amount=tp-3
                    break
            else: amount=d*(cl-entry)-3
            pnl+=amount
            trades.append((i,j,d,entry,tp,amount,pnl))
            if pnl>=7: break
            i=j+13
        days.append(pnl)
    return days,trades

def study():
    p=load('discovery','validation','test')
    b=Bank(p)
    s=read(OUT/'in_sample.json')[0]
    r,pol=s['rule'],s['policy']
    sig=b.signal(r)
    x,t=run(p,sig,pol)
    d,tt=independent(p)
    np.testing.assert_array_equal(d,x.net)
    np.testing.assert_array_equal(tt,t[['signal','exit','side','price','target','pnl','net']])
    assert len(d)==58 and len(tt)==66 and x.goal.between(23400,28800).all()
    log('Independent loop agrees on all 66 trades, signals, directions, targets, exits and P&L.')
    x['source']=np.where(x.day<20261001,'ask','native')
    x['peak_loss']= -x.low
    x.to_csv(OUT/'fitted_days.csv',index=False)
    t['chart_entry']=t.price/4
    t['chart_exit']=(t.price+t.side*(t.pnl+3))/4
    t['entry_time_proxy']=t.time
    t['elapsed_seconds']=t.exit_time-t.time
    t.to_csv(OUT/'fitted_trades.csv',index=False)
    print(extended(x),t.elapsed_seconds.describe())
    print(t[t.day.isin(x.day[x.trades>1])].to_string(index=False))
    stress=[]
    for label,cost,through,delay,sec,cap in [('base',3,0,0,0,2),('single',3,0,0,0,1),
        ('trade_through',3,1,0,0,2),('two_through',3,2,0,0,2),('delay_bar',3,0,1,0,2),
        ('extra_cost',4,0,0,0,2),('combined',4,1,0,0,2),('two_cost',5,0,0,0,2),
        ('skip_1_min',3,0,0,60,2),('skip_5_min',3,0,0,300,2)]:
        a=sig.copy()
        a[b.t<23400+sec]=0
        policy=pol.copy()
        policy[2]=cap
        daily=run(p,a,policy,cost,through,delay)[0]
        for src,frame in [('all',daily),('ask',daily[daily.day<20261001]),('native',daily[daily.day>=20261001])]:
            stress.append(dict(scenario=label,source=src,**extended(frame)))
    pd.DataFrame(stress).to_csv(OUT/'fitted_stress.csv',index=False)
    print(pd.DataFrame(stress).query("source=='all'").to_string(index=False))
    prob,_=control(p,sig,pol)
    log('Fitted timing only, random side, expected hits',np.arange(len(prob))@prob)
    params=[]
    signals=[]
    for n,m,a,f,y,q in product([9,10,11],[44,48,52],[.3,.35,.4],[.8,.9,1],[-.35,-.25,-.15],[4,5,6]):
        rule=['coil',n,m,12,'ema','close',a,f,y,q,0,-1]
        params.append([n,m,a,f,y,q])
        signals.append(b.signal(rule))
    policies=np.array([[0,stop,2,63,cool,0,270] for stop,cool in product([22,23,24],[11,12,13])])
    frame=[]
    for j in range(0,len(params),100):
        v=sweep(p.data,p.bounds,np.stack(signals[j:j+100]),policies)
        for i,row in enumerate(v):
            for k,g in enumerate(row):
                frame.append(params[j+i]+[policies[k,1],policies[k,4]]+g[[1,2,0,3,7]].tolist())
    z=pd.DataFrame(frame,columns='short long ratio edge efficiency run stop cool hits early net trades low'.split())
    base=np.array([10,48,.35,.9,-.25,5,23,12])
    z['changes']=(z.iloc[:,:8]!=base).sum(axis=1)
    z.to_csv(OUT/'fitted_neighbors.csv',index=False)
    print(z.groupby('changes')[['net','hits']].median())
    print(z[z.changes<=1].to_string(index=False))
    log(len(z),'fitted neighborhood checks. Median',z.net.median(),'ticks.',int((z.net>0).sum()),'positive.')
if __name__=='__main__': study()
