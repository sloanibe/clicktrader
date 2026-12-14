"""Retrospective comparison. No recovery trades. Run from research/seven."""
import json
import numpy as np
import pandas as pd
from engine import load, Panel, outcome, START, EARLY
from prepare import OUT, Z, native
from signals import Bank, lag, rules, ma

DEST=OUT/'pullbacks'
DEST.mkdir(exist_ok=True)
BRACKETS=[(7,7),(7,15),(7,16),(15,15)]
PRIMARY=json.loads((OUT/'locked.json').read_text())['primary']['rule']
def note(*args):
    line=' '.join(map(str,args))
    print(line,flush=True)
    with open(DEST/'run.log','a') as f: print(line,file=f)

def report_prior():
    specs=list(rules())
    t=[r for r in specs if r[0]=='touch' and r[1:3]==(8,24) and r[4]=='ema']
    note('Previous random 8/24 EMA touch specs (including reversed controls)',t)
    note('Original frozen pullback',PRIMARY)
    for a in pd.read_csv(OUT/'scorecard.csv').query("strategy=='primary' and scenario=='base'").itertuples():
        note(a.split,a.hits,'/',a.days,'net',a.net)

def ema_set(p):
    """Flip after a pullback to either EMA, in direction of aligned trend."""
    b=Bank(p)
    d=b.d
    # Seed every EMA independently from that morning's pre-open history.
    def avg(n):
        x=np.zeros(len(d))
        for st,_,end in p.bounds:
            sl=slice(st-160,end+1)
            x[sl]=ma(b.c[sl],n,'ema')
        return x
    f,s=avg(8),avg(24)
    direction=(f-s)*d
    trend=((s-lag(s,5))*d>0)&(direction>0)
    approach=np.where(d>0,np.minimum(b.l,lag(b.l)),np.maximum(b.h,lag(b.h)))
    def touches(level):
        gap=(approach-level)*d
        return (gap>=-5)&(gap<=2)&((b.c-level)*d>0)
    fast=touches(f)&((approach-s)*d>2)
    slow=touches(s)
    for name,near in [('EMA8',fast),('EMA24',slow),('Either',fast|slow)]:
        ok=b.flip & trend & near
        yield name,np.where(ok,d,0).astype('int8')
    yield 'Prior',b.signal(PRIMARY)

def make_panel():
    raw=native()
    # November 5 is scorable only if the trade resolves before the gap.
    x=raw[raw.day==20261105]
    st=x.index[x.t>=START][0]
    end=x.index[(x.t>=START)&(x.t.diff()>900)][0]-1
    part=raw.loc[st-160:end].reset_index(drop=True)
    extra=Panel(part,part[['o','h','l','c','t']].to_numpy(dtype=float),
        np.array([[160,len(part)-1,len(part)-1]]),np.array([20261105]))
    return [load('validation'),load('test'),extra]

def first_entries(panel,m):
    first={}
    for day,(st,cut,end) in zip(panel.days,panel.bounds):
        if day not in m.index: continue
        r=m.loc[day]
        ix=np.arange(st,cut)
        a=panel.data[ix]
        match=np.isclose(a[:,4],r.seconds,atol=.0001,rtol=0)&np.all(a[:,:4]==
            np.array([r.EntryOpen,r.EntryHigh,r.EntryLow,r.EntryPrice])*4,axis=1)
        assert match.sum()==1,(day,match.sum())
        first[day]=(int(ix[match][0]),1 if r.Direction=='Long' else -1)
    return first

def replay(p,name,signals,m,partial):
    rows=[]
    for day,(st,cut,end) in zip(p.days,p.bounds):
        if name=='Recorded':
            if day not in m: continue
            i,d=m[day]
        else:
            active=np.flatnonzero(signals[st:cut])
            if not len(active):
                if not partial:
                    for gain,risk in BRACKETS:
                        rows.append(dict(day=day,method=name,reward=gain,risk=risk,active=0,net=0,
                            early=0,strict=0,partial=False,matched=day in m,block=p.df.split.iat[st]))
                continue
            i=st+active[0]
            d=int(signals[i])
        for gain,risk in BRACKETS:
            # Net of 2 ticks spread + 1 tick fees. The 7/7 case is 10/4 in chart ticks.
            tp,sl=gain+3,risk-3
            j,net,low,why=outcome(p.data,i+1,d,tp,sl,end)
            k,strict,_,flag=outcome(p.data,i+1,d,tp,sl,end,3,1)
            if partial and why==0: continue
            if partial and flag==0: strict=np.nan
            rows.append(dict(day=day,method=name,reward=gain,risk=risk,active=1,
                bar=int(p.df.id.iat[i]),side=d,signal_sec=p.data[i,4],price=p.data[i+1,0]/4,
                exit_sec=p.data[j,4],net=net,early=int(net>=7 and p.data[j,4]<=EARLY),
                strict=strict,partial=partial,matched=day in m,block='gap' if partial else p.df.split.iat[st]))
    return rows

def main():
    (DEST/'run.log').write_text('')
    report_prior()
    path=next((Z.parent/'manual_trades').glob('ManualTrades_2026-12-09_232130_*.csv'))
    m=pd.read_csv(path).sort_values('EntryTime').drop_duplicates('EntrySessionDate')
    assert len(m)==9 and (m.ExitMode=='One-range target').all()
    m['seconds']=(pd.to_datetime(m.EntryTime)-pd.to_datetime(m.EntrySessionDate)).dt.total_seconds()
    m.index=m.EntrySessionDate.str.replace('-','').astype(int)
    note(path.name, 'first entries in file',len(m),'original gross ticks',m.GrossTicks.tolist())
    rows=[]
    for p in make_panel():
        matches=first_entries(p,m)
        partial=len(p.days)==1
        for name,sig in [*ema_set(p),('Recorded',None)]:
            rows.extend(replay(p,name,sig,matches,partial))
    df=pd.DataFrame(rows)
    df.to_csv(DEST/'trades.csv',index=False)
    assert len(df[df.method=='Recorded'])==9*len(BRACKETS)
    # Side-by-side ledger of entry choices. Selection uses no outcome information.
    base=df[df.matched].copy()
    assert (base.groupby(['day','method']).size()==len(BRACKETS)).all()
    base['date']=pd.to_datetime(base.day.astype(str),format='%Y%m%d').dt.date
    base['signal_PT']=pd.to_datetime(base.signal_sec,unit='s').dt.strftime('%H:%M:%S.%f').str[:-3]
    base['direction']=base.side.map({1:'Long',-1:'Short'})
    base['bracket']='+'+base.reward.astype(str)+' / -'+base.risk.astype(str)
    idx=['date','method','signal_PT','direction','price']
    table=base.pivot(index=idx,columns='bracket',values='net')
    table[['+7 / -7','+7 / -15','+7 / -16','+15 / -15']].astype(int).to_csv(DEST/'first_entries.csv')
    checks=[]
    for sample,z in [('same_nine',df[df.matched]),('native',df[~df.partial&(df.method!='Recorded')]),
                     ('last_14',df[df.block=='test'])]:
        for (method,gain,risk),x in z.groupby(['method','reward','risk']):
            checks.append(dict(sample=sample,method=method,gain=gain,risk=risk,days=len(x),trades=x.active.sum(),
              wins=(x.net>0).sum(),losses=(x.net<0).sum(),by_8=x.early.sum(),
              net=int(x.net.sum()),through=x.strict.sum(skipna=False)))
    score=pd.DataFrame(checks)
    score.to_csv(DEST/'summary.csv',index=False)
    note(score.to_string(index=False))
    original=pd.read_csv(OUT/'trades.csv').query("strategy=='primary' and split!='discovery'")
    new=df.query("method=='Prior' and reward==7 and risk==7 and not partial")
    np.testing.assert_array_equal(original.bar_id,new.bar)
    np.testing.assert_array_equal(original.side,new.side)
    note('All 26 original native primary signals reproduced. Same-date comparisons include only resolved pre-gap trades on Nov 5.')
if __name__=='__main__': main()
