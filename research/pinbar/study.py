"""Offline MESZ26 pin-bar experiments. Standard library only. Prices internally in ticks."""
import argparse
import csv
import json
import math
import random
from collections import Counter, defaultdict
from datetime import datetime
from pathlib import Path
from typing import NamedTuple

DATA = Path('/mnt/c/rangebar_diagnostics/ema8_feedback')
HERE = Path(__file__).resolve().parent
EXAMPLES = (30364, 31577)


class Bar(NamedTuple):
    idx: int
    time: str
    ms: int
    o: int
    h: int
    l: int
    c: int
    fast: float
    slow: float


def load(path):
    bars = []
    with path.open(encoding='utf-8-sig') as f:
        for r in csv.DictReader(f):
            t = datetime.fromisoformat(r['Time'])
            prices = [4*float(r[k]) for k in ('Open', 'High', 'Low', 'Close')]
            assert all(v.is_integer() for v in prices)
            b = Bar(int(r['Index']), r['Time'], int((t-datetime(1970,1,1)).total_seconds()*1000+.5),
                    *map(int, prices), float(r['EMA8'])*4, float(r['EMA24'])*4)
            assert b.l <= min(b.c,b.o) <= max(b.o,b.c) <= b.h
            if bars:
                assert bars[-1].idx+1 == b.idx and bars[-1].ms <= b.ms
            bars.append(b)
    return bars


def regular(b):
    return '06:30' <= b.time[11:16] < '13:00'


def valid(b):
    return b.h-b.l == 7 and b.c in (b.h, b.l)


def features(bars, i):
    b, prev = bars[i], bars[i-1]
    d = 1 if b.c == b.h else -1
    tail_price = b.l if d == 1 else b.h
    def angle(diff):
        return math.degrees(math.atan(d*diff/3))
    def air(z):
        return d*((z.l if d == 1 else z.h)-z.fast)
    clear = 0
    for j in range(i-1,max(i-21,-1),-1):
        z = bars[j]
        if not valid(z) or not regular(z) or z.time[:10] != b.time[:10] or air(z) <= 0:
            break
        clear += 1
    p = bars[i-3]
    return dict(index=b.idx, time=b.time, day=b.time[:10], side='Long' if d==1 else 'Short',
                block='Open' if b.time[11:16]<'08:00' else 'Mid' if b.time[11:16]<'11:00' else 'Late',
                price=b.c/4, body=abs(b.o-b.c), tail=abs(b.o-tail_price),
                reach=d*(prev.o-tail_price), beyond=d*(b.c-prev.c),
                extreme=d*(b.c-(prev.h if d==1 else prev.l)),
                fast=angle(b.fast-p.fast), slow=angle(b.slow-p.slow),
                sep=d*(b.fast-b.slow), expansion=d*((b.fast-b.slow)-(prev.fast-prev.slow)),
                air=air(b), gap=d*(b.c-b.fast), clear=clear,
                impulse=d*(prev.c-bars[i-4].c), seconds=(b.ms-prev.ms)/1000)


def replay(bars, i, target=7, stop=14, opposite=True, slip=0, exit_cost=0):
    """Evaluate after close. An exit at the next bar's timestamp has no intrabar time precision."""
    b = bars[i]
    d = 1 if b.c==b.h else -1
    entry = b.c+d*slip
    last = b.idx
    best = 0
    for j in range(i+1, len(bars)):
        z = bars[j]
        if z.time[:10]!=b.time[:10] or not regular(z) or not valid(z):
            break
        last = z.idx
        hi = d*((z.h if d==1 else z.l)-entry)
        lo = d*((z.l if d==1 else z.h)-entry)
        best = max(best,hi)
        close = d*(z.c-entry)
        if lo <= -stop and hi >= target+exit_cost:
            return z.idx, 'Ambiguous', None
        if lo <= -stop:
            return z.idx, 'Stop', -stop-exit_cost
        if hi >= target+exit_cost:
            return z.idx, 'Target', target
        if opposite and best>0 and close>=exit_cost and d*(z.c-z.o)<0:
            return z.idx, 'Opposite', close-exit_cost
    return last, 'Unresolved', None


def collect(bars):
    rows = []
    anomalies = []
    last_bad = -100
    for i,b in enumerate(bars):
        if not regular(b):
            continue
        if not valid(b):
            anomalies.append(b)
            last_bad = i
            continue
        # 120 EMA updates leave less than 0.005 ticks of a 551-tick shock on EMA24 at alpha .08
        # after accounting for the initial 0.08 weight.
        if i<4 or i-last_bad <= 120 or bars[i-4].time[:10]!=b.time[:10] or not regular(bars[i-4]):
            continue
        x = features(bars,i)
        if x['sep']<=0 or min(x['fast'],x['slow'])<=0:
            continue
        end,status,ticks = replay(bars,i)
        z=bars[end-bars[0].idx]
        following=bars[i+1] if i+1<len(bars) else None
        usable=following and regular(following) and valid(following) and following.time[:10]==x['day']
        x.update(end=end,status=status,ticks=ticks,exit_time=z.time if ticks is not None else '',
                 next_ms=following.ms-b.ms if usable else None,
                 next_ticks=(1 if b.c==b.h else -1)*(following.c-b.c) if usable else None)
        rows.append(x)
    return rows,anomalies


# Predefined from the two examples. All comparisons use unrounded measurements.
DEFAULT = dict(tail=5, fast=60, slow=45, sep=0, air=0, gap=10, clear=2,
               reach=-2, extreme=1, expansion=-999, impulse=-999)


def matches(x, **changes):
    limits = DEFAULT | changes
    return all(x[k] >= v for k,v in limits.items())


def sequence(rows):
    until = -1
    for r in rows:
        if r['index']>=until:
            yield r
            until=r['end']


def avg(values):
    return round(sum(values)/len(values),3) if values else None


def stats(rows):
    taken=list(sequence(rows))
    done=[r for r in taken if r['ticks'] is not None]
    counts=Counter(x['status'] for x in taken)
    pnl=[x['ticks'] for x in done]
    nxt=[x['next_ticks'] for x in taken if x['next_ticks'] is not None]
    return dict(raw=len(rows), taken=len(taken),days=len({x['day'] for x in taken}),
                resolved=len(done),target=counts['Target'],stop=counts['Stop'],opposite=counts['Opposite'],
                unresolved=len(taken)-len(done),gross=sum(pnl),mean=avg(pnl),
                after1=avg([t-1 for t in pnl]),after2=avg([t-2 for t in pnl]),
                next_mean=avg(nxt),next_count=len(nxt))


def write(path,rows):
    with path.open('w', newline='') as f:
        w=csv.DictWriter(f,fieldnames=rows[0].keys())
        w.writeheader()
        for r in rows:
            w.writerow({k:round(v,5) if isinstance(v,float) else v for k,v in r.items()})


def variants():
    yield 'Reference', {}
    yield 'Exact open',dict(reach=0)
    yield 'No open test',dict(reach=-999)
    yield 'PB0 or PB1',dict(tail=6)
    yield 'Include PB3',dict(tail=4)
    yield 'Wider slopes',dict(fast=50,slow=35)
    yield 'Steeper slopes',dict(fast=70,slow=45)
    yield 'Expanding only',dict(expansion=0)
    yield 'More air',dict(air=3)
    yield 'Three prior clear',dict(clear=3)
    yield 'Wide search',dict(tail=4,fast=50,slow=35,reach=-999,clear=1,gap=8)
    yield 'Strict example',dict(fast=70,air=3,expansion=0)
    yield 'Shape only within rising/falling aligned EMAs',dict(fast=0,slow=0,air=-999,gap=-999,clear=0,reach=-999,extreme=-999)


def uncertainty(taken,days):
    # Resample sessions, preserving all within-day dependence.
    byday=defaultdict(list)
    for x in taken:
        if x['ticks'] is not None:
            byday[x['day']].append(x['ticks'])
    sums=[(sum(byday[d]),len(byday[d])) for d in days]
    rng=random.Random(9326)
    means=[]
    for _ in range(3000):
        sample=rng.choices(sums,k=len(days))
        n=sum(x[1] for x in sample)
        if n:
            means.append(sum(x[0] for x in sample)/n)
    means.sort()
    return [round(means[int(len(means)*q)],2) for q in (.025,.975)] if means else []


def annotate(bars, pins):
    # Reset at the session boundary and on loss of alignment. Count raw pins before filtering.
    by_index = {r['index']: r for r in pins}
    prior_side, date = 0, ''
    age = seen = 0
    for b in bars:
        side = int(b.fast > b.slow) - int(b.fast < b.slow)
        if not regular(b) or not valid(b):
            prior_side = 0
            continue
        if prior_side != side or b.time[:10] != date:
            age = seen = 0
        date, prior_side = b.time[:10], side
        age += 1
        if b.idx in by_index:
            seen += 1
            by_index[b.idx].update(age=age, order=seen)


def compare_pin_order(out, bars, pins):
    annotate(bars, pins)
    active = list(sequence(pins))
    days = sorted({x['day'] for x in active})
    ids = {x['index']: i for i,x in enumerate(pins, 1)}
    write(out / 'pin_order.csv', [dict(pin=ids[x['index']],time=x['time'],side=x['side'],
                                    bars_aligned=x['age'],pin_in_run=x['order']) for x in active])
    results = []
    groups = [('First',lambda x:x['order']==1),('Repeat',lambda x:x['order']>1),
              ('First 10 bars',lambda x:x['age']<=10),('After 10 bars',lambda x:x['age']>10)]
    for block in ('All','Open','Mid','Late'):
        for name,criterion in groups:
            for period,dates in [('All',days),('First20',days[:20]),('Last10',days[20:])]:
                group=[x for x in active if x['day'] in dates and criterion(x) and
                       (block=='All' or x['block']==block)]
                interval=uncertainty(group,dates)
                results.append(dict(window=block,subset=name,period=period,**stats(group),
                                    lo=interval[0] if interval else '',hi=interval[1] if interval else ''))
    write(out / 'continuation.csv', results)


def main(data,out):
    out.mkdir(parents=True,exist_ok=True)
    bars=load(data/'MESZ26_7tick_displacement_bars.csv')
    rows,bad=collect(bars)
    days=sorted({x['day'] for x in rows})
    assert len(days)==30 and days[20]=='2026-11-30'
    for x in rows:
        x['period']='First20' if x['day']<days[20] else 'Last10'
        x['reference']=matches(x)
        assert abs(x['gap']-x['air']-7)<1e-6
    periods=dict(All=rows,First20=[x for x in rows if x['period']=='First20'],
                 Last10=[x for x in rows if x['period']=='Last10'])
    results=[]
    for name,settings in variants():
        for period,pool in periods.items():
            group=[x for x in pool if matches(x,**settings)]
            results.append(dict(rule=name,period=period,**stats(group)))
    write(out/'variants.csv',results)
    base=[x for x in rows if x['reference']]
    assert set(EXAMPLES)<={x['index'] for x in base}
    selected=list(sequence(base))
    ids={x['index'] for x in selected}
    for n,x in enumerate(base,1):
        x.update(pin=n,accepted=x['index'] in ids)
    print(len(bars),sum(regular(b) for b in bars),len(rows),bad)
    print('reference',stats(base),uncertainty(selected,days))
    print('late',stats([x for x in selected if x['block']=='Late']))
    more(data,out,bars,periods,base,selected,days)


def more(data,out,bars,periods,base,selected,days):
    # Search a small family on the first block only. Avoid selecting on later outcomes.
    from itertools import product
    grid=[]
    for tail,fast,slow,gap,reach,clear in product((4,5,6),(50,60,70),(35,45,55),(8,10,12),(-2,0),(1,2)):
        kw=dict(tail=tail,fast=fast,slow=slow,gap=gap,reach=reach,clear=clear)
        summary=kw.copy()
        for period in ('First20','Last10'):
            subset=[x for x in periods[period] if x['tail']>=tail and x['fast']>=fast and
                    x['slow']>=slow and x['gap']>=gap and x['reach']>=reach and
                    x['clear']>=clear and x['extreme']>=1]
            s=stats(subset)
            summary.update({period+'_'+k:s[k] for k in ('resolved','days','target','stop','gross','mean','after1')})
        summary['eligible']=summary['First20_resolved']>=200 and summary['First20_days']>=15
        grid.append(summary)
    grid.sort(key=lambda r:(r['eligible'],r['First20_mean'] or 0,r['First20_resolved']),reverse=True)
    write(out/'grid.csv',grid)
    # Individual filters, always replacing exactly one limit on the reference.
    sweep=[]
    levels=dict(tail=[1,3,4,5,6,7],fast=[0,50,60,65,70,73,75],slow=[0,30,40,45,50,55,60,65],
                reach=[-999,-3,-2,-1,0,1,2], gap=[7,8,9,10,11,12,13,14,15],
                clear=[0,1,2,3,4,5],sep=[0,3,5,8,10,12],expansion=[-999,0,.5,1,1.5,2],
                extreme=[-999,0,1,2,3],impulse=[-999,10,15,18,20])
    for key,values in levels.items():
        # Drop the tested condition first. Thresholds are nested, not independent samples.
        pool=[x for x in periods['All'] if matches(x,**{key:-999})]
        for v in values:
            filt=[x for x in pool if x[key]>=v]
            for p in periods:
                sample=filt if p=='All' else [x for x in filt if x['period']==p]
                sweep.append(dict(feature=key,minimum=v,period=p,**stats(sample)))
    write(out/'sweep.csv',sweep)

    groups={'All':lambda x:True,'Short':lambda x:x['side']=='Short','Long':lambda x:x['side']=='Long',
            'Open':lambda x:x['block']=='Open','Mid':lambda x:x['block']=='Mid','Late':lambda x:x['block']=='Late',
            'Exact or beyond':lambda x:x['reach']>=0,'Short by 1 or 2':lambda x:x['reach']<0,
            'PB0':lambda x:x['body']==0,'PB1':lambda x:x['body']==1,'PB2':lambda x:x['body']==2,
            'Under 2s':lambda x:x['seconds']<2,'2 to under 10s':lambda x:2<=x['seconds']<10,
            '10s or longer':lambda x:x['seconds']>=10,
            'Late exact':lambda x:x['block']=='Late' and x['reach']>=0,
            'Late near':lambda x:x['block']=='Late' and x['reach']<0}
    strata=[]
    for name,fn in groups.items():
        for period in periods:
            sub=[x for x in selected if fn(x) and (period=='All' or x['period']==period)]
            dates=days if period=='All' else days[:20] if period=='First20' else days[20:]
            ci=uncertainty(sub,dates)
            strata.append(dict(group=name,period=period,**stats(sub),
                               lo=ci[0] if ci else None,hi=ci[1] if ci else None))
    write(out/'groups.csv',strata)
    daily=[]
    for day in days:
        for name in ('All','Open','Mid','Late'):
            sub=[x for x in selected if x['day']==day and groups[name](x)]
            daily.append(dict(day=day,group=name,**stats(sub)))
    write(out/'daily.csv',daily)

    # Use the same EMA momentum context without requiring the pin shape.
    controls=[]
    for key,pool in periods.items():
        for name,keep in [('PB0-2',lambda x:x['tail']>=5),('PB3-4',lambda x:3<=x['tail']<=4),
                          ('PB5-7',lambda x:x['tail']<3)]:
            subset=[x for x in pool if matches(x,tail=0,reach=-999) and keep(x)]
            controls.append(dict(period=key,shape=name,**stats(subset)))
    write(out/'context.csv',controls)
    checks=[]
    for tag,kw in [('Default',{}),('Entry one tick worse',dict(slip=1)),('Bracket only',dict(opposite=False)),
                   ('Five tick target',dict(target=5)),('Ten tick target',dict(target=10)),
                   ('Seven tick stop',dict(stop=7)),('Ten tick stop',dict(stop=10))]:
        replays=[]
        for x in base:
            end,status,ticks=replay(bars,x['index']-bars[0].idx,**kw)
            replays.append(dict(x,end=end,status=status,ticks=ticks))
        kept=list(sequence(replays))
        for group in ('All','Late','Noon'):
            checks.append(dict(scenario=tag,group=group,**stats([x for x in kept if (x['time'][11:16]>='12:00' if group=='Noon' else groups[group](x))])))
    write(out/'execution.csv',checks)

    # Measure marginal opportunities against actual exported V4 occupancy.
    # A position that exits at this close no longer blocks it. A fresh V4 entry has priority.
    times={b.time:b.idx for b in bars}  # final same-stamp bar is conservative for collision checks
    with (data/'Ema8FeedbackV4_MESZ26.csv').open(encoding='utf-8-sig') as f:
        occupied=[(int(r['BarIndex']),times[r['ExitTime']],r['QualityV4']) for r in csv.DictReader(f)
                  if r['ReplayV4'] in ('Stop','Opposite','Target')]
    assert occupied
    for x in base:
        x['v4_conflict']=any(start<x['end'] and x['index']<end for start,end,_ in occupied)
        x['r1_conflict']=any(start<x['end'] and x['index']<end and q=='R1' for start,end,q in occupied)
    # Retrospective overlap measure only. Never filter replay by future positions.
    overlap=[dict(window=key,selected=len(sub),conflict=sum(x['v4_conflict'] for x in sub),
                  r1_conflict=sum(x['r1_conflict'] for x in sub),
                  next_close_le_500ms=sum(x['next_ms'] is not None and x['next_ms']<=500 for x in sub))
             for key,sub in [('All',selected),('Before11',[x for x in selected if x['block']!='Late']),
                             ('Late',[x for x in selected if x['block']=='Late'])]]
    write(out/'overlap.csv',overlap)
    write(out/'reference.csv',base)
    write(out/'first.csv',[dict(group=name,**stats(list({x['day']:x for x in reversed(selected) if fn(x)}.values())[::-1]))
                           for name,fn in groups.items() if name in ('All','Late','Open','Mid')])
    # Export the wider set so future user examples can be checked even if the rule rejected them.
    write(out/'candidates.csv',[{k:v for k,v in x.items() if k not in ('pin','accepted','v4_conflict','r1_conflict')}
                                for x in periods['All']])
    # Restart flat at 11:00 for a separate afternoon-only study.
    late=[x for x in base if x['block']=='Late']
    def first_per_day(sample):
        first={}
        for x in sample:
            first.setdefault(x['day'],x)
        return list(first.values())
    def first_after_gap(sample,seconds):
        prev=None
        for x in sample:
            if not prev or x['day']!=prev['day'] or bars[x['index']-bars[0].idx].ms-bars[prev['index']-bars[0].idx].ms >= seconds*1000:
                yield x
            prev=x
    late_checks=[]
    late_seq=list(sequence(late))
    late_first=first_per_day(late)
    by_gross=Counter()
    for x in late_seq:
        by_gross[x['day']]+=x['ticks'] or 0
    busy=Counter(x['day'] for x in late_seq).most_common(2)
    busiest={pair[0] for pair in busy}
    for tag,sub in [('Start flat at 11',late),('First after 11',first_per_day(late)),
                    ('Ignore first signal each day',[x for x in late_seq if x not in late_first]),
                    ('Two minute gap',list(first_after_gap(late,120))),
                    ('Five minute gap',list(first_after_gap(late,300))),
                    ('Without two busiest dates',[x for x in late if x['day'] not in busiest]),
                    ('Without best date',[x for x in late if x['day']!=by_gross.most_common(1)[0][0]]),
                    ('First from 12',first_per_day([x for x in late if x['time'][11:16]>='12:00'])),
                    ('Late from 12',[x for x in late if x['time'][11:16]>='12:00']),
                    ('Late before 12',[x for x in late if x['time'][11:16]<'12:00'])]:
        for p in periods:
            sample=[x for x in sub if p=='All' or x['period']==p]
            late_checks.append(dict(scenario=tag,period=p,**stats(sample)))
    write(out/'afternoon.csv',late_checks)
    # Independent first signals, with each method starting flat. Do not infer discretionary decisions.
    with (data/'Ema8FeedbackV4_MESZ26.csv').open(encoding='utf-8-sig') as f:
        v4=sorted([r for r in csv.DictReader(f) if r['Source']=='AutoCandidate' and
                   r['QualityV4'] in ('A+','A','B')],key=lambda r:int(r['BarIndex']))
    first=[]
    for date in days:
        a=next((x for x in v4 if x['Time'][:10]==date),None)
        b=next(x for x in selected if x['day']==date)
        if a:
            i=int(a['BarIndex'])-bars[0].idx
            assert bars[i].time==a['Time'] and (bars[i].c==bars[i].h)==(a['Direction']=='Long')
            _,status,ticks=replay(bars,i)
        first.append(dict(day=date,ema_id=a['Id'] if a else '',ema_time=a['Time'] if a else '',
                          ema_status=status if a else '',ema_ticks=ticks if a else None,
                          pin=b['pin'],pin_time=b['time'],pin_status=b['status'],pin_ticks=b['ticks']))
    write(out/'first_pair.csv',first)
    print('first pairs',Counter((x['ema_status'],x['pin_status']) for x in first))
    print('busy',busy,'best',by_gross.most_common(3))
    for name in ('groups','execution','context','first','overlap'):
        print(name)
        for row in (out/(name+'.csv')).read_text().splitlines():
            if name!='groups' or ',All,' in row or row.startswith('Late,'):
                print(row)
    compare_pin_order(out,bars,base)
    chart=HERE/'review.html'
    if chart.exists():
        review=[]
        for x in base:
            i=x['index']-bars[0].idx
            history=[[b.time[11:],b.o,b.h,b.l,b.c,round(b.fast,3),round(b.slow,3)]
                     for b in bars[i-21:i+1]]
            review.append(dict(x,bars=history))
        html=chart.read_text().replace('__PINS__',json.dumps(review,separators=(',',':')))
        for idx in EXAMPLES:
            html=html.replace('__PIN'+str(idx)+'__',str(next(r['pin'] for r in base if r['index']==idx)))
        (out/'review.html').write_text(html)


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--data',type=Path,default=DATA)
    parser.add_argument('--out',type=Path,default=Path('/tmp/pin-study'))
    args=parser.parse_args()
    main(args.data,args.out)
