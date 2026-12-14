"""Historical MES session study. Standard library only. No live trading or future labels."""
import argparse
import csv
import math
from itertools import product
from collections import defaultdict
from dataclasses import dataclass, replace, asdict
from functools import lru_cache
from pathlib import Path
from typing import NamedTuple

OPEN, MORNING, CLOSE = 390, 660, 780
EXCLUDE = {'2026-09-07':'Labor Day', '2026-10-30':'truncated', '2026-11-05':'160 minute gap',
           '2026-11-26':'Thanksgiving'}
class Bar(NamedTuple):
    n:int; time:str; minute:int; o:int; h:int; l:int; c:int; f:float; s:float
    @property
    def color(self):
        return 1 if self.c==self.h else -1
    @property
    def body(self):
        return (self.c>self.o)-(self.c<self.o)

def load(file):
    bars=[]
    with file.open(encoding='utf-8-sig') as f:
        idx={k:i for i,k in enumerate(next(f).strip().split(','))}
        for line in f:
            v=line.split(',',12)
            t=v[idx['Time']]
            o,h,l,c=[round(float(v[idx[k]])*4) for k in ['Open','High','Low','Close']]
            if 'EMA8' in idx:
                assert v[0].strip('"')=='MESZ26'
                fast,slow=float(v[idx['EMA8']])*4,float(v[idx['EMA24']])*4
            else:
                fast=bars[-1].f+(c-bars[-1].f)*2/9 if bars else c
                slow=bars[-1].s+(c-bars[-1].s)*2/25 if bars else c
            bars.append(Bar(int(v[idx['BarNumber']]),t,int(t[11:13])*60+int(t[14:16]),o,h,l,c,fast,slow))
    return bars

def sessions(bars):
    byday=defaultdict(list)
    for i,b in enumerate(bars):
        day=b.time[:10]
        end=600 if day=='2026-11-27' else CLOSE
        if day not in EXCLUDE and OPEN<=b.minute<end: byday[day].append(i)
    out={}
    for day,ids in byday.items():
        end=600 if day=='2026-11-27' else CLOSE
        assert ids[0]>=120 and bars[ids[0]].minute<=OPEN+2 and bars[ids[-1]].minute>=end-2,day
        assert all(bars[j].h-bars[j].l==7 and bars[j].c in (bars[j].h,bars[j].l) for j in ids),day
        assert ids[-1]+1<len(bars) and bars[ids[-1]+1].time[:10]==day
        out[day]=bars[ids[0]-120:ids[-1]+2]
    return out

@dataclass(frozen=True)
class Setup:
    i:int; d:int; lab:int; visual:int; clearance:int; strength:float; run:int; opp:int; margin:int; angle:float; pace:float; loose:bool

def signal(b,i):
    x=b[i];d=x.color
    if d*(x.f-x.s)<=0 or b[i-1].color!=-d: return
    def edge(j):
        return b[j].h if d==1 else -b[j].l
    def base(j):
        return b[j].l if d==1 else -b[j].h
    def side(j):
        return base(j)>d*b[j].s
    def slope(j,k):
        return d*(getattr(b[j],k)-getattr(b[j-3],k))/3
    opp=0
    while opp<10 and b[i-opp-1].color==-d:opp+=1
    pk=max(range(i-1,i-15,-1),key=edge)
    box=edge(pk)-max(map(edge,range(i-110,i-10)))
    run=0
    while run<100 and side(i-run):run+=1
    fgap,sgap=base(i)-d*x.f,base(i)-d*x.s
    sep=d*(x.f-x.s)
    # Reproduce the Lab's confirmed-bar entry predicates. Daily exits are separate.
    tan40=math.tan(math.radians(40))
    lab=0
    if (opp==2 and sep>=6 and slope(i,'f')>=tan40 and slope(i,'s')>=tan40
        and -5<=fgap<=.5 and d*(x.c-x.f)>=0 and box>=21 and run>=11):
        lab=8
    elif (2<=i-pk<=7 and opp<=3 and box>=5 and -4.5<=sgap<=.5 and d*(x.c-x.s)>=0
          and slope(i,'s')>=math.tan(math.radians(20))
          and max(abs(z.f-z.s) for z in b[i-6:i+1])>=6):
        leg=b[pk+(b[pk].color==d):i]
        mx=max(d*(b[k].s-b[k-1].s) for k in range(pk,i))
        if (sum(z.color==d for z in leg)<=1 and sum(z.color==-d for z in leg)>=2
            and all(side(k) for k in range(pk+1,i-1)) and edge(pk)-base(i)<=24
            and mx>.05 and d*(x.s-b[i-1].s)>=.4*mx):lab=24
    # Visual proxy. Anchor the trend at the last bar before the retracement.
    # Require genuine opposing bodies. The four-bar cap is a research choice.
    visual=0
    start=i-opp-1
    if (2<=opp<=4 and all(z.body==-d for z in b[start+1:i]) and x.body==d
        and pk in (start,start+1) and d*(b[start].f-b[start].s)>=5 and slope(start,'s')>0
        and slope(start,'f')>0 and slope(i,'s')>0):
        if (-6<=fgap<=2 and sgap>0 and d*(x.c-x.f)>0 and
            all(side(k) for k in range(start+1,i+1)) and slope(i,'f')>=-.25*slope(start,'f')):
            visual=8
        elif (-5<=sgap<=2 and d*(x.c-x.s)>0 and all(side(k) for k in range(pk+1,i-1))
              and edge(pk)-base(i)<=30 and slope(i,'s')>=.15*slope(start,'s')):
            visual=24
    loose=(2<=opp<=3 and sep>=6 and -5<=fgap<=.5 and d*(x.c-x.f)>=0 and box>=14 and run>=6
           and min(slope(i,'f'),slope(i,'s'))>.5)
    if not lab and not visual and not loose:return
    # Room at entry beyond previous 80 bars ending before the most recent ten.
    # Reward sustained separation and steepness, penalize a buckle in proportion.
    room=d*x.c-max(map(edge,range(i-90,i-10)))
    key='f' if visual==8 else 's'
    prior=max(.05,slope(start,key))
    retain=max(-1,min(1,slope(i,key)/prior))
    score=sum([min(1,max(0,slope(start,'f')/2.5)), min(1,max(0,slope(start,'s')/1.5)),
               min(1,max(0,d*(b[start].f-b[start].s)/14)), retain])
    def seconds(t):
        return 3600*int(t[11:13])+60*int(t[14:16])+float(t[17:])
    pace=seconds(x.time)-seconds(b[i-20].time) if b[i-20].time[:10]==x.time[:10] else 86400
    angle=math.degrees(math.atan(min(slope(i,'f'),slope(i,'s'))))
    return Setup(i,d,lab,visual,room,score,run,opp,box,angle,pace,loose)

@dataclass(frozen=True)
class Rule:
    source:str='lab'
    family:int=0
    room:int=0
    strength:float=0
    margin:int=21
    run:int=11
    angle:int=40
    count:int=2
    pace:int=86400
    def accepts(self,s):
        if s.pace>self.pace:return False
        if self.source=='hybrid':
            return s.lab==8 or (s.pace<=300 and s.loose and s.margin>=21 and s.run>=11 and s.angle>=30)
        if self.source=='near':
            return s.loose and s.margin>=self.margin and s.run>=self.run and s.angle>=self.angle and s.opp<=self.count
        if self.source=='add24':
            return s.lab==8 or (s.lab==24 and s.clearance>=self.room)
        k=s.lab if self.source=='lab' else s.visual
        if not k or (self.family and k!=self.family):return False
        return self.source=='lab' or (s.clearance>=self.room and s.strength>=self.strength)
    def label(self):
        if self.source=='near' and self.pace!=86400:
            return replace(self,pace=86400).label()+f'-20bars-{self.pace}s'
        if self.source=='near':return f'8-box{self.margin}-run{self.run}-slope{self.angle}-pb{self.count}'
        if self.source=='add24':return f'8-plus-24-room{self.room}'
        if self.pace!=86400:return f'{self.source}-{self.family or "both"}-20bars-{self.pace}s'
        return f'{self.source}-{self.family or "both"}'+(f'-r{self.room}-s{self.strength}' if self.source!='lab' else '')

@dataclass(frozen=True)
class Policy:
    fill:str='next'   # next open after confirmation vs simulator close
    spread:int=2
    fee:int=1
    be:str='quote'    # none, quote +7, or raw chart +7
    target:int=7
    buffer:int=0      # queue sensitivity, require trade-through
    stop:int=14
    slip:int=0
    runner:str='profit'
    start:int=OPEN
    until:int=MORNING
    recovery:int=CLOSE
    cap:int=999
    daily:int=7
    netgoal:bool=False
    mode:str='normal'

class Exit(NamedTuple):
    j:int; gross:int; reason:str; entry:int

def resolve(b,i,d,first,p):
    # Ticks measured from assumed entry. Both sides use the same spread proxy.
    nxt=p.fill=='next'
    entry=b[i+1].o if nxt else b[i].c
    stop=-p.stop-p.spread
    target=first and p.mode!='runners' or p.mode=='targets'
    armed=False
    for j in range(i+1,len(b)):
        z=b[j]; op=d*(z.o-entry)-p.spread; close=d*(z.c-entry)-p.spread
        lo,hi=(z.l-entry-p.spread,z.h-entry-p.spread) if d==1 else (entry-z.h-p.spread,entry-z.l-p.spread)
        if op<=stop:return Exit(j,op-p.slip,'BE' if armed else 'stop',entry)
        if target and op>=p.target+p.buffer:return Exit(j,p.target,'target',entry)
        threshold=7-(p.spread if p.be=='chart' else 0)
        if p.be!='none' and op>=threshold:stop,armed=0,True
        if lo<=stop:return Exit(j,stop-p.slip,'BE' if armed else 'stop',entry)
        if target and hi>=p.target+p.buffer:return Exit(j,p.target,'target',entry)
        if p.be!='none' and hi>=threshold:
            stop,armed=0,True
            if close<=0:return Exit(j,0-p.slip,'BE',entry)
        if j==len(b)-1:return Exit(j,close-p.slip,'bell',entry)
        if not target and z.body==-d and (p.runner=='any' or close>0):
            fill=d*(b[j+1].o-entry)-p.spread if nxt else close
            return Exit(j,fill-p.slip,'flip',entry)
    raise AssertionError('unclosed position')

class Study:
    def __init__(self,days):
        self.days=days
        self.signals={day:[s for i in range(120,len(b)-1) if (s:=signal(b,i))] for day,b in days.items()}
    @lru_cache(None)
    def outcome(self,day,i,d,first,p):
        return resolve(self.days[day],i,d,first,p)
    def replay(self,day,r,p,recovery=None,log=None):
        b=self.days[day];gross=net=n=trough=peak=dd=0
        last=-1;goal=False; first='none';finish=None; initial='';qualified=0
        for s in self.signals[day]:
            i=s.i;z=b[i]
            if p.start<=z.minute<p.until and r.accepts(s):qualified+=1
            if goal or n>=p.cap or i<=last or z.minute<p.start:continue
            rule=recovery if n and recovery else r
            if z.minute>=(p.recovery if n else p.until) or not rule.accepts(s):continue
            e=self.outcome(day,i,s.d,n==0,p)
            last=e.j; finish=b[last].minute; gross+=e.gross; net+=e.gross-p.fee;n+=1
            if n==1:first=e.reason;initial=e.gross-p.fee
            trough=min(trough,net);peak=max(net,peak);dd=max(dd,peak-net)
            goal=(net if p.netgoal else gross)>=p.daily
            if log is not None:
                log.append(dict(day=day,trade=n,bar=z.n,signal_time=z.time,side='long' if s.d>0 else 'short',
                    ema=8 if rule.source in ('near','hybrid') else s.visual if rule.source=='visual' else s.lab,opposing_bars=s.opp,entry=e.entry/4,
                    exit_bar=b[last].n,exit_bar_time=b[last].time,reason=e.reason,gross_ticks=e.gross,
                    net_ticks=e.gross-p.fee,day_net_ticks=net,goal=goal,room_ticks=s.clearance,score=round(s.strength,3)))
        return dict(day=day,qualified=qualified,trades=n,first=first,first_net=initial,goal=goal,
            by11=goal and finish<MORNING,late=bool(n and finish>=MORNING),finish='' if not n else f'{finish//60:02}:{finish%60:02}',
            gross=gross,net=net,trough=trough,dd=dd)
    def run(self,days,r,p,recovery=None,log=None):
        return [self.replay(day,r,p,recovery,log) for day in days]

def metrics(rows):
    active=[a for a in rows if a['trades']]
    loss=[a for a in active if a['first']=='stop']
    n=len(active);w=sum(a['first']=='target' for a in active)
    cum=peak=dd=0
    for a in rows:
        cum+=a['net'];peak=max(cum,peak);dd=max(dd,peak-cum)
    return dict(days=len(rows),active=n,signals=sum(a['qualified'] for a in rows),trades=sum(a['trades'] for a in rows),
            wins=w,win_pct=round(100*w/n,1) if n else '',stopped=len(loss),scratches=sum(a['first']=='BE' for a in active),
            recovered=sum(a['goal'] for a in loss),goal=sum(a['goal'] for a in active),by11=sum(a['by11'] for a in active),
            late=sum(a['late'] for a in active),gross=sum(a['gross'] for a in rows),net=cum,worst=min(a['net'] for a in rows),
            best=max(a['net'] for a in rows),max_eod_dd=dd,positive=sum(a['net']>0 for a in active),
            first_net=sum(a['first_net'] for a in active),worst_intraday=min(a['trough'] for a in rows))

def write(path,rows):
    if not rows:return
    with path.open('w',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(rows[0]));w.writeheader();w.writerows(rows)

def candidates():
    # 3 Lab references + 27 variants. No tuning by calendar or trade direction.
    for fam in [0,8,24]:
        yield Rule('lab',fam)
        for room in [-7,0,7]:
            for score in [2,2.5,3]:
                yield Rule('visual',fam,room,score)

def rank(m):
    # First screen coverage. Then reward net ticks, less half drawdown, and early goals.
    return (m['active']>=.70*m['days'],m['net']-.5*m['max_eod_dd']+2*m['by11'],m['wins'],m['active'])

def main():
    p=argparse.ArgumentParser()
    p.add_argument('inputs',type=Path,nargs='+');p.add_argument('--out',type=Path,required=True)
    args=p.parse_args();out=args.out;out.mkdir(parents=True,exist_ok=True)
    days={}
    for file in args.inputs:
        more=sessions(load(file))
        assert not set(more)&days.keys()
        days.update(more)
    st=Study(dict(sorted(days.items())))
    early=[day for day in st.days if day<'2026-10'];late=[day for day in st.days if day>='2026-10']
    sets={'earlier':early,'native':late,'all':early+late}
    base=Policy();rules=list(candidates())
    def select(days):
        return max(rules,key=lambda r:rank(metrics(st.run(days,r,base))))
    pick=select(early)
    print('Early pick:',pick)
    scores=[];daily=[];trades=[]
    def test(label,r,p=base,rec=None,detail=False):
        ts=[];res=st.run(sets['all'],r,p,rec,ts)
        if detail:
            daily.extend(dict(case=label,**a) for a in res)
            trades.extend(dict(case=label,**a) for a in ts)
        for k,ds in sets.items():
            scores.append(dict(case=label,sample=k,rule=r.label(),recovery_rule=(rec or r).label(),**asdict(p),
                               **metrics([a for a in res if a['day'] in ds])))
    for r in rules:test(r.label(),r,detail=True)
    for key,r in [('pick',pick),('lab8',Rule('lab',8)),('both',Rule()),('broad',Rule('visual',0,0,2.5))]:
        for name,kw in [('base',{}),('simulator',dict(fill='close')),('wider',dict(spread=3)),
                        ('tighter',dict(spread=1)),('fee2',dict(fee=2)),('slip',dict(slip=1)),
                        ('noBE',dict(be='none')),('rawBE',dict(be='chart')),('touchMiss',dict(buffer=1)),
                        ('touchMissNoBE',dict(buffer=1,be='none')),('anyFlip',dict(runner='any')),
                        ('firstOnly',dict(cap=1)),('cap2',dict(cap=2)),('cap3',dict(cap=3)),
                        ('cap4',dict(cap=4)),('eleven',dict(recovery=MORNING)),('net7',dict(netgoal=True,target=8)),
                        ('allTargets',dict(mode='targets')),('allRunners',dict(mode='runners')),
                        ('645',dict(start=405)),('700',dict(start=420)),('730',dict(start=450))]:
            test(key+'/'+name,r,replace(base,**kw),detail=True)
        for rec in [Rule('lab',8),Rule(),Rule('visual',0,0,2.5)]:
            test(key+'/recover-'+rec.label(),r,base,rec,True)
    # Exploratory follow-up. These comparisons do not participate in the initial selection.
    morning=replace(base,recovery=MORNING)
    for box,run,angle,count in product([14,21,28],[6,11,20],[30,40,50],[2,3]):
        near=Rule('near',8,margin=box,run=run,angle=angle,count=count)
        test(near.label(),near,morning,detail=True)
    for r in ([Rule('add24',room=x) for x in [-7,0,7]]+
              [Rule('lab',fam,pace=n) for fam in [0,8] for n in [60,120,300,600]]):
        test(r.label(),r,morning,detail=True)
    for name,r in [('8',Rule('lab',8)),('both',Rule()),('wide',Rule('visual',0,7,2.5))]:
        for variant,kw in [('normal',{}),('fee',dict(fee=2)),('tradeThrough',dict(buffer=1)),
            ('spread',dict(spread=3)),('close',dict(fill='close')),('noBE',dict(be='none')),
            ('rawBE',dict(be='chart')),('net',dict(netgoal=True,target=8)),
            ('cap2',dict(cap=2)),('cap3',dict(cap=3)),('cap4',dict(cap=4))]:
            test('morning-'+name+'-'+variant,r,replace(morning,**kw),detail=True)
    for tag,rule in [('pace',Rule('lab',8,pace=300)),('relaxed',Rule('near',8,angle=30,count=3)),
                       ('relaxed2',Rule('near',8,angle=30,count=2))]:
        for variant,kw in [('fee',dict(fee=2)),('tradeThrough',dict(buffer=1)),('spread',dict(spread=3)),
                           ('net',dict(netgoal=True,target=8)),('slip',dict(slip=1)),
                           ('noBE',dict(be='none')),('cap2',dict(cap=2)),('firstOnly',dict(cap=1))]:
            test(tag+'-'+variant,rule,replace(morning,**kw),detail=True)
    for cutoff in [120,240,300,360,600]:
        for angle,count in [(40,2),(30,3)]:
            rule=Rule('near',8,angle=angle,count=count,pace=cutoff)
            test(rule.label(),rule,morning,detail=True)
    for name,r in [('active',Rule('near',8,angle=30,count=3,pace=300)),('hybrid',Rule('hybrid',8))]:
        for variant,kw in [('normal',{}),('fee',dict(fee=2)),('tradeThrough',dict(buffer=1)),
             ('spread',dict(spread=3)),('net',dict(netgoal=True,target=8)),('cap2',dict(cap=2)),('firstOnly',dict(cap=1)),
             ('stress',dict(spread=3,slip=1,buffer=1,cap=2))]:
            test(name+'-'+variant,r,replace(morning,**kw),detail=True)
    for name,r in [('pace',Rule('lab',8,pace=300)),('lab8',Rule('lab',8)),('relaxed',Rule('near',8,angle=30,count=3)),('active',Rule('near',8,angle=30,count=3,pace=300))]:
        for variant,kw in [('stress',dict(spread=3,slip=1,buffer=1)),('spread3',dict(spread=3)),('queue',dict(buffer=1)),
               ('plus1',dict(fee=2)),('net7',dict(netgoal=True,target=8))]:
            test(name+'-cap2-'+variant,r,replace(morning,cap=2,**kw),detail=True)
    for name,r in [('8',Rule('lab',8)),('pace',Rule('lab',8,pace=300)),('active',Rule('near',8,angle=30,count=3,pace=300))]:
        for variant,kw in [('noBE',dict(be='none')),('rawBE',dict(be='chart')),('queueNoBE',dict(buffer=1,be='none')),
                ('netNoBE',dict(netgoal=True,target=8,be='none')),('altStop',dict(stop=12))]:
            test(name+'-am-'+variant,r,replace(morning,cap=2,**kw),detail=True)
    walk=[]
    for i,day in enumerate(late):
        choice=select(early+late[:i]);walk.append(dict(rule=choice.label(),**st.replay(day,choice,base)))
    print('Expanding walk forward',metrics(walk))
    write(out/'walk.csv',walk);write(out/'summary.csv',scores);write(out/'daily.csv',daily);write(out/'trades.csv',trades)
if __name__=='__main__':main()
