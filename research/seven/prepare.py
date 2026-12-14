"""Build 7-tick bars from ask updates, and independently audit the native OHLC export."""
from pathlib import Path
import hashlib
from datetime import datetime
import numpy as np
import pandas as pd
from numba import njit

CACHE = Path('cache')
OUT = Path('results')
OUT.mkdir(exist_ok=True)
CACHE.mkdir(exist_ok=True)
ASK = [Path('/mnt/c/Users/Mark/Desktop/tick_data/MESU26-Tick-Ask.csv'),
       Path.home()/'tick_data/MESU26-Tick-Ask-2.csv']
Z = Path('/mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-12-09_235306.csv')

def log(*items):
    line = datetime.now().strftime('%H:%M:%S')+'  '+' '.join(map(str,items))
    print(line, flush=True)
    with open(OUT/'progress.log','a') as f:
        print(line,file=f)

@njit(cache=True)
def integer(a,i):
    n=0
    while i<len(a) and 48<=a[i]<=57:
        n=n*10+(a[i]-48)
        i+=1
    return n,i

@njit(cache=True)
def from_asks(a):
    # Close only on a break outside a seven-tick box. Record the actual confirming
    # quote as well as the chart open, which can differ on a jump.
    i=0
    while a[i]!=10: i+=1
    i+=1
    bars=np.empty((1000000,9),np.int64)
    n=ticks=0
    last=-1
    while i<len(a):
        m,i=integer(a,i)
        d,i=integer(a,i+1)
        y,i=integer(a,i+1)
        hh,i=integer(a,i+1)
        mm,i=integer(a,i+1)
        ss,i=integer(a,i+1)
        p,i=integer(a,i+1)
        p*=4
        if a[i]==46:
            start=i+1
            cents,i=integer(a,start)
            if i-start==1: cents*=10
            assert cents%25==0 and cents<100
            p+=cents//25
        assert a[i]==44 and y==2026 and 20000<p<40000
        while i<len(a) and a[i]!=10: i+=1
        i+=1
        t=(y*10000+m*100+d)*100000+hh*3600+mm*60+ss
        assert t>=last
        if last<0 or t-last>1800 and (hh>=14 or hh<6):
            o=h=l=p
        last=t
        while p>l+7 or p<h-7:
            up=p>l+7
            if up: h=l+7
            else: l=h-7
            c=h if up else l
            assert n<len(bars)
            bars[n,0]=t//100000
            bars[n,1]=t%100000
            bars[n,2]=o
            bars[n,3]=h
            bars[n,4]=l
            bars[n,5]=c
            bars[n,6]=p
            bars[n,7]=ticks
            bars[n,8]=i
            n+=1
            o=h=l=c+(1 if up else -1)
        h=max(h,p)
        l=min(l,p)
        ticks+=1
    return bars[:n],ticks

def quotes(path):
    dest=CACHE/(path.stem+'.npz')
    if not dest.exists():
        log('Building 7-tick range bars from',path.name)
        a=np.memmap(path,dtype=np.uint8,mode='r')
        x,n=from_asks(a)
        np.savez(dest,bars=x,ticks=n,sha=hashlib.sha256(a).hexdigest())
    with np.load(dest) as z:
        df=pd.DataFrame(z['bars'],columns=['day','t','o','h','l','c','ask','seq','offset'])
        df['id']=np.arange(len(df))
        log(path.name, int(z['ticks']),'quotes,',len(df),'bars. SHA256',str(z['sha']))
    return df

def native():
    log('Reading only contract, bar ID, timestamp and OHLC from',Z.name)
    df=pd.read_csv(Z,usecols=range(7))
    assert (df.Contract=='MESZ26').all()
    log(len(df),'native rows. SHA256',hashlib.sha256(Z.read_bytes()).hexdigest())
    ts=pd.to_datetime(df.Time)
    for k in 'Open High Low Close'.split():
        df[k[0].lower()]=(df[k]*4).astype(int)
        assert (df[k[0].lower()]==df[k]*4).all()
    df['t']=(ts-ts.dt.normalize()).dt.total_seconds()
    df['day']=ts.dt.strftime('%Y%m%d').astype(int)
    df['id']=df.BarNumber
    df['ask']=0
    return df[['day','t','o','h','l','c','ask','id']]

def build():
    audit=[]
    data=[]
    for source,df in [('ask', quotes(f)) for f in ASK]+[('native',native())]:
        for day,x in df.groupby('day'):
            close=36000 if day==20261127 else 46800
            ix=x.index[(x.t>=23400)&(x.t<close)]
            if not len(ix): continue
            start=ix[0]
            y=df.loc[max(0,start-160):ix[-1]+1].copy()
            a=x.loc[ix]
            gap=a.t.diff().max()
            reason=''
            if day in (20260907,20261126): reason='cash holiday'
            elif a.t.iloc[0]>23580 or a.t.iloc[-1]<close-360 or len(y)!=len(ix)+161: reason='incomplete coverage'
            elif gap>900: reason='gap above 15 min'
            elif (y.h-y.l!=7).any() or ((y.c!=y.h)&(y.c!=y.l)).any(): reason='invalid OHLC'
            elif (y.id.diff().dropna()!=1).any() or (a.t.diff()<0).any(): reason='nonsequential'
            split='discovery' if source=='ask' else 'validation' if day<=20261118 else 'test'
            audit.append(dict(day=day,source=source,split=split if not reason else 'exclude',
                              reason=reason,bars=len(ix),first=a.t.iloc[0],last=a.t.iloc[-1],gap_s=round(gap,2)))
            if reason: continue
            y['session']=day
            y['split']=split
            y['t']=y.t.astype(float)
            y.loc[y.day<day,'t']-=86400
            assert y.day.iloc[-1]==day and np.all(np.diff(y.t)>=0)
            data.append(y)
    pd.DataFrame(audit).to_csv(OUT/'coverage.csv',index=False)
    df=pd.concat(data,ignore_index=True)
    df.to_pickle(CACHE/'sessions.pkl')
    log('Eligible sessions',df.groupby('split').session.nunique().to_dict())
    log('Excluded',[(d['day'],d['reason']) for d in audit if d['reason']])
if __name__=='__main__': build()
