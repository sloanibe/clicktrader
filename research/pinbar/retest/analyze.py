"""Closed-bar MES pullback study. Uses only the local seven-tick historical files."""
from pathlib import Path
import csv
from math import atan, degrees
from collections import Counter, defaultdict
import sys
import numpy as np

HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE.parent/'balance'))
from prepare import get,D,regular
from study import valid,write
OUT=D.parent/'retest'
OUT.mkdir(exist_ok=True)
def extreme(z,d):
    return z.h if d==1 else -z.l

def sl(b,i,d,k,field):
    return d*(getattr(b[i],field)-getattr(b[i-k],field))/k

def swing(b,j,d,pivot):
    """Return prior confirmed swing, distance to its price, and clearance of all intervening wicks.
    j is the last impulse bar. Exclude both bars that can set this high from confirmation.
    """
    for k in range(j-3,max(1,j-61),-1):
        if b[k-2].time[:10]!=b[j].time[:10]:break
        v=extreme(b[k],d)
        if v>=max(extreme(b[k-2],d),extreme(b[k-1],d)) and v>max(extreme(b[k+1],d),extreme(b[k+2],d)):
            return k,v,pivot-max(extreme(z,d) for z in b[k:j])
    return None,None,None

def events(b,days):
    valid_days=set(days)
    for i,z in enumerate(b):
        if i<65 or not regular(z) or z.time[:10] not in valid_days or z.c==z.o:continue
        d=1 if z.c>z.o else -1
        j=i-1
        while j>1 and d*(b[j].c-b[j].o)<0:j-=1
        n=i-j-1
        if not 1<=n<=10 or d*(b[j].c-b[j].o)<=0:continue
        if not regular(b[j-3]) or b[j-3].time[:10]!=z.time[:10]:continue
        if any(not valid(b[k]) or (k>j-3 and not 0<=b[k].ms-b[k-1].ms<=900000) for k in range(j-3,i+1)):continue
        side=d*(b[j].fast-b[j].slow)
        f=degrees(atan(sl(b,j,d,3,'fast')));s=degrees(atan(sl(b,j,d,3,'slow')))
        if f<40 or s<45 or side<8:continue
        gap=min(d*(v.fast-v.slow) for v in b[j:i+1])
        if gap<=0:continue
        wick=extreme(b[j+1],d)
        pivot=max(extreme(b[j],d),wick)
        tip=min(-extreme(v,-d) for v in b[j+1:i+1])
        room=pivot-d*z.c
        if room<4:continue
        k,prior,margin=swing(b,j,d,pivot)
        if k is not None and any(not valid(b[h]) or not 0<=b[h].ms-b[h-1].ms<=900000 for h in range(k-1,j+1)):
            k=prior=margin=None
        crossed=lambda field:any(-extreme(v,-d)<=d*getattr(v,field) for v in b[j+1:i+1])
        yield dict(day=z.time[:10],time=z.time[11:],i=i,d=d,side='Long' if d==1 else 'Short',bars=n,
                   anchor=b[j].time[11:],origin=d*pivot/4,first_wick=d*wick/4,tip=d*tip/4,entry=z.c/4,
                   stop=(z.c-d*room)/4,depth=pivot-tip,room=room,retraced=d*z.c-tip,
                   pivot_time=b[k].time[11:] if k is not None else '',
                   prior=d*prior/4 if prior is not None else None,margin=pivot-prior if prior is not None else None,clearance=margin,
                   fresh=margin is not None and margin>=1,
                   new30=pivot>max(extreme(v,d) for v in b[j-30:j]),
                   same_wick=pivot==wick,angle8=f,angle24=s,pre_gap=side,min_gap=gap,
                   slope1=sl(b,i,d,1,'slow'),slope3=sl(b,i,d,3,'slow'),slope5=sl(b,i,d,5,'slow'),
                   touch='24' if crossed('slow') else '8' if crossed('fast') else 'neither',
                   seconds=(b[i-1].ms-b[j].ms)/1000,
                   pace=(b[i-1].ms-b[j].ms)/1000/n,
                   impulse_pace=(b[j].ms-b[j-3].ms)/3000)

def track(b,r,room=None):
    """First passage at equal chart distances plus the unbounded path to session end.
    Use the next bar onward. Bar ties at opposite levels cannot occur once room >=4.
    """
    if room is None:room=r['room']
    i=r['i'];d=r['d'];origin=b[i].c
    target=stop=through=ex=last=None
    fill=None
    end='session'
    for k in range(i+1,len(b)):
        v=b[k]
        if v.time[:10]!=r['day'] or not regular(v):break
        if not valid(v) or not 0<=v.ms-b[k-1].ms<=900000:
            end='gap';break
        last=k
        hi=extreme(v,d)-d*origin
        lo=-extreme(v,-d)-d*origin
        if target is None and hi>=room:target=k
        if through is None and hi>=room+1:through=k
        if stop is None and lo<=-room:
            stop=k;fill=min(-room,d*(v.o-origin))
        if ex is None and d*(v.c-v.o)<0 and d*(v.c-origin)>=2:ex=k
        if through is not None:break
    def status(t):
        if t is not None and (stop is None or t<stop):return 'target'
        if stop is not None:return 'stop'
        return 'open'
    state=status(target)
    final=target if state=='target' else stop
    assert target is None or target!=stop
    pnl=None if final is None else (room if state=='target' else fill)-2
    flip=d*(b[ex].c-origin)-2 if ex is not None and (final is None or ex<final) else pnl
    def clock(index):
        return b[index].time[11:] if index is not None else ''
    # An unseen retest beyond a break in the data is unknown, never counted as a touch.
    return dict(status=state,exit_index=final,exit_time=clock(final),pnl=pnl,
                retest=target is not None,hit_time=clock(target),
                hit_bars=target-i if target is not None else None,
                after_stop=target is not None and state=='stop',
                hit_seconds=(b[target].ms-b[i].ms)/1000 if target is not None else None,
                visible_seconds=(b[last or i].ms-b[i].ms)/1000,
                bars_seen=(last or i)-i,end=end if target is None else 'retest',
                trade_through=status(through),flip_pnl=flip)

def primary(r):
    return r['bars'] in (3,4) and r['fresh'] and r['slope3']>=0

def subgroup(rows,fn):
    return [r for r in rows if fn(r)]

def select(rows,slope=3,fresh=True,count=True):
    return [r for r in rows if (not count or r['bars'] in (3,4)) and
            (not fresh or r['fresh']) and (not slope or r['slope'+str(slope)]>=0)]

def sequential(group,daily=False):
    picked=[];busy=-1;day='';net=count=0
    for r in group:
        if day!=r['day']:day=r['day'];net=count=0;busy=-1
        if busy>r['i']:continue
        if daily and (net>=7 or count>=3 or net-r['room']-2< -32):continue
        picked.append(r)
        count+=1;net+=r['pnl'] or 0;busy=r['exit_index'] or 1e10
    return picked

def stat(group):
    n=len(group)
    resolved=[r for r in group if r['pnl'] is not None]
    m=len(resolved)
    wins=sum(r['status']=='target' for r in group)
    nt=sum(r['retest'] for r in group)
    def pct(a,den):
        return round(100*a/den,2) if den else None
    result=dict(n=n,days=len({r['day'] for r in group}),touched=nt,return_pct=pct(nt,n),
                after_stop=sum(r['after_stop'] for r in group),wins=wins,losses=m-wins,open=n-m,
                win_pct=pct(wins,m),ticks=sum(r['pnl'] for r in resolved),
                avg=round(sum(r['pnl'] for r in resolved)/m,3) if m else None,
                extra_cost=sum(r['pnl']-1 for r in resolved),through_hits=sum(r['trade_through']=='target' for r in group),
                opposite_ticks=sum(r['flip_pnl'] for r in resolved),
                missed_gap=sum(r['end']=='gap' for r in group))
    assert wins+result['after_stop']==nt
    for h in (10,20,50):
        hit=sum((r['hit_bars'] or 1e9)<=h for r in group)
        result['within'+str(h)]=hit
        result['censored'+str(h)]=sum(r['bars_seen']<h and not r['retest'] for r in group)
    return result

def study(panel):
    b,days=get(panel)
    raw=list(events(b,days))
    for r in raw:
        r.update(track(b,r))
        r['primary']=primary(r)
    write(OUT/(panel+'_events.csv'),raw)
    base=select(raw)
    print(panel,len(raw),len(base),Counter((r['bars'],r['retraced']) for r in base))
    tests=[]
    def add(label,group):
        row=dict(test=label,**stat(group))
        tests.append(row)
    major=lambda r:14<=r['room']<=21
    subset=lambda group:[r for r in group if major(r)]
    focus=subset(base)
    for name,key,buckets in [('depth','depth',[(11,13),(14,21),(22,28),(29,500)]),
                             ('room','room',[(4,6),(7,13),(14,21),(22,500),(14,500),(9,500)])]:
        for a,c in buckets:
            add(name+' '+str(a)+'-'+str(c),[r for r in base if a<=r[key]<=c])
    for slope in (0,1,3,5):
        for fresh in (True,False):
            g=select(raw,slope,fresh)
            add('slope %s fresh %s'%(slope,fresh),subset(g))
            add('depth 14-21 slope %s fresh %s'%(slope,fresh),[r for r in g if 14<=r['depth']<=21])
    add('no new swing only',[r for r in subset(select(raw,3,False)) if not r['fresh'] and r['prior'] is not None])
    add('adverse slope only',[r for r in subset(select(raw,0)) if r['slope3']<0])
    add('30 bar breakout', [r for r in subset(select(raw,3,False)) if r['new30']])
    add('all counts',subset(select(raw,3,True,False)))
    for name,func in [('morning',lambda r:r['time']<'08:00'),('later',lambda r:r['time']>='08:00'),
                      ('long',lambda r:r['d']==1),('short',lambda r:r['d']==-1),
                      ('8 touch only',lambda r:r['touch']=='8'),('24 touch',lambda r:r['touch']=='24'),
                      ('neither',lambda r:r['touch']=='neither'),
                      ('three bars',lambda r:r['bars']==3),('four bars',lambda r:r['bars']==4),
                      ('fast pullback',lambda r:r['pace']<=r['impulse_pace']),
                      ('slow pullback',lambda r:r['pace']>r['impulse_pace']),
                      ('first part',lambda r:r['day'] in days[:20 if panel=='Z' else 16]),
                      ('last part',lambda r:r['day'] not in days[:20 if panel=='Z' else 16]),
                      ('gap10',lambda r:r['pre_gap']>=10),
                      ('margin1-3',lambda r:r['margin']<=3),('margin4-7',lambda r:4<=r['margin']<=7),
                      ('margin8-14',lambda r:8<=r['margin']<=14),('margin15+',lambda r:r['margin']>=15),
                      ('no short or gapped days',lambda r:r['day'] not in ('2026-11-05','2026-11-26','2026-11-27'))]:
        add(name,[r for r in focus if func(r)])
    add('sequential',sequential(focus))
    add('morning plan limits all hours',sequential(focus,True))
    add('morning plan limits morning',sequential([r for r in focus if r['time']<'08:00'],True))
    for label,g in [('first',focus),('first morning',[r for r in focus if r['time']<'08:00'])]:
        first=list(reversed(list({r['day']:r for r in reversed(g)}.values())))
        add(label,first)
    write(OUT/(panel+'_summary.csv'),tests)
    write(OUT/(panel+'_14_21.csv'),focus)
    for row in tests:
        print(row['test'],*[row[k] for k in 'n touched after_stop wins losses open win_pct ticks missed_gap'.split()])
    return raw,tests,days
if __name__=='__main__':
    for panel in 'ZU':study(panel)
