"""Falsification checks. All variants are diagnostic, never a new selection."""
from engine import load,run,labels,OUT,log
from signals import Bank
from validate import read
from evaluate import extended
import pandas as pd
import numpy as np

def challenge():
    s=read(OUT/'in_sample.json')[0]
    p=load('discovery','validation','test')
    b=Bank(p)
    sig=b.signal(s['rule'])
    policy=s['policy']
    tests=[]
    for skip in (0,1,2,3,5,10,15,30,45,60,90,120,150,180):
        for direction in (1,-1):
            use=sig*direction
            use[b.t<23400+skip*60]=0
            z=run(p,use,policy)[0]
            tests.append(dict(minutes_after_open=skip,direction=direction,**extended(z)))
    grid=pd.DataFrame(tests)
    grid.to_csv(OUT/'start_time.csv',index=False)
    print(grid[grid.direction==1].to_string(index=False))

    # Use the same daily state machine but throttle entry to the first bar open
    # after an observable completed bar at least dt seconds after signal.
    for delay in [.25,1.,3.,10.]:
        # Use separate loop so later signals cannot overwrite earlier pending orders.
        from engine import outcome
        nets=[]
        for day,(st,cut,end) in zip(p.days,p.bounds):
            if day<20261001: continue
            i=st
            net=0
            while i<cut and -26<=net<7:
                if not sig[i]:
                    i+=1
                    continue
                j=i
                while j<cut and b.t[j]<b.t[i]+delay: j+=1
                if j>=cut: break
                k,pnl,_,_=outcome(p.data,j+1,sig[i],10-net,23,end)
                net+=pnl
                i=k+13
            nets.append(net)
        log('Native fill proxy, next completed bar at least',delay,'s later.',sum(n>=7 for n in nets),
            'of 26, net',sum(nets))

    y=labels(p.data,p.bounds,10,23)
    rows=[]
    for day,(st,cut,end) in zip(p.days,p.bounds):
        idx=np.flatnonzero(sig[st:cut])+st
        next_free=st
        for rank,i in enumerate(idx):
            pnl,bars,low=y[i,int(sig[i]>0)]
            if i<next_free: continue
            next_free=i+int(bars)+1
            rows.append(dict(day=day,first=rank==0,signal_seconds=b.t[i],net=pnl,low=low,bars=bars))
    df=pd.DataFrame(rows)
    df.to_csv(OUT/'repeat_signals.csv',index=False)
    for first,group in df.groupby('first'):
        log('First' if first else 'Later non-overlapping','signals at fixed 10/23.',len(group),'trades.',
            round((group.net>0).mean()*100,1),'% won, mean net ticks',round(group.net.mean(),2))
if __name__=='__main__': challenge()
