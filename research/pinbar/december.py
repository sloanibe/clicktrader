"""Fixed-size, closed-bar research. Reads existing signals and never writes chart files."""
from dataclasses import dataclass
from functools import lru_cache
from itertools import product
from pathlib import Path
import argparse
import csv
import random
import struct
import zipfile
from datetime import datetime, timedelta

from study import DATA, Bar, load, valid, regular, matches, collect, annotate, write
from recovery import REVIEW, signals

DEC = '2026-12-03'
ROOT = Path(__file__).resolve().parents[2]


@dataclass(frozen=True)
class Model:
    entry: int = 0
    exit: int = 2
    stop: int = 14
    goal: int = 7
    through: int = 0
    gross_flip: bool = False
    gross_goal: bool = False
    opposite: bool = True


BASE = Model()


def old_asks():
    """Independent asset month, ask-only rebuilt bars from the Seven study cache."""
    folder = ROOT/'research/seven'
    with (folder/'results/coverage.csv').open() as f:
        dates = {r['day'] for r in csv.DictReader(f) if r['source']=='ask' and r['split']=='discovery'}
    bars = []
    assert len(dates)==32
    for file in ['MESU26-Tick-Ask','MESU26-Tick-Ask-2']:
        with zipfile.ZipFile(folder/'cache'/(file+'.npz')) as z:
            raw = z.read('bars.npy')
        assert raw[:8]==b'\x93NUMPY\x01\x00' and b"'<i8'" in raw[:80]
        pos = 10+int.from_bytes(raw[8:10],'little')
        fast = slow = None
        for day,sec,o,h,l,c,ask,seq,offset in struct.iter_unpack('<9q',raw[pos:]):
            fast = c if fast is None else fast+(c-fast)*2/9
            slow = c if slow is None else slow+(c-slow)*2/25
            if str(day) not in dates:
                continue
            t = datetime.strptime(str(day),'%Y%m%d')+timedelta(seconds=sec)
            bars.append(Bar(len(bars),str(t),int((t-datetime(1970,1,1)).total_seconds())*1000,o,h,l,c,fast,slow))
    return bars


class Panel:
    def __init__(self,bars,native):
        self.bars=bars
        self.days=sorted({b.time[:10] for b in bars if regular(b)})
        self.lookup={}
        self.ema=[]
        self.visible=set()
        if native:
            for i,r in signals(bars,REVIEW/'PinBarFeedbackV1_MESZ26.csv'):
                self.lookup[i]=r['Id']
                if not r['BlockedBy']:
                    self.visible.add(i)
            with (DATA/'Ema8FeedbackV4_MESZ26.csv').open(encoding='utf-8-sig') as f:
                for r in csv.DictReader(f):
                    if r['Source']!='AutoCandidate' or r['QualityV4'] not in ('A+','A','B'):
                        continue
                    i=int(r['BarIndex'])-bars[0].idx
                    b=bars[i]
                    assert b.time==r['Time'] and (b.c==b.h)==(r['Direction']=='Long') and r['OppBars']=='2'
                    self.ema.append((i,'E'+r['Id']))
        rows,_=collect(bars)
        pool=[x for x in rows if x['tail']>=2 and x['fast']>=40 and x['slow']>=25 and x['extreme']>=1]
        baseline=[x for x in pool if matches(x)]
        annotate(bars,baseline)
        if native:
            assert {x['index']-bars[0].idx for x in baseline}==set(self.lookup)
        self.pool=[]
        for x in pool:
            i=x['index']-bars[0].idx
            b=bars[i]
            d=1 if b.c==b.h else -1
            x['id']=self.lookup.get(i,'X'+str(b.idx))
            x['i']=i
            x['step']=d*(b.fast-bars[i-1].fast)
            x['pre_air']=d*((b.l if d>0 else b.h)-bars[i-1].fast)
            x['speed']=x['impulse']/max(.001,(bars[i-1].ms-bars[i-4].ms)/1000)
            x['momentum']=d*(bars[i-1].c-bars[i-6].c) if i>=6 else 0
            x['swing']=d*(b.c-(max(k.h for k in bars[i-12:i-3]) if d>0 else
                                min(k.l for k in bars[i-12:i-3]))) if i>=12 else 0
            self.pool.append(x)
        self.baseline=baseline

    @lru_cache(maxsize=None)
    def exit_at(self,i,need,m):
        b=self.bars[i]
        d=1 if b.c==b.h else -1
        entry=b.c+d*m.entry
        best=0
        for j in range(i+1,len(self.bars)):
            z=self.bars[j]
            if z.time[:10]!=b.time[:10] or not regular(z) or not valid(z) or z.ms-self.bars[j-1].ms>900000:
                break
            hi=d*((z.h if d==1 else z.l)-entry)
            lo=d*((z.l if d==1 else z.h)-entry)
            move=d*(z.c-entry)
            assert not (hi>=need+m.through and lo<=-m.stop)
            if lo<=-m.stop:
                return j,-m.stop,'Stop'
            if hi>=need+m.through:
                return j,need,'Goal'
            best=max(hi,best)
            if m.opposite and best>0 and move>=(0 if m.gross_flip else m.exit) and (z.c-z.o)*d<0:
                return j,move,'Flip'
        return i,0,'Unresolved'

    def replay(self,pins,mode='Pin',model=BASE,policy='All',end='11:00',audit=None,only=None):
        """Recompute occupancy as exits change. An exit bar may become an entry at its close."""
        events=[] if mode=='EMA' else [(x['i'],x['id']) for x in pins]
        if mode!='Pin':
            events=sorted(events+self.ema)
        result=[]
        for day in (self.days if only is None else [only]):
            result.append(dict(day=day,trades=0,stops=0,gross=0,net=0,low=0,first='',last='',finish='',
                               one=0,goal=0,unresolved=0,pin_net=0,ema_net=0,peak=0,drawdown=0))
        sessions={x['day']:x for x in result}
        date=None
        for i,sid in events:
            b=self.bars[i]
            day=b.time[:10]
            if day not in sessions or b.time[11:16]>=end:
                continue
            if day!=date:
                date=day
                s=sessions[day]
                busy=-1
                leader=None
                pin_loss=False
                pin_count=0
                prev_stop=-1
            pin=not sid.startswith('E')
            if s['goal'] or s['unresolved'] or i<busy:
                continue
            if s['trades']:
                if policy=='Five and 32' and (s['trades']>=5 or s['net']-model.stop-model.exit < -32): continue
                if policy=='Joint cap' and (s['trades']>=3 or s['net']-model.stop-model.exit < -32): continue
                if policy=='Lock' and pin!=leader: continue
                if policy=='EMA recovery' and pin: continue
                if policy=='Pin recovery' and not pin: continue
                if policy=='One pin' and pin and pin_count: continue
                if policy=='No pins after pin loss' and pin and pin_loss: continue
                if policy=='Skip after two stops' and s['stops']>=2: continue
                if policy=='Stop after first loss' and s['stops']: continue
                if policy=='Pause 5m' and prev_stop>=0 and b.ms-prev_stop<300000: continue
                if policy.startswith('Cap ') and s['trades']>=int(policy[4:]): continue
                if policy.startswith('Budget ') and s['net']-model.stop-model.exit < -int(policy[7:]): continue
            else:
                leader=pin
                s['first']=sid
            prior=s['net']
            need=model.goal-s['gross'] if model.gross_goal else model.goal-prior+model.exit
            j,move,reason=self.exit_at(i,need,model)
            if reason=='Unresolved':
                s['unresolved']=1
                continue
            busy=j
            z=self.bars[j]
            pnl=move-model.exit
            s['gross']+=move
            s['net']+=pnl
            s['peak']=max(s['peak'],s['net'])
            s['drawdown']=max(s['drawdown'],s['peak']-s['net'])
            s['low']=min(s['low'],s['net'])
            s['pin_net' if pin else 'ema_net']+=pnl
            s['trades']+=1
            pin_count+=int(pin)
            if reason=='Stop':
                s['stops']+=1
                pin_loss|=pin
                prev_stop=z.ms
            s['goal']=int(reason=='Goal')
            s['one']=int(s['trades']==1 and s['goal'])
            s['last']=sid
            s['finish']=z.time[11:]
            if audit is not None:
                d=1 if b.c==b.h else -1
                audit.append(dict(day=day,n=s['trades'],id=sid,setup='Pin' if pin else 'EMA',
                    side='Long' if d==1 else 'Short',entry_time=b.time[11:],entry=(b.c+d*model.entry)/4,
                    prior=prior,needed_move=need,exit_time=z.time[11:],reason=reason,
                    chart_exit=(b.c+d*(model.entry+move))/4,fill=(b.c+d*(model.entry+pnl))/4,
                    move=move,exit_cost=model.exit,pnl=pnl,running=s['net']))
        return result


def stats(rows):
    net=sum(x['net'] for x in rows)
    peak=dd=balance=0
    for x in rows:
        dd=max(dd,peak-balance-x['low'],x['drawdown'])
        peak=max(peak,balance+x['peak'])
        balance+=x['net']
    out={k:sum(x[k] for x in rows) for k in ('one','goal','trades','stops','net','unresolved')}
    out.update(days=len(rows),active=sum(x['trades']>0 for x in rows),positive=sum(x['net']>0 for x in rows),
               worst=min(x['net'] for x in rows),low=min(x['low'] for x in rows),dd=dd,
               max_trades=max(x['trades'] for x in rows),after_fee1=net-out['trades'])
    dec=next((x for x in rows if x['day']==DEC),None)
    out.update(dec3=dec['net'] if dec else '',dec_entries=dec['trades'] if dec else '',dec_low=dec['low'] if dec else '')
    return out


def named(z):
    base=z.baseline
    yield 'V1',base
    for n in range(5):
        yield 'Only PB'+str(n),[x for x in z.pool if matches(x,tail=7-n) and x['body']==n]
    for n in (1,3,4,5):
        yield 'Max PB'+str(n),[x for x in z.pool if matches(x,tail=7-n)]
    for label,test in [
        ('No doji',lambda x:x['body']>0),
        ('First in run',lambda x:x['order']==1),
        ('First ten aligned bars',lambda x:x['age']<=10),
        ('Later than ten bars',lambda x:x['age']>10),
        ('Higher prior impulse',lambda x:x['impulse']>=15),
        ('Prev open hit',lambda x:x['reach']>=0),
        ('Beyond prior open',lambda x:x['reach']>=1),
        ('Open missed',lambda x:x['reach']<0),
        ('Air 3 to 5',lambda x:x['air']<=5),
        ('Air above 5',lambda x:x['air']>5),
        ('Fast below 75',lambda x:x['fast']<75),
        ('Slow below 60',lambda x:x['slow']<60),
        ('Prior EMA clear 5',lambda x:x['pre_air']>=5),
        ('Separation below 10',lambda x:x['sep']<10),
        ('Clear 2 to 4',lambda x:x['clear']<=4),
        ('Swing 6',lambda x:x['swing']>=6),
        ('Speed one tick per second',lambda x:x['speed']>=1),
        ('Formation under 10s',lambda x:x['seconds']<10),
        ('Formation 2s or more',lambda x:x['seconds']>=2),
        ('Short only',lambda x:x['side']=='Short'),
        ('Long only',lambda x:x['side']=='Long'),
        ('Open to 08',lambda x:x['block']=='Open'),
        ('After 06:35',lambda x:x['time'][11:16]>='06:35'),
        ('After 06:45',lambda x:x['time'][11:16]>='06:45')]:
        yield label,[x for x in base if test(x)]
    for key,values in [('fast',[45,65,70,72,74,75,76,77]),('slow',[30,40,50,55,60,65,70]),
                       ('sep',[3,5,8,10,12,15]),('gap',[7,8,9,11,12,13,14]),
                       ('clear',[0,1,3,4,5,6]),('expansion',[0,.5,1,1.5,2]),
                       ('reach',[-7,-1,2]),('impulse',[8,12,16,20])]:
        for level in values:
            yield key+' '+str(level),[x for x in z.pool if matches(x,**{key:level})]
    for lo,hi in [(0,1),(1,3),(3,5),(5,7)]:
        yield 'Air band %d-%d'%(lo,hi),[x for x in z.pool if matches(x,gap=7) and lo<=x['air']<hi]


def prefix(row,name):
    return {name+k:v for k,v in row.items()}


def score(z,pins,mode,model,policy):
    s=z.replay(pins,mode,model,policy)
    values=stats(s)
    if len(z.days)==30:
        for tag,q in [('early',s[:20]),('other9',[x for x in s[20:] if x['day']!=DEC])]:
            part=stats(q)
            values.update({tag+'_'+key:part[key] for key in ['net','trades','goal','active','low']})
    return values


MODELS={'Exit2':BASE, 'Entry1 only':Model(1,0), 'Zero costs':Model(0,0),
        'Exit1':Model(exit=1),'Exit3':Model(exit=3),'Exit2 through':Model(through=1),
        'Exit2 plus entry1':Model(entry=1),'Exit2 gross flip':Model(gross_flip=True),
        'Exit2 gross goal':Model(gross_goal=True),'Exit2 stop12':Model(stop=12),
        'Exit2 no flip':Model(opposite=False)}

POLICIES=['All','Lock','EMA recovery','Pin recovery','No pins after pin loss','One pin',
          'Stop after first loss','Skip after two stops','Cap 2','Cap 3','Cap 4','Cap 5',
          'Budget 24','Budget 32','Budget 40','Budget 48','Pause 5m']


def policy_study(z,u,out):
    logs=[]
    days=[]
    scores=[]
    for mode in ['Pin','EMA','Both']:
        for policy in POLICIES:
            if mode!='Both' and policy in POLICIES[1:6]:
                continue
            for tag,m in MODELS.items():
                rec=[]
                rows=z.replay(z.baseline,mode,m,policy,audit=rec)
                if tag in ('Exit2','Entry1 only','Exit2 through','Exit2 stop12'):
                    logs.extend(dict(mode=mode,rule=policy,model=tag,**x) for x in rec)
                    days.extend(dict(mode=mode,rule=policy,model=tag,**x) for x in rows)
                scores.append(dict(mode=mode,rule=policy,model=tag,**stats(rows),
                                   without_dec3=sum(x['net'] for x in rows if x['day']!=DEC)))
    write(out/'policies.csv',scores)
    write(out/'daily.csv',days)
    write(out/'trades.csv',logs)
    write(out/'dec03.csv',[x for x in logs if x['day']==DEC and x['rule']=='All' and x['model']=='Exit2'])
    # Original visible list versus all signals with suppression recomputed for current positions.
    visible=[p for p in z.baseline if p['i'] in z.visible]
    for mode in ('Both','Pin'):
        for model in [BASE,Model(1,0)]:
            a,b=[],[]
            z.replay(visible,mode,model,audit=a)
            z.replay(z.baseline,mode,model,audit=b)
            assert a==b
    controls=[]
    for end in ['08:00','09:00','10:00','11:00','13:00']:
        for mode in ('Pin','Both','EMA'):
            for policy in ('All','Budget 32','Cap 3'):
                for stop in [7,9,10,11,12,13,14,15,16,18,21]:
                    if end!='11:00' and stop!=14: continue
                    controls.append(dict(mode=mode,rule=policy,end=end,stop=stop,
                        **stats(z.replay(z.baseline,mode,Model(stop=stop),policy,end))))
    write(out/'stops_time.csv',controls)
    records=[]
    for label,sample in named(z):
        for mode in ('Pin','Both'):
            for policy in ('All','Budget 32','Cap 3'):
                records.append(dict(filter=label,mode=mode,rule=policy,
                    **score(z,sample,mode,BASE,policy)))
    write(out/'filters.csv',records)
    old=[]
    for label,sample in named(u):
        for policy in ('All','Budget 32','Cap 3'):
            old.append(dict(filter=label,rule=policy,**stats(u.replay(sample,policy=policy))))
    write(out/'prior_contract.csv',old)


def buckets(z):
    pins=[x for x in z.pool if x['time'][11:16]<'11:00' and x['body']<=4 and x['reach']>=-2 and x['clear']>=1]
    def select(fn):
        mask=0
        for i,x in enumerate(pins):
            if fn(x):
                mask |= 1<<i
        return mask
    bodies={s:select(lambda x:x['body'] in s) for s in ((0,1),(0,1,2),(1,2),(0,1,2,3),(0,1,2,3,4),(2,3))}
    masks={key:{v:select(lambda x:x[key]>=v) for v in levels} for key,levels in
           [('fast',[55,60,70,74]),('slow',[35,45,55]),('gap',[8,10,12]),('reach',[-2,0]),
            ('clear',[1,2,4]),('sep',[0,8])]}
    def decode(mask):
        result=[]
        while mask:
            bit=mask&-mask
            result.append(pins[bit.bit_length()-1])
            mask-=bit
        return result
    for b,*values in product(bodies,*masks.values()):
        mask=bodies[b]
        for levels,v in zip(masks.values(),values):
            mask &= levels[v]
        yield dict(bodies='PB'+''.join(map(str,b)),**dict(zip(masks,values))),mask,decode


def grid(z,u,out):
    # Select by early sessions only. No date-specific features. Capped risk throughout this grid.
    rows=[]
    cached={}
    for cfg,mask,decode in buckets(z):
        if mask not in cached:
            pins=decode(mask)
            cases=[z.replay(pins,'Pin',model,'Budget 32')[:20] for model in (BASE,Model(through=1))]
            a,b=map(stats,cases)
            eligible=min(a['active'],b['active'])>=16 and not (a['unresolved'] or b['unresolved'])
            rank=min(a['after_fee1'],b['after_fee1'])
            cached[mask]=dict(eligible=eligible,rank=rank,train=a['net'],through=b['net'],
                              train_goals=a['goal'],train_trades=a['trades'],train_active=a['active'])
            cached[mask]["id"]=len(cached)
        rows.append(dict(**cfg,**cached[mask]))
    # Tie break by mean outcome, fewer attempts and original enumeration order.
    rows.sort(key=lambda r:(r['eligible'],r['rank'],r['train']+r['through'],-r['train_trades']),reverse=True)
    lookup={tuple(row[k] for k in cfg):row for row in rows}
    for dataset,tag in [(z,'check'),(u,'prior')]:
        results={}
        for pars,mask,decode in buckets(dataset):
            row=lookup[tuple(pars.values())]
            if mask not in results:
                sample=decode(mask)
                checks=dataset.replay(sample,'Pin',BASE,'Budget 32')
                if tag=='check':
                    rowset=[x for x in checks[20:] if x['day']!=DEC]
                else:
                    rowset=checks
                a=stats(rowset)
                results[mask]={tag+'_'+key:a[key] for key in ['active','net','trades','goal','low','after_fee1','unresolved']}
                if tag=='check':
                    results[mask]['dec3']=next(x['net'] for x in checks if x['day']==DEC)
            row.update(results[mask])
    write(out/'grid.csv',rows)
    print('grid',len(rows),len(cached),sum(r['eligible'] for r in rows),rows[0])


def deeper(z,u,out):
    # Pre-existing EMA grades and recovery ownership. The pin rules remain unchanged here.
    with (DATA/'Ema8FeedbackV4_MESZ26.csv').open(encoding='utf-8-sig') as f:
        grades={'E'+r['Id']:r['QualityV4'] for r in csv.DictReader(f)}
    emalist=z.ema
    routing=[]
    daypaths=[]
    logs=[]
    for floor,allowed in [('B',{'A+','A','B'}),('A',{'A+','A'}),('A+',{'A+'})]:
        z.ema=[pair for pair in emalist if grades[pair[1]] in allowed]
        for pol in ['All','Cap 3','Budget 32','Joint cap','Lock','Pin recovery','EMA recovery']:
            for tag in ('Exit2','Exit2 through','Exit3','Exit1','Exit2 stop12','Exit2 plus entry1'):
                audit=[]
                days=z.replay(z.baseline,'Both',MODELS[tag],pol,audit=audit)
                routing.append(dict(ema_floor=floor,policy=pol,fill=tag,**stats(days)))
                if tag=='Exit2':
                    daypaths.extend(dict(ema_floor=floor,policy=pol,**x) for x in days)
                    logs.extend(dict(ema_floor=floor,policy=pol,**x) for x in audit if x['day']==DEC)
    z.ema=emalist
    write(out/'routing.csv',routing)
    write(out/'routing_days.csv',daypaths)
    write(out/'routing_dec03.csv',logs)

    focus=[]
    samplepaths=[]
    robustness=[]
    for dataset,source in [(z,'MESZ26'),(u,'MESU26')]:
        choices=dict(named(dataset))
        candidates={k:choices[k] for k in ['V1','Max PB1','Max PB3','Max PB4','Only PB2','First in run',
                         'First ten aligned bars','Swing 6','Short only','Long only','fast 70','fast 72','fast 74',
                         'fast 76','gap 11','gap 12','gap 13','Prev open hit','clear 4','slow 60']}
        for v in (70.5,71,71.5,72.5,73,73.5,74.5,75.5,76.5):
            candidates['fast '+str(v)]=[x for x in dataset.baseline if x['fast']>=v]
        for v in (10.25,10.5,10.75,11.25,11.5,11.75,12.25):
            candidates['gap '+str(v)]=[x for x in dataset.baseline if x['gap']>=v]
        for a in [70,72,74]:
            for c in [10.5,11,11.5]:
                candidates['fast %d gap %s'%(a,c)]=[x for x in dataset.baseline if x['fast']>=a and x['gap']>=c]
        for nm,test in [('Early or air',lambda x:x['age']<=10 or x['gap']>=11),
                        ('Early and air',lambda x:x['age']<=10 and x['gap']>=11),
                        ('First and air',lambda x:x['order']==1 and x['gap']>=11),
                        ('Air and swing',lambda x:x['swing']>=6 and x['gap']>=11),
                        ('Gap 11 short',lambda x:x['gap']>=11 and x['side']=='Short'),
                        ('Gap 11 long',lambda x:x['gap']>=11 and x['side']=='Long')]:
            candidates[nm]=[x for x in dataset.baseline if test(x)]
        for name,subset in candidates.items():
            for mode in (['Pin','Both'] if dataset is z else ['Pin']):
                for pol in ['All','Cap 3','Joint cap']:
                    for tag in ['Exit2','Exit2 through','Exit3','Exit1','Exit2 plus entry1','Exit2 stop12']:
                        audit=[] if source=='MESZ26' and tag=='Exit2' and pol=='All' else None
                        rows=dataset.replay(subset,mode,MODELS[tag],pol,audit=audit)
                        if audit is not None:
                            samplepaths.extend(dict(filter=name,mode=mode,**x) for x in audit if x['day']==DEC)
                        if tag=='Exit2':
                            focus.extend(dict(filter=name,mode=mode,policy=pol,contract=source,**x) for x in rows)
                        # Whole periods, including no-signal dates. Distinguish the earlier dataset.
                        rec=dict(filter=name,mode=mode,policy=pol,contract=source,fill=tag,**stats(rows))
                        rec['without_worst']=rec['net']-rec['worst']
                        rec['without_dec3']=sum(x['net'] for x in rows if x['day']!=DEC)
                        robustness.append(rec)
    write(out/'sensitivity.csv',robustness)
    write(out/'alternate_dec03.csv',samplepaths)
    write(out/'alternate_days.csv',focus)
    # Exit-on-touch replays for every V1 setup separately, regardless of daily stopping.
    isolated=[]
    for panel,source in [(z,'MESZ26'),(u,'MESU26')]:
        for x in panel.pool:
            if x['time'][11:16]>='11:00' or not matches(x,tail=2):
                continue
            i=x['i']
            j,move,reason=panel.exit_at(i,9,BASE)
            if reason=='Unresolved':
                continue
            b=panel.bars[i]
            d=1 if x['side']=='Long' else -1
            heat=max(d*(b.c-(k.l if d==1 else k.h)) for k in panel.bars[i+1:j+1])
            isolated.append(dict(contract=source,day=x['day'],id=x['id'],time=x['time'],side=x['side'],
                body=x['body'],fast=x['fast'],slow=x['slow'],gap=x['gap'],air=x['air'],clear=x['clear'],
                sep=x['sep'],reach=x['reach'],age=x.get('age',''),impulse=x['impulse'],exit=reason,
                exit_time=panel.bars[j].time,net=move-2,heat_including_exit=max(0,heat)))
    write(out/'isolated.csv',isolated)

    # Bound impact of single dates using paired whole-day resampling on the native sessions.
    comparisons=[]
    for mode in ('Both','Pin'):
        for name,pol in [('V1','Cap 3'),('V1','Joint cap'),('gap 11','All'),('gap 11','Joint cap'),('gap 11.25','All'),
                         ('fast 72','All'),('Short only','All'),('Max PB3','All'),('Max PB1','All')]:
            def select(n,p):
                return [x for x in focus if x['mode']==mode and x['filter']==n and x['policy']==p and x['contract']=='MESZ26']
            baseline=select('V1','All')
            alternative=select(name,pol)
            assert [x['day'] for x in alternative]==z.days
            delta=[x['net']-y['net'] for x,y in zip(alternative,baseline)]
            rng=random.Random(1203)
            boots=sorted(sum(rng.choices(delta,k=30)) for _ in range(4000))
            comparisons.append(dict(mode=mode,filter=name,policy=pol,improvement=sum(delta),
                better=sum(x>0 for x in delta),worse=sum(x<0 for x in delta),equal=delta.count(0),
                ex_dec=sum(delta)-delta[z.days.index(DEC)],remove_best=sum(delta)-max(delta),
                low=boots[99],high=boots[3899]))
    write(out/'paired.csv',comparisons)


def robustness(z,u,out):
    # Tight grid to display cliffs and how much the December path depends on one trade.
    nearby=[]
    variants=[]
    dec=[]
    traces=[]
    for panel,contract in [(z,'MESZ26'),(u,'MESU26')]:
        for n in range(60,111):
            air=n/20
            pins=[x for x in panel.baseline if x['air']>=air]
            for mode in (['Pin','Both'] if panel is z else ['Pin']):
                for policy in ('All','Joint cap'):
                    nearby.append(dict(contract=contract,air=air,mode=mode,policy=policy,
                                        **stats(panel.replay(pins,mode,BASE,policy))))
        for air in (3,4,4.25):
            for sep,slow in ((0,45),(4,45),(5,45),(8,45),(0,55),(0,60)):
                pins=[x for x in panel.baseline if x['air']>=air and x['sep']>=sep and x['slow']>=slow]
                for mode in (['Pin','Both'] if panel is z else ['Pin']):
                    for policy in ('All','Joint cap','Budget 32','Cap 5','Five and 32'):
                        for tag in ('Exit2','Exit2 through','Exit3','Exit2 plus entry1'):
                            audit=[]
                            rows=panel.replay(pins,mode,MODELS[tag],policy,audit=audit)
                            desc=dict(contract=contract,air=air,sep=sep,slow=slow,mode=mode,policy=policy,model=tag)
                            variants.append(dict(**desc,**stats(rows)))
                            if panel is z and tag=='Exit2':
                                dec.extend(dict(**desc,**r) for r in audit if r['day']==DEC)
                            if panel is z and tag=='Exit2' and not sep and (slow==45 or air==4):
                                # One missed entry at a time. Future trades are re-evaluated with the new position.
                                for trade in audit:
                                    sid=trade['id']
                                    testpins=[x for x in pins if x['id']!=sid]
                                    events=panel.ema
                                    try:
                                        panel.ema=[t for t in events if t[1]!=sid]
                                        day=panel.replay(testpins,mode,BASE,policy,only=trade['day'])[0]
                                    finally:
                                        panel.ema=events
                                    orig=next(r for r in rows if r['day']==trade['day'])
                                    traces.append(dict(air=air,slow=slow,mode=mode,policy=policy,omitted=sid,
                                        orig=orig['net'],change=day['net']-orig['net'],**day))
    for name,rows in [('nearby',nearby),('combinations',variants),('combos_dec03',dec),('miss_one',traces)]:
        write(out/(name+'.csv'),rows)
    # Record the whole bar on the entry and each subsequent bar to P604's target.
    i=next(x['i'] for x in z.baseline if x['id']=='P604')
    j=z.exit_at(i,9,BASE)[0]
    b=z.bars[i]
    write(out/'p604.csv',[dict(time=t.time,index=t.idx,open=t.o/4,high=t.h/4,low=t.l/4,close=t.c/4,
        high_vs_entry=t.h-b.c,low_vs_entry=t.l-b.c,close_vs_entry=t.c-b.c) for t in z.bars[i:j+1]])


def stability(z,u,out):
    # Local neighborhood of the air / trend example and unmodified controls.
    rows=[]
    logs=[]
    daily=[]
    for panel,contract in [(z,'MESZ26'),(u,'MESU26')]:
        for air,slow in product((3,3.5,3.75,4,4.25,4.5,4.75,5),(45,50,52.5,55,57.5,60,62.5,65)):
            pins=[x for x in panel.baseline if x['air']>=air and x['slow']>=slow]
            for mode in (['Pin','Both'] if panel is z else ['Pin']):
                for policy in ('All','Budget 32','Five and 32'):
                    for tag in ('Exit2','Exit2 through','Exit3','Exit2 plus entry1','Exit2 stop12'):
                        audit=[]
                        m=MODELS[tag]
                        s=panel.replay(pins,mode,m,policy,audit=audit)
                        desc=dict(contract=contract,air=air,slow=slow,mode=mode,policy=policy,model=tag)
                        rows.append(dict(**desc,**stats(s),
                            without_dec3=sum(x['net'] for x in s if x['day']!=DEC),
                            without_short_days=sum(x['net'] for x in s if x['day'] not in ('2026-11-26','2026-11-27')),
                            long_net=sum(x['pnl'] for x in audit if x['side']=='Long'),
                            short_net=sum(x['pnl'] for x in audit if x['side']=='Short')))
                        if (air,slow) in [(3,45),(4,45),(4.25,45),(4,55),(4,60)] and tag in ('Exit2','Exit2 through'):
                            daily.extend(dict(**desc,**x) for x in s)
                            logs.extend(dict(**desc,**x) for x in audit)
    write(out/'stability.csv',rows)
    write(out/'selected_days.csv',daily)
    write(out/'selected_trades.csv',logs)


def main(out):
    out.mkdir(parents=True,exist_ok=True)
    z=Panel(load(DATA/'MESZ26_7tick_displacement_bars.csv'),True)
    u=Panel(old_asks(),False)
    assert len(z.days)==30 and len(u.days)==32
    policy_study(z,u,out)
    grid(z,u,out)
    deeper(z,u,out)
    robustness(z,u,out)
    stability(z,u,out)


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--out',type=Path,default=Path('/tmp/dec-study'))
    main(parser.parse_args().out)
