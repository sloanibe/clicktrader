"""Chronological replay. All prices, distances and costs are integer MES ticks."""
from dataclasses import dataclass
import numpy as np
import pandas as pd
from numba import njit,prange
from prepare import CACHE, OUT, log

START,EARLY,CUTOFF = 23400,28800,39600
# Returns total, first trade, count, time of goal (-1 if missed), worst cumulative
# marked loss from flat, wins, gross ticks, longest losing streak, gross goal time
COLS='net first trades goal low wins gross streak gross_goal'.split()
LEDGER='signal entry exit side price target stop pnl net low reason'.split()

@dataclass
class Panel:
    df: pd.DataFrame
    data: np.ndarray
    bounds: np.ndarray
    days: np.ndarray

def load(*parts):
    df=pd.read_pickle(CACHE/'sessions.pkl')
    df=df[df.split.isin(parts)].reset_index(drop=True)
    days=df.session.unique()
    bounds=[]
    for d,g in df.groupby('session'):
        end=36000 if d==20261127 else 46800
        active=g.index[g.t>=START]
        # Early close uses a 10 minute entry buffer.
        bounds.append([active[0],g.index[g.t>=min(CUTOFF,end-600)][0],g.index[g.t>=end][0]])
    return Panel(df,np.ascontiguousarray(df[['o','h','l','c','t']].values,dtype=float),
                 np.array(bounds,dtype=np.int64),days)

@njit(cache=True)
def outcome(a,i,d,take,stop,end,cost=3,through=0,maxbars=0):
    entry=a[i,0]
    low=0
    for j in range(i,end+1):
        op,h,l,c,_=a[j]
        adv=entry-l if d==1 else h-entry
        fav=h-entry if d==1 else entry-l
        # Stops get priority. Charge a gap through the stop at the open.
        if adv>=stop:
            loss=max(stop,-d*(op-entry))
            return j,-loss-cost,-loss-cost,-1
        low=min(low,-adv-cost)
        if fav>=take+through:
            return j,take-cost,low,1
        if j==end or (maxbars and j-i+1>=maxbars):
            return j,(c-entry)*d-cost,low,0
    raise ValueError('bad entry index')

@njit(cache=True)
def replay(a,start,cut,end,signals,policy,out,ledger,cost=3,through=0,delay=0):
    # take=0 targets the remaining daily deficit up to 42 chart ticks.
    take,stop,cap,budget,cool,maxbars,minutes=policy
    i=start
    net=gross=n=first=wins=low=streak=worst=0
    goal=gross_goal=-1.
    while i<cut and n<cap and net-stop-cost>=-budget:
        if a[i,4]>=START+minutes*60: break
        d=signals[i]
        if d==0:
            i+=1
            continue
        ent=i+1+delay
        if ent>end or (delay and ent-1>=cut): break
        tp=take if take else min(42,7-net+cost)
        j,pnl,mae,reason=outcome(a,ent,d,tp,stop,end,cost,through,maxbars)
        if not n: first=pnl
        low=min(low,net+mae)
        n+=1
        net+=pnl
        gross+=pnl+cost
        wins+=pnl>0
        streak=streak+1 if pnl<0 else 0
        worst=max(worst,streak)
        if ledger.size:
            ledger[n-1,:]=np.array([float(i),ent,j,d,a[ent,0],tp,stop,pnl,net,low,reason])
        if gross>=7 and gross_goal<0: gross_goal=a[j,4]
        if net>=7:
            goal=a[j,4]
            break
        # No entry using the same bar in which the position was closed.
        i=j+1+cool
    out[0]=net
    out[1]=first
    out[2]=n
    out[3]=goal
    out[4]=low
    out[5]=wins
    out[6]=gross
    out[7]=worst
    out[8]=gross_goal

@njit(cache=True,parallel=True)
def sweep(a,bounds,signals,policies):
    # Aggregate across all sessions. Keep misses and no-trades in denominator.
    result=np.zeros((len(signals),len(policies),11))
    for si in prange(len(signals)):
        v=np.empty(9)
        ledger=np.empty((0,0))
        for di in range(len(bounds)):
            st,cut,end=bounds[di]
            for pi in range(len(policies)):
                replay(a,st,cut,end,signals[si],policies[pi],v,ledger)
                r=result[si,pi]
                r[0]+=v[0]
                r[1]+=v[3]>=0
                r[2]+=0<=v[3]<=EARLY
                r[3]+=v[2]
                r[4]+=v[1]>0
                r[5]+=v[2]>0
                r[6]=min(r[6],v[0])
                r[7]=min(r[7],v[4])
                r[8]+=v[5]
                r[9]+=max(-v[0],0)
                r[10]+=v[0]**2
    return result

def run(panel,sig,policy,cost=3,through=0,delay=0):
    results=[]
    trades=[]
    for day,(st,cut,end) in zip(panel.days,panel.bounds):
        v=np.zeros(9)
        ledger=np.zeros((policy[2],11))
        replay(panel.data,st,cut,end,sig,np.array(policy),v,ledger,cost,through,delay)
        results.append([day,*v])
        for row in ledger[:int(v[2])]:
            i,e,j=map(int,row[:3])
            trades.append([day,*row,panel.data[i,4],panel.data[j,4],panel.df.id.iat[i]])
    return (pd.DataFrame(results,columns=['day']+COLS),
            pd.DataFrame(trades,columns=['day']+LEDGER+['time','exit_time','bar_id']))

@njit(cache=True)
def labels(a,bounds,take,stop):
    y=np.full((len(a),2,3),np.nan)
    for st,cut,end in bounds:
        for i in range(st,cut):
            for side in range(2):
                j,net,low,_=outcome(a,i+1,side*2-1,take,stop,end)
                y[i,side,0]=net
                y[i,side,1]=j-i
                y[i,side,2]=low
    return y

def map_opportunities(panel):
    a=panel.data
    side=(a[:,3]==a[:,1]).astype(int)
    rows=[]
    for take,stop in [(10,7),(10,10),(10,14),(10,21),(10,28),(14,14),(21,14),(28,21)]:
        y=labels(a,panel.bounds,take,stop)
        for method in ['with','against']:
            chosen=y[np.arange(len(a)),side if method=='with' else 1-side]
            for day,(s,c,e) in zip(panel.days,panel.bounds):
                z=chosen[s:c]
                win=z[:,0]>=7
                rows.append(dict(day=day,method=method,target=take,stop=stop,
                    signals=len(z),success=win.sum(),net=z[:,0].sum(),
                    next_bar_same=np.mean(side[s:c]==side[s+1:c+1]),
                    median_win_bars=np.median(z[win,1]) if win.any() else np.nan,
                    wins_within_3=sum(win&(z[:,1]<=3)),wins_low_risk=sum(win&(z[:,2]>=-6))))
    return pd.DataFrame(rows)
if __name__=='__main__':
    panel=load('discovery')
    df=map_opportunities(panel)
    df.to_csv(OUT/'opportunities.csv',index=False)
    a=df.groupby(['method','target','stop'])[['net','success','signals']].sum()
    log('All-bar discovery map. Success probability and net ticks per hypothetical trade')
    print(pd.DataFrame(dict(win=a.success/a.signals,net=a.net/a.signals)))
    log('Warming replay engine')
    sweep(panel.data,panel.bounds,np.ones((2,len(panel.data)),dtype=np.int8),
          np.array([[10,14,3,48,0,0,270]]))
