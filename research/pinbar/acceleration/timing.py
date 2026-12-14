"""Replay time-aware variants of the fixed 12/7 research rule. No chart or feedback writes."""
import sys
from pathlib import Path
from collections import Counter
from statistics import median
from itertools import product
from functools import lru_cache
from dataclasses import dataclass

HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE.parent/'balance'))
from engine import Study, Costs, TESTS, stats, valid, regular, np, write, read, D

OUT=D.parent/'mesz26_acceleration'
OUT.mkdir(exist_ok=True)
COSTS={**TESTS,'both':Costs(entry=1,exit=3)}
CFG=('break10','12','sep10','3x32')

def ratio(a,b):
    return a/b if b>0 else None

def measure(p):
    for s in p.all:
        b=p.b
        i=s.i
        ms=[b[j].ms-b[j-1].ms for j in range(i-5,i+1)]
        a,b1,c,x,y,z=ms
        impulse=a+b1+c
        prior=x+y
        # Rounding collisions have no inferred ordering of durations. Do not exclude the trade.
        usable=min(ms)>0 and p.b[i-6].time[:10]==s.day and regular(p.b[i-6])
        pb_ticks=s.d*(b[i-3].c-b[i-1].c)
        trig_ticks=s.d*(b[i].c-b[i-1].c)
        s.fields=dict(day=s.day,id=s.sid,kind='PIN' if s.pin else 'EMA',grade=s.grade,time=s.time,
                      side='Long' if s.d==1 else 'Short',usable=usable,**{'ms'+str(n+1):v for n,v in enumerate(ms)},
                      trigger_ms=z,vs_two=ratio(2*z,prior),vs_last=ratio(z,y),vs_prior5=ratio(5*z,prior+impulse),
                      recent_three=ratio(y+z+x,impulse),vs_local=ratio(z,median(ms[:-1])),
                      vs_impulse=ratio(3*z,impulse) if not s.pin else '',
                      pullback_vs_impulse=ratio(3*prior,2*impulse) if not s.pin else '',
                      pullback_2_vs_1=ratio(y,x) if not s.pin else '',
                      pb_ticks=pb_ticks if not s.pin else '',signal_ticks=trig_ticks,
                      speed_ratio=ratio(trig_ticks*prior,z*pb_ticks) if not s.pin else '',
                      box100=s.box if not s.pin else '',sep=s.sep,eligible_first=not s.pin and s.box>=10,
                      eligible_later=s.sep>=10)
        s.factors={
            'trigger_fast':2*z<prior,'trigger_slow':2*z>=prior,
            'faster_than_last':z<y,'faster_than_both':z<min(x,y),
            'faster_than_median':z<median(ms[:-1]),'faster_than_five':5*z<prior+impulse,
            'three_accelerating':z<y<x,'three_slowing':z>y>x,
            'recent_three_faster':x+y+z<impulse,'faster_than_impulse':3*z<impulse,
            'pullback_slows':y>x,'pullback_slow_per_bar':3*prior>2*impulse,
            'pullback_faster_per_bar':3*prior<2*impulse,'avoid_stall':prior<2*impulse,
            'reaccelerates':y>x and 2*z<prior,
            'slow_pullback_fast_trigger':3*prior>2*impulse and 2*z<prior,
            'displacement_speedup':trig_ticks*prior>pb_ticks*z,
            'at_least_one_second':z>=1000,'at_least_two_seconds':z>=2000,
            'steady':max(ms)<=4*min(ms),
            'skip_burst':4*z>=prior,'skip_stall':z<prior,
            'middle_speed':4*z>=prior and z<prior,
        }
        for cutoff in [0.25,0.5,0.75,1,1.25,1.5,2,2.5,3,4]:
            s.factors['under_'+str(cutoff)]=2*z<prior*cutoff
            s.factors['at_least_'+str(cutoff)]=2*z>=prior*cutoff
        if s.pin:
            # Pins have no required two-bar pullback, compare to existing bars only.
            for k in ['faster_than_impulse','pullback_slows','pullback_slow_per_bar','pullback_faster_per_bar',
                      'avoid_stall','reaccelerates','slow_pullback_fast_trigger','displacement_speedup']:
                del s.factors[k]

@dataclass(frozen=True)
class Rule:
    stage:str='baseline'
    factor:str='none'
    yes:int=12
    no:int=12
    def name(self):
        return self.stage+' / '+self.factor+(' / %s:%s'%(self.yes,self.no) if self.yes!=12 or self.no!=12 else '')

def menu():
    yield Rule()
    # Direct controls for using timing to allocate larger targets.
    for t in [7,9,10,11,13,14,16]:yield Rule('fixed','none',t,t)
    shared=['trigger_fast','trigger_slow','faster_than_last','faster_than_both','faster_than_median',
            'faster_than_five','three_accelerating','three_slowing','recent_three_faster',
            'at_least_one_second','at_least_two_seconds','steady','skip_burst','skip_stall','middle_speed']
    ema=['faster_than_impulse','pullback_slows','pullback_slow_per_bar','pullback_faster_per_bar',
         'avoid_stall','reaccelerates','slow_pullback_fast_trigger','displacement_speedup']
    for factor in shared+ema:
        for stage in ('open','later_ema','all_ema'):
            yield Rule(stage,factor)
        if factor in shared:yield Rule('later_pin',factor)
        for yes,no in [(12,7),(7,12),(14,12),(12,14)]:
            yield Rule('at_entry',factor,yes,no)
    for factor in ['favorable','plus_four','positive_clean','faster_than_trigger','faster_than_pullback',
                   'positive_faster_trigger','positive_faster_pullback','plus_four_faster_trigger',
                   'plus_four_faster_pullback','positive_faster_per_tick','two_accelerating','two_positive']:
        for yes,no in [(12,7),(7,12),(14,12),(12,14)]:
            yield Rule('after_close',factor,yes,no)
    for v in [0.25,0.5,0.75,1,1.25,1.5,2,2.5,3,4]:
        for st in ['open','later_ema','later_pin']:
            for sense in ['at_least_','under_']:yield Rule(st,sense+str(v))

class Timing:
    def __init__(self,panel):
        self.p=Study(panel)
        measure(self.p)
        self.days=self.p.days
        self.panel=panel

    @lru_cache(None)
    def follow(self,s,r,m):
        b=self.p.b
        d=s.d; i=s.i
        price=b[i].c+d*m.entry
        # All opening trades start at the smaller target. A qualifying close can only
        # raise it AFTER earlier exits have been checked. No retroactive fill.
        t=min(r.yes,r.no)
        at=2 if r.factor.startswith('two_') else 1
        for j in range(i+1,len(b)):
            z=b[j]
            assert z.time[:10]==s.day and regular(z) and valid(z) and z.ms-b[j-1].ms<=900000
            hi=d*((z.h if d==1 else z.l)-price)
            lo=d*((z.l if d==1 else z.h)-price)
            close=d*(z.c-price)
            if lo<=-14:return j,min(-14,d*(z.o-price))-m.exit,'stop',t
            if hi>=t+m.exit+m.through:return j,t,'target',t
            if (z.c-z.o)*d<0 and close>=m.exit:return j,close-m.exit,'opposite',t
            if j==i+at:
                dt=z.ms-b[j-1].ms
                sig=b[i].ms-b[i-1].ms
                pb=b[i-1].ms-b[i-3].ms
                prior=b[j-1].ms-b[j-2].ms
                if dt<=0 or prior<=0 or not s.fields['usable']:continue
                cond={
                    'favorable':close>0,'plus_four':close>=4,'positive_clean':close>0 and lo>=-2,
                    'faster_than_trigger':dt<sig,'faster_than_pullback':2*dt<pb,
                    'positive_faster_trigger':close>0 and dt<sig,
                    'positive_faster_pullback':close>0 and 2*dt<pb,
                    'plus_four_faster_trigger':close>=4 and dt<sig,
                    'plus_four_faster_pullback':close>=4 and 2*dt<pb,
                    'positive_faster_per_tick':close>0 and close*sig>s.fields['signal_ticks']*dt,
                    'two_accelerating':dt<prior<sig and close>0,
                    'two_positive':d*(b[j-1].c-price)>0 and d*(z.c-b[j-1].c)>0,
                }[r.factor]
                t=r.yes if cond else r.no
        raise RuntimeError(s.sid)

    def run(self,r,m=Costs(),log=None,cap=3,goal=7):
        res=[]
        for day,ev in self.p.ev.items():
            busy=-1;n=net=low=first=stops=0
            for s in ev:
                if net>=goal or n>=cap or net-14-m.exit< -32:break
                if s.i<busy:continue
                if not n and (s.pin or s.box<10):continue
                if n and s.sep<10:continue
                stage='open' if not n else 'later_pin' if s.pin else 'later_ema'
                ok=s.fields['usable']
                if (r.stage==stage or (r.stage=='all_ema' and not s.pin)) and ok and not s.factors[r.factor]:
                    continue
                if n==0 and r.stage=='after_close':
                    busy,pnl,why,t=self.follow(s,r,m)
                else:
                    if n:t=goal
                    elif r.stage=='at_entry':t=(r.yes if s.factors[r.factor] else r.no) if ok else 12
                    else:t=r.yes
                    busy,pnl,why=self.p.exit(s,str(t),net,m)
                if n==0:first=pnl
                n+=1;net+=pnl;low=min(net,low);stops+=why=='stop'
                if log is not None:
                    log.append(dict(**self.p.record(day,n,s,busy,pnl,net,why,m),target=t-(net-pnl),
                                    trigger=s.trigger,vs_two=s.fields['vs_two']))
            res.append((net,n,first,low,stops))
        return np.array(res,dtype=np.int32)

def test(panel):
    sim=Timing(panel)
    cases=list(menu())
    assert len(set(cases))==len(cases)
    metrics=[];alltrades=[];byday=[];isolated=[]
    for s in sim.p.all:
        if not s.fields['eligible_first'] and not s.fields['eligible_later']:continue
        for t in [7,12,14]:
            j,pnl,reason=sim.p.exit(s,str(t),0,Costs())
            isolated.append(dict(**s.fields,target=t,pnl=pnl,reason=reason,end=sim.p.b[j].time[11:]))
    write(OUT/(panel+'_individual.csv'),isolated)
    write(OUT/(panel+'_signals.csv'),[s.fields for s in sim.p.all])
    arr=[]
    for r in cases:
        log=[]
        a=np.array([sim.run(r,m,log if k=='base' else None) for k,m in COSTS.items()])
        if r==Rule():
            for k,(name,m) in enumerate(COSTS.items()):
                assert np.array_equal(a[k],sim.p.run(CFG,m))
            base=a.copy()
            expected=read(D/(panel+'_selected.csv'))
            assert [(x['id'],x['pnl'],x['end']) for x in log]==[(x['id'],int(x['pnl']),x['end']) for x in expected]
        arr.append(a)
        delta=a[0,:,0]-base[0,:,0]
        meta=dict(name=r.name(),stage=r.stage,factor=r.factor,yes=r.yes,no=r.no)
        vals=stats(a[0])
        split=20 if panel=='Z' else 16
        metrics.append(dict(**meta,**vals,change=int(delta.sum()),earlier=int(delta[:split].sum()),later=int(delta[split:].sum()),
                            improve=int(sum(delta>0)),worsen=int(sum(delta<0)),without_best=int(delta.sum()-max(delta)),
                            **{k:int(a[j,:,0].sum()) for j,k in enumerate(COSTS) if j}))
        alltrades.extend(dict(name=r.name(),**t) for t in log)
        for i,day in enumerate(sim.days):
            byday.append(dict(name=r.name(),day=day,net=a[0,i,0],n=a[0,i,1],first=a[0,i,2],change=delta[i]))
    for name,x in [('summary',metrics),('ledger',alltrades),('daily',byday)]:write(OUT/(panel+'_'+name+'.csv'),x)
    print(panel,len(metrics),'baseline',metrics[0], 'distinct daily totals',len(set(tuple(x[0,:,0]) for x in arr)))
    return sim,cases,np.array(arr)

if __name__=='__main__':
    for panel in 'ZU':test(panel)
