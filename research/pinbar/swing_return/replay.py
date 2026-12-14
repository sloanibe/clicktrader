"""MES 7-tick swing retest, closed bars only. Outputs research tables. No indicator writes."""
from collections import Counter
from math import atan,degrees
from pathlib import Path
from statistics import median
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'balance'))
from prepare import get,D,read,write,regular
from study import valid

OUT=D.parent/'swing_return'
OUT.mkdir(exist_ok=True)

def slope(b,i,side,field):
    return degrees(atan(side*(getattr(b[i],field)-getattr(b[i-3],field))/3))

def signals(b,days,end='08:00',min_sep=10):
    dates=set(days)
    hits=[]
    for i,bar in enumerate(b):
        if i<10 or bar.time[:10] not in dates or not regular(bar) or bar.time[11:16]>=end:continue
        if bar.o==bar.c:continue
        d=1 if bar.c>bar.o else -1
        j=i-1
        while j>=0 and (b[j].c-b[j].o)*d<0:j-=1
        n=i-j-1
        if n<1 or j<3 or (b[j].c-b[j].o)*d<=0:continue
        if b[j-3].time[:10]!=bar.time[:10] or not regular(b[j-3]):continue
        if not all(valid(z) for z in b[j-3:i+1]):continue
        sep=d*(b[j].fast-b[j].slow)
        fast=slope(b,j,d,'fast')
        slow=slope(b,j,d,'slow')
        if fast<40 or slow<45 or sep<min_sep or min(d*(v.fast-v.slow) for v in b[j:i+1])<=0:continue
        # Include the first countertrend bar's wick if it extended the original trend.
        pivot=max(d*b[j].c,d*(b[j+1].h if d==1 else b[j+1].l))
        tip=min(d*(v.l if d==1 else v.h) for v in b[j+1:i+1])
        clearance=pivot-max(d*(v.h if d==1 else v.l) for v in b[max(0,j-30):j-3])
        hits.append(dict(day=bar.time[:10],time=bar.time[11:],i=i,side='long' if d>0 else 'short',d=d,
            bars=n,depth=pivot-tip,retraced=d*bar.c-tip,room=pivot-d*bar.c,
            entry=bar.c/4,swing=d*pivot/4,tip=d*tip/4,fast=fast,slow=slow,sep=sep,
            end_fast=slope(b,i,d,'fast'),end_slow=slope(b,i,d,'slow'),end_sep=d*(bar.fast-bar.slow),
            clear24=all(d*(v.c-v.slow)>0 for v in b[j:i+1]),clearance=clearance,
            closes8=d*(bar.c-bar.fast)>=0, anchor_room=d*(b[j].c-bar.c)))
    return hits

def bracket(r,mode):
    room=r['anchor_room'] if mode=='anchor' else r['room']
    if mode=='fixed':return 14,14
    if mode=='chart':return room,room
    if mode=='structure':return room,r['retraced']+1
    return room,room-4

def resolve(b,r,reward,risk,flip=False,cost=2,through=0,entry_cost=0):
    d=r['d'];i=r['i'];entry=b[i].c
    for j in range(i+1,len(b)):
        z=b[j]
        if not valid(z) or not regular(z) or z.time[:10]!=r['day'] or z.ms-b[j-1].ms>900000:
            return j,None,'unresolved'
        adv=d*((z.l if d>0 else z.h)-entry)
        fav=d*((z.h if d>0 else z.l)-entry)
        close=d*(z.c-entry)
        if adv<=-risk:
            assert fav<reward+through
            return j,min(-risk,d*(z.o-entry))-cost-entry_cost,'stop'
        if fav>=reward+through:return j,reward-cost-entry_cost,'target'
        if flip and close>=cost+entry_cost and (z.c-z.o)*d<0:return j,close-cost-entry_cost,'opposite'
    raise AssertionError('unresolved')

def run(b,days,hits,rule,mode='net',flip=False,cap=3,cost=2,through=0,entry_cost=0,limit=32):
    ledger=[]; daily=[]
    for day in days:
        net=n=0;busy=-1;first=None
        for r in hits:
            if r['day']!=day or r['i']<busy or not rule(r):continue
            if n>=cap or net>=7:break
            target,stop=bracket(r,mode)
            # Use designs based on the nominal two-tick fill. Stress costs without moving levels.
            if target<9 or stop<1 or stop+cost+entry_cost>limit or net-stop-cost-entry_cost < -32:continue
            busy,pnl,why=resolve(b,r,target,stop,flip,cost,through,entry_cost)
            n+=1;net+=pnl or 0
            if n==1:first=pnl
            ledger.append(dict(**r,number=n,target_move=target,stop_move=stop,stop_price=r['entry']-r['d']*stop/4,
                               exit_time=b[busy].time[11:] if pnl!=None else '',pnl=pnl,exit=why,net=net))
            if pnl is None:break
        daily.append(dict(day=day,trades=n,first=first,net=net))
    metrics=dict(active=sum(v['trades']>0 for v in daily),one=sum((v['first'] or 0)>=7 for v in daily),
                 goals=sum(v['net']>=7 for v in daily),trades=len(ledger),
                 targets=sum(v['exit']=='target' for v in ledger),stops=sum(v['exit']=='stop' for v in ledger),
                 winners=sum((v['pnl'] or 0)>0 for v in ledger),net=sum(v['net'] for v in daily),
                 worst=min(v['net'] for v in daily),first_net=sum(v['first'] or 0 for v in daily),
                 early=sum(v['net'] for v in daily[:20 if len(days)==30 else 16]),unknown=sum(v['pnl'] is None for v in ledger))
    return metrics,ledger,daily

def main(panel):
    b,days=get(panel);hits=signals(b,days)
    primary=lambda r:r['bars'] in (3,4)
    tests={'3 or 4':primary,'3':lambda r:r['bars']==3,'4':lambda r:r['bars']==4,
           'depth 18 to 28':lambda r:18<=r['depth']<=28,
           'both':lambda r:primary(r) and 18<=r['depth']<=28,
           '3 or 4 clearing 24':lambda r:primary(r) and r['clear24'],
           '3 or 4 closing through 8':lambda r:primary(r) and r['closes8'],
           '3 or 4 breakout':lambda r:primary(r) and r['clearance']>=10,
           '3 or 4 strong at entry':lambda r:primary(r) and r['end_fast']>=40 and r['end_slow']>=45 and r['end_sep']>=10}
    res=[];byday=[];alltrades=[]
    for label,rule in tests.items():
        for mode in ['chart','net','structure','anchor','fixed']:
            for flip in [False,True]:
                m,tr,dayscores=run(b,days,hits,rule,mode,flip)
                stress={k:run(b,days,hits,rule,mode,flip,**extra)[0]['net'] for k,extra in
                        [('entry1',dict(entry_cost=1)),('through',dict(through=1)),('exit3',dict(cost=3)),('both_costs',dict(cost=3,entry_cost=1))]}
                meta=dict(rule=label,mode=mode,opposite=flip)
                res.append(dict(**meta,**m,**stress))
                byday.extend(dict(**meta,**v) for v in dayscores)
                alltrades.extend(dict(**meta,**v) for v in tr)
    for key,rows in [('summary',res),('daily',byday),('ledger',alltrades),('candidates',hits)]:
        write(OUT/(panel+'_'+key+'.csv'),rows)
    for n in (3,4):
        g=[r for r in hits if r['bars']==n]
        print(panel,n,len(g),'room>=9',sum(r['room']>=9 for r in g),'median depth,room',median(r['depth'] for r in g),median(r['room'] for r in g))
    for row in res:
        if row['rule']=='3 or 4' or row['mode']=='net' and not row['opposite']:
            print(*row.values())
if __name__=='__main__':
    for panel in 'ZU':main(panel)
