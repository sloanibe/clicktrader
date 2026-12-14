"""Bar-close entry model in integer ticks. Features exist at signal close. No chart writes."""
from prepare import *
from study import valid
from dataclasses import dataclass
from functools import lru_cache
from math import degrees, atan
from collections import defaultdict
from statistics import median

@dataclass(frozen=True)
class Costs:
    entry:int=0
    exit:int=2
    through:int=0
    stop:int=14

TESTS={'base':Costs(), 'through':Costs(through=1), 'entry1':Costs(entry=1), 'exit3':Costs(exit=3)}
# One change per filter except where a single disjunction tests fast but efficient moves.
OPEN=['all','A','A+','sep10','sep12','slow50','slow55','fast50','break10',
      'impulse12','ratio1','ratio2','pace15','pace20','pace25','dir25','dir40','drive50',
      'pace15_or_dir40','pace20_or_dir40','pace25_or_dir40','wait1','wait5','trigger2']
LATER=['all','EMA','pin','A_or_pin','A','sep10','slow55','pace15','pace20','pace25','ratio2',
       'dir25','pace20_or_dir40','pin_air4','pin_v2','cool2','cool5']
# Opening target, net of the exit cost. Seven is the session objective.
EXITS=['7','9','10','12','14','16','18','21','runner','protect','protect14',
       'grade14','pace14','drive14','fast14','dir14','follow14','clean14','two14','follow21']
LIMITS={'2x32':(2,32),'3x32':(3,32),'5x32':(5,32),'1x32':(1,32),'5x48':(5,48),'free':(1000,100000)}

def eff(b,i,n,d):
    path=sum(abs(b[k].c-b[k-1].c) for k in range(i-n+1,i+1))
    return d*(b[i].c-b[i-n].c)/max(path,1)

class Signal:
    def __init__(self,b,r):
        self.i=i=int(r['i'])
        self.sid=r['id']
        self.grade=r['SubType']
        self.d=d=int(r['d'])
        self.pin=r['SetupType']=='PIN'
        self.day=b[i].time[:10]
        self.time=b[i].time[11:]
        self.ms=b[i].ms
        self.sec=(b[i].ms-b[i-6].ms)/1000
        self.trigger=(b[i].ms-b[i-1].ms)/1000
        self.imp_sec=(b[i-3].ms-b[i-6].ms)/1000
        self.pb_sec=(b[i-1].ms-b[i-3].ms)/1000
        self.impulse=d*(b[i-3].c-b[i-6].c)
        self.ratio=self.pb_sec/max(0.001,self.imp_sec)
        self.eff=eff(b,i,6,d)
        self.drive=eff(b,i-3,6,d)
        self.sep=d*(b[i].fast-b[i].slow)
        self.slow=degrees(atan(d*(b[i].slow-b[i-3].slow)/3))
        self.fast=degrees(atan(d*(b[i].fast-b[i-3].fast)/3))
        self.air=d*(b[i].c-b[i].fast)-7
        self.box=min(float(r[key]) for key in ['box30','box50','box100'])
        self.is_a=self.grade in ('A','A+')
        self.pass_set={'all','cool2','cool5'}
        if self.pin:self.pass_set.update(['pin','A_or_pin','ratio2'])
        else:self.pass_set.update(['EMA','pin_air4','pin_v2'])
        for name,test in [('A',self.is_a),('A_or_pin',self.is_a),('A+',self.grade=='A+'),
                          ('sep10',self.sep>=10),('sep12',self.sep>=12),('slow50',self.slow>=50),
                          ('slow55',self.slow>=55),('fast50',self.fast>=50),('break10',self.box>=10),
                          ('impulse12',self.impulse>=12),('ratio1',self.ratio<=1),('ratio2',self.ratio<2),
                          ('dir25',self.eff>=.25),('dir40',self.eff>=.40),('drive50',self.drive>=.50),
                          ('wait1',self.time>='06:31'),('wait5',self.time>='06:35'),('trigger2',self.trigger>=2),
                          ('pin_air4',self.air>=4),('pin_v2',self.air>=4 and self.slow>=55)]:
            if test:self.pass_set.add(name)
        for t in [15,20,25]:
            if self.sec>=t:self.pass_set.add('pace'+str(t))
            if self.sec>=t or self.eff>=.40:self.pass_set.add('pace'+str(t)+'_or_dir40')

class Study:
    def __init__(self,panel):
        self.panel=panel
        self.b,self.days=get(panel)
        self.ev={day:[] for day in self.days}
        self.all=[]
        for r in read(D/(panel+'_events.csv')):
            s=Signal(self.b,r)
            self.ev[s.day].append(s)
            self.all.append(s)
        assert all(a.i<c.i for a,c in zip(self.all,self.all[1:]))
        for day,ev in self.ev.items():
            for j,s in enumerate(ev):
                s.j=j
        self.first={(day,op):next((s for s in ev if not s.pin and op in s.pass_set),None)
                    for day,ev in self.ev.items() for op in OPEN}
        self.later={(day,pol):[s for s in ev if pol in s.pass_set] for day,ev in self.ev.items() for pol in LATER}
    @lru_cache(None)
    def exit(self,s,rule,prior,m):
        b=self.b
        i,d=s.i,s.d
        initial=b[i].c+d*m.entry
        floor=-m.stop
        raised=rule in ('protect','protect14')
        if rule.isdigit():target=int(rule)
        elif rule in ('runner','protect'):target=100000
        elif rule=='protect14':target=14
        else:
            extend={'grade14':s.is_a,'pace14':s.sec>=25,'drive14':s.drive>=.5,'fast14':s.fast>=50,
                    'dir14':s.eff>=.4,'follow14':False,'follow21':False,'clean14':False,'two14':False}[rule]
            target=14 if extend else 7
        need=target-prior+m.exit
        best=0; heat=0
        for j in range(i+1,len(b)):
            z=b[j]
            if z.time[:10]!=s.day or not regular(z) or not valid(z) or z.ms-b[j-1].ms>900000:
                raise ValueError((s.sid,b[i].time,z.time,rule,m,'unresolved'))
            hi=d*((z.h if d==1 else z.l)-initial)
            lo=d*((z.l if d==1 else z.h)-initial)
            close=d*(z.c-initial)
            # Only the raised-stop +14 variant can span both levels on a seven-tick bar.
            # If the open settles the order use it. Otherwise assume the stop came first.
            if lo<=floor and hi>=need+m.through:
                assert floor>0 and raised
                if d*(z.o-initial)>=need+m.through:return j,need-m.exit,'target at open'
                if d*(z.o-initial)>floor:return j,floor-m.exit,'ambiguous stop first'
            if lo<=floor:
                fill=min(floor,d*(z.o-initial))
                return j,fill-m.exit,'raised stop' if floor>0 else 'stop'
            if hi>=need+m.through:return j,need-m.exit,'target'
            if (z.c-z.o)*d<0 and close>=m.exit:return j,close-m.exit,'opposite'
            # All decisions below affect only subsequent bars.
            best=max(best,hi);heat=min(heat,lo)
            if raised and close>7+m.exit:floor=7+m.exit
            if (j==i+1 and ((rule.startswith('follow') and close>=4) or (rule=='clean14' and close>=4 and heat>=-2))) or (j==i+2 and rule=='two14' and close>=4 and heat>=-3):
                need=(21 if rule=='follow21' else 14)+m.exit
        raise RuntimeError('end of data')

    def day(self,date,opening,rule,later,limit,m,audit=None,omit=None):
        cap,budget=LIMITS[limit]
        if opening=='either':s=next((x for x in self.ev[date] if x.sid!=omit),None)
        elif omit is None and (date,opening) in self.first:s=self.first[date,opening]
        else:s=next((x for x in self.ev[date] if not x.pin and x.sid!=omit and opening in x.pass_set),None)
        if not s:return (0,0,0,0,0)
        j,pnl,why=self.exit(s,rule,0,m)
        first=pnl
        net=pnl
        n=1;low=min(0,net)
        stops=int(why=='stop')
        if audit is not None:audit.append(self.record(date,n,s,j,pnl,net,why,m))
        if net<7 and n<cap and net-m.stop-m.exit>=-budget:
            for a in self.later[date,later]:
                if a.i<j or a.sid==omit:continue
                if later.startswith('cool') and a.ms-self.b[j].ms<60000*int(later[-1]):continue
                j,pnl,why=self.exit(a,'7',net,m)
                n+=1;net+=pnl;low=min(low,net);stops+=int(why=='stop')
                if audit is not None:audit.append(self.record(date,n,a,j,pnl,net,why,m))
                if net>=7 or n>=cap or net-m.stop-m.exit< -budget:break
        return (net,n,first,low,stops)
    def record(self,date,n,s,j,pnl,net,why,m):
        entry=self.b[s.i].c+s.d*m.entry
        return dict(day=date,n=n,id=s.sid,grade=s.grade,side='Long' if s.d>0 else 'Short',time=s.time,entry=entry/4,
                    end=self.b[j].time[11:],fill=(entry+s.d*pnl)/4,reason=why,pnl=pnl,net=net,
                    pace=s.sec,efficiency=s.eff,pb_ratio=s.ratio if not s.pin else '',slope8=s.fast,slope24=s.slow,
                    separation=s.sep,seconds=(self.b[j].ms-s.ms)/1000)
    def run(self,cfg,m=Costs(),audit=None,omit=None):
        return np.array([self.day(day,*cfg,m,audit,omit) for day in self.days],dtype=np.int32)

def stats(a):
    net,n,first,low,stops=a.T
    eq=net.cumsum()
    start=eq-net
    return dict(active=int(sum(n>0)),first_net=int(first.sum()),one=int(sum(first>=7)),goals=int(sum(net>=7)),
                positive=int(sum(net>0)),losses=int(sum(net<0)),trades=int(n.sum()),stops=int(stops.sum()),
                net=int(net.sum()),worst=int(net.min()),low=int(low.min()),best=int(net.max()),max_trades=int(n.max()),
                after_fee=int((net-n).sum()),dd=int((np.maximum.accumulate(start)-start-low).max()))
