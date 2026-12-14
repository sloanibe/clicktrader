"""Causal signals. No future returns, dates, exported indicators or trade history."""
from functools import lru_cache
import numpy as np
import pandas as pd
from numba import njit
from scipy.signal import lfilter

def lag(x,k=1):
    v=np.empty_like(x)
    v[k:]=x[:-k]
    v[:k]=x[0]
    return v

def rolling(x,n,op):
    return getattr(pd.Series(x).rolling(n,min_periods=1),op)().to_numpy()

def ma(x,n,kind):
    if kind=='sma': return rolling(x,n,'mean')
    if kind=='ema':
        alpha=2/(1+n)
        return lfilter([alpha],[1,alpha-1],x-x[0])+x[0]
    if kind=='wma':
        return lfilter(np.arange(n,0,-1)*2/(n*(n+1)),[1.],x-x[0])+x[0]
    if kind=='hma':
        return ma(2*ma(x,n//2,'wma')-ma(x,n,'wma'),round(n**.5),'wma')
    raise ValueError(kind)

@njit(cache=True)
def swings(c,t,delta):
    """Directional changes confirmed by a delta-tick retracement in closes."""
    out=np.zeros((7,len(c)))
    anchor=extreme=0
    d=1
    strength=pace=count=0.
    for i in range(1,len(c)):
        if (c[i]-c[extreme])*d>=0:
            extreme=i
        elif (c[extreme]-c[i])*d>=delta:
            strength=d*(c[extreme]-c[anchor])
            count=extreme-anchor
            pace=strength/max(1.,t[extreme]-t[anchor])
            anchor=extreme
            extreme=i
            d=-d
        out[0,i]=-d
        out[1,i]=strength
        out[2,i]=count
        out[3,i]=pace
        out[4,i]=d*(c[extreme]-c[anchor])
        out[5,i]=extreme-anchor
        out[6,i]=out[4,i]/max(1.,t[extreme]-t[anchor])
    return out

class Bank:
    def __init__(self,panel):
        self.o,self.h,self.l,self.c,self.t=panel.data.T
        self.d=np.where(self.h==self.c,1.,-1.)
        self.flip=self.d!=lag(self.d)
        self.body=np.abs(self.c-self.o)
        self.step=np.abs(self.c-lag(self.c))
        self.dt=np.maximum(0,self.t-lag(self.t))
        self.mid=(self.h+self.l)/2
        self.base=np.zeros(len(self.d))
        self.oh=np.zeros(len(self.d))
        self.ol=np.zeros(len(self.d))
        for st,cut,end in panel.bounds:
            sl=slice(st,end+1)
            self.base[sl]=self.o[st]
            self.oh[sl]=np.maximum.accumulate(self.h[sl])
            self.ol[sl]=np.minimum.accumulate(self.l[sl])
        self.run=np.arange(len(self.d))-np.maximum.accumulate(np.where(self.flip,np.arange(len(self.d)),0))+1
        self.mean=lru_cache(maxsize=220)(self._mean)
        self.feat=lru_cache(maxsize=56)(self._features)
        self.pivot=lru_cache(maxsize=6)(lambda delta: swings(self.c,self.t,delta))

    def _mean(self,n,kind='ema',source='close'):
        x=self.c if source=='close' else self.mid
        return ma(x,n,kind)

    def _features(self,n):
        c=self.c
        move=c-lag(c,n)
        travel=rolling(self.step,n,'sum')
        hi=lag(rolling(self.h,n,'max'))
        lo=lag(rolling(self.l,n,'min'))
        span=np.maximum(1,hi-lo)
        pace=np.maximum(0,self.t-lag(self.t,n))/n
        loc=(2*c-hi-lo)/span
        sd=np.maximum(2, np.nan_to_num(rolling(c,n,'std')))
        z=(c-self.mean(n,'sma'))/sd
        return move/np.maximum(1,travel),hi,lo,span,pace,loc,z

    def signal(self,r):
        family,n,m,k,style,src,x,y,b,q,pace,reverse=r
        d,c,h,l=self.d,self.c,self.h,self.l
        eff,hi,lo,span,speed,loc,z=self.feat(m)
        short=self.feat(n)
        recent=short[0]
        if family in ('touch','cross','channel','stretch'):
            f=self.mean(n,style,src)
            s=self.mean(m,style,src)
            trend=np.sign(f-s)
            slope=s-lag(s,k)
            if family=='touch':
                level=f if q==0 else s
                distance=np.where(d>0,l-level,level-h)
                ok=(self.flip & ((f-s)*d>=x) & (slope*d>=y) &
                    (distance<=b) & (distance>=-k) & ((c-level)*d>=0))
                side=d
            elif family=='cross':
                side=trend
                ok=((lag(f-s)*side<=0)&(slope*side>=y)&(eff*side>=x)&(span>=b))
            elif family=='channel':
                side=trend
                ok=((trend*d>0)&(slope*d>=y)&(np.abs(f-s)>=x)&(recent*d>=b)&(self.run==q))
            else:
                side=-np.sign(c-f)
                ok=((np.abs(c-f)>=x)&(np.abs(f-s)<=y)&(np.abs(eff)<=b)&(self.run>=q))
        elif family=='swing':
            side,imp,bars,vel,pull,duration,pv=self.pivot(k)
            ok=((d==side)&(imp>=x)&(pull<=y*imp)&(pv<=vel*b)&(bars<=m)&(self.run==q))
        elif family=='drive':
            side=np.sign(eff)
            ok=((np.abs(eff)>=x)&(side*recent<=y)&(short[4]>=speed*b)&(self.run==q)&(side*d>0))
        elif family=='break':
            side=d
            ok=((d*loc>=1+2*x/span)&(d*eff>=y)&(span>=b)&(self.run<=q))
        elif family=='trap':
            # Sweep a previous rolling extreme, then close back inside it.
            side=d
            swept=np.where(d>0,lo-l,h-hi)
            ok=((swept>=x)&(swept<=7-y)&(span>=b)&(np.abs(eff)<=q))
        elif family=='coil':
            side=d
            ok=((short[3]<=x*span)&(d*short[5]>=y)&(d*eff>=b)&(self.run<=q))
        elif family=='stretch_z':
            side=-np.sign(z)
            ok=((np.abs(z)>=x)&(np.abs(eff)<=y)&(self.body>=b)&(self.run>=q))
        elif family=='open':
            dist=c-self.base
            side=np.sign(dist)
            drop=np.where(side>0,self.oh-c,c-self.ol)
            ok=((np.abs(dist)>=x)&(drop>=y)&(side*d>0)&(side*recent>=b)&(self.run==q))
        elif family=='tail':
            side=d
            ok=((self.body<=x)&(recent*d<=y)&(eff*d>=b)&(self.run==q))
        elif family=='sprint':
            side=d
            ok=((self.dt<=x*speed)&(short[4]<=y*speed)&(eff*d>=b)&(self.run>=q))
        elif family=='retest':
            side=d
            old=np.where(d>0,lag(hi,k),lag(lo,k))
            excursion=np.where(d>0,short[1]-old,old-short[2])
            ok=((excursion>=x)&(np.abs(c-old)<=y)&(eff*d>=b)&(self.run==q))
        else: raise ValueError(family)
        if pace>0: ok &= speed<=pace
        if pace<0: ok &= speed>=-pace
        return np.where(ok,side*reverse,0).astype(np.int8)

# Each family samples its own parameter grid. Opposite direction is a deliberate control.
GRIDS={
 'touch':([0,4,8,14,21,28],[-2,0,3,7,12],[-2,0,2,4,7],[0,1]),
 'cross':([-.5,-.15,0,.1,.25],[-7,-3,0,3,7],[0,28,42,56,84],[0]),
 'channel':([0,4,7,14,21,28],[-4,0,4,8,14],[-.5,-.2,0,.2,.5],[1,2,3,4]),
 'stretch':([5,9,14,21,28],[4,8,14,21,35,56],[.15,.25,.4,.7,1],[1,2,3,4]),
 'swing':([14,21,28,35,42,56,84],[.33,.5,.67,.85,1,1.5],[.5,1,1.5,3,100],[1,2]),
 'drive':([.08,.15,.25,.35,.5,.65],[-.65,-.4,-.25,-.1,0,.2],[0,.5,1,1.5,2],[1,2]),
 'break':([0,1,3,5],[0,.1,.2,.35,.5],[14,28,42,63,84,126],[1,2,3,6,100]),
 'trap':([-3,-1,0,1,2,4],[1,3,5,7],[14,28,42,56,84,112],[.15,.25,.4,.6,1]),
 'coil':([.2,.35,.5,.65,.8],[.7,.9,1,1.15],[-.25,0,.1,.2,.35],[1,2,3,5]),
 'stretch_z':([1,1.5,1.8,2.1,2.5,3],[.15,.25,.4,.6,1],[0,2,4,5,6],[1,2,3,4]),
 'open':([7,14,21,35,49,70,105,140],[0,7,14,21,28,42,56],[-1,-.25,0,.25,.5],[1,2,3]),
 'tail':([0,1,2,3,5],[-.5,-.2,0,.25,.5,1],[-1,-.3,-.15,0,.1,.2,.35],[1,2,3]),
 'sprint':([.1,.25,.5,.75,1,1.5],[.25,.5,.75,1,1.25],[-1,-.2,0,.2,.4,.6],[1,2,3,4]),
 'retest':([4,7,14,21,28,35],[2,4,7,10,14],[-.25,0,.1,.2,.3],[1,2]),
}

def rules(count=1800):
    import random
    rng=random.Random(76121)
    pick=rng.choice
    for family,options in GRIDS.items():
        found=set()
        while len(found)<count:
            n=pick((3,4,5,6,8,10,12,16,21))
            m=pick((12,16,20,24,32,40,48,64,80))
            if n>=m: continue
            k=pick((2,4,6,8,12))
            style,src='ema','close'
            if family in ('touch','cross','channel','stretch'):
                style=pick(['ema','sma','hma','wma'])
                src=pick(['close','mid'])
            if family=='swing': k=pick((6,8,11,14,18,21))
            if family=='retest': k=n
            r=(family,n,m,k,style,src,*(pick(o) for o in options),
               pick([0,0,0,3,8,16,30,-4,-12,-25]),pick([1,1,-1]))
            if r not in found:
                found.add(r)
                yield r
