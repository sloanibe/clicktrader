"""Causal swing-return features. Only closed bars. MES prices are in ticks until exported."""
from pathlib import Path
import sys
from math import degrees,atan
import numpy as np
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE.parent/'retest'))
from analyze import get,regular,valid,swing,extreme,sl,write,D
from prepare import read
OUT=D.parent/'trend_strength'
OUT.mkdir(exist_ok=True)
def average(x,n):
    v=np.empty(len(x));v[0]=x[0]
    for i in range(1,len(x)):v[i]=v[i-1]+(x[i]-v[i-1])*2/(n+1)
    return v

def smooth(x,n):
    out=np.zeros(len(x));out[n-1]=np.mean(x[:n])
    for i in range(n,len(x)):out[i]=out[i-1]+(x[i]-out[i-1])/n
    return out

def adx14(h,l,c,n=14):
    u=np.diff(h);v=-np.diff(l)
    plus=smooth(np.where((u>0)&(u>v),u,0),n)
    minus=smooth(np.where((v>0)&(v>u),v,0),n)
    tr=smooth(np.maximum(h[1:],c[:-1])-np.minimum(l[1:],c[:-1]),n)
    spread=100*(plus-minus)/np.maximum(1e-10,tr)
    dx=100*abs(plus-minus)/np.maximum(1e-10,plus+minus)
    return np.r_[np.zeros(n),smooth(dx[n-1:],n)],np.r_[0,spread]

def settle(b,i,d,room,entry_slip=0,through=0,original=False):
    # A worse entry keeps the swing target fixed. Mirror the reduced room from that fill.
    entry=b[i].c+d*entry_slip
    target=room-entry_slip
    risk=14 if original else target
    if original:target=7
    for k in range(i+1,len(b)):
        z=b[k]
        if not regular(z) or z.time[:10]!=b[i].time[:10] or not valid(z) or not 0<=z.ms-b[k-1].ms<=900000:
            break
        hi=extreme(z,d)-d*entry;lo=-extreme(z,-d)-d*entry
        assert not (lo<=-risk and hi>=target+through)
        if lo<=-risk:return k,min(-risk,d*(z.o-entry))-2
        if hi>=target+through:return k,target-2
    return None,None

def generate(panel):
    b,days=get(panel);dates=set(days)
    h,l,c=(np.array(x,dtype=float) for x in zip(*[(z.h,z.l,z.c) for z in b]))
    adx,spread=adx14(h,l,c)
    ema50=average(c,50)
    ema16=average(c,16)
    events=[]
    for i,z in enumerate(b):
        if i<65 or not regular(z) or z.time[:10] not in dates or z.c==z.o:continue
        d=1 if z.c>z.o else -1
        j=i-1
        while j>1 and d*(b[j].c-b[j].o)<0:j-=1
        n=i-j-1
        if not 2<=n<=8 or d*(b[j].c-b[j].o)<=0:continue
        if not regular(b[j-3]) or b[j-3].time[:10]!=z.time[:10]:continue
        if any(not valid(b[k]) or (k>j-3 and not 0<=b[k].ms-b[k-1].ms<=900000) for k in range(j-3,i+1)):continue
        gap=min(d*(v.fast-v.slow) for v in b[j:i+1])
        if gap<=0:continue
        anchor=max(extreme(b[j],d),extreme(b[j+1],d))
        room=anchor-d*z.c
        if not 8<=room<=30:continue
        k,prior,clearance=swing(b,j,d,anchor)
        if k is None or clearance<1:continue
        if any(not valid(b[v]) or not 0<=b[v].ms-b[v-1].ms<=900000 for v in range(k-1,j+1)):continue
        tip=min(-extreme(v,-d) for v in b[j+1:i+1])
        def directional(n):
            return d*(c[j]-c[j-n])/max(1,np.abs(np.diff(c[j-n:j+1])).sum())
        def crossed(key):return any(-extreme(t,-d)<=d*getattr(t,key) for t in b[j+1:i+1])
        a8=degrees(atan(sl(b,j,d,3,'fast')))
        a24=degrees(atan(sl(b,j,d,3,'slow')))
        sep=d*(b[j].fast-b[j].slow)
        ev=dict(day=z.time[:10],time=z.time[11:],side='Long' if d==1 else 'Short',i=i,d=d,anchor_time=b[j].time[11:],
             bars=n,depth=anchor-tip,room=room,entry=z.c/4,target=d*anchor/4,stop=(z.c-d*room)/4,
             prior=d*prior/4,new_by=anchor-prior,gap=sep,min_gap=gap,a8=a8,a24=a24,
             a16=degrees(atan(d*(ema16[j]-ema16[j-3])/3)),a50=degrees(atan(d*(ema50[j]-ema50[j-5])/5)),
             adx=adx[j],di=d*spread[j],adx_rising=adx[j]>adx[j-3],
             eff8=directional(8),eff12=directional(12),eff20=directional(20),
             end_slope=sl(b,i,d,3,'slow'),end1=sl(b,i,d,1,'slow'),end5=sl(b,i,d,5,'slow'),
             reclaimed=d*(z.c-z.fast)>=0,touch='24' if crossed('slow') else '8' if crossed('fast') else 'none',
             pb_pace=(b[i-1].ms-b[j].ms)/1000/n,drive_pace=(b[j].ms-b[j-3].ms)/3000,
             pace6=(b[i].ms-b[i-6].ms)/1000,trigger=(z.ms-b[i-1].ms)/1000)
        for key,kwargs in [('base',{}),('entry',dict(entry_slip=1)),('through',dict(through=1)),
                           ('both',dict(entry_slip=1,through=1)),('old',dict(original=True))]:
            out,pnl=settle(b,i,d,room,**kwargs)
            ev[key+'_exit']=out
            ev[key+'_net']=pnl
        ev['exit_time']=b[ev['base_exit']].time[11:] if ev['base_exit'] else ''
        events.append(ev)
    # Reproduce the existing rule exactly under unchanged definitions.
    prev=read(D.parent/'retest'/(panel+'_paths.csv'))
    before=[r for r in events if r['bars'] in (3,4) and 14<=r['room']<=21 and r['a8']>=40 and r['a24']>=45 and r['gap']>=8 and r['end_slope']>=0]
    assert [(int(r['i']),int(r['pnl']) if r['pnl'] else None) for r in prev]==[(r['i'],r['base_net']) for r in before]
    print(panel,len(days),len(events),'reference',len(before),'depth minus room',set(r['depth']-r['room'] for r in events))
    write(OUT/(panel+'_features.csv'),events)
    return events,days

if __name__=='__main__':
    for p in 'ZU':generate(p)
