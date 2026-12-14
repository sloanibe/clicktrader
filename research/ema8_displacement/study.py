"""Offline replay, using the installed labeler's engine from the ClickTrader source tree."""
from pathlib import Path
import csv, tempfile, subprocess, sys, collections, math, random, statistics
HERE=Path(__file__).resolve().parent
DATA=Path('/mnt/c/rangebar_diagnostics/ema8_feedback')
OUT=Path(sys.argv[1]) if len(sys.argv)>1 else Path('/tmp/disp30/results')
OUT.mkdir(parents=True,exist_ok=True)
def extract():
    src=(HERE.parents[1]/'RangeBarEma8Labeler.cs').read_text()
    with tempfile.TemporaryDirectory() as folder:
        t=Path(folder)
        (t/'Engine.cs').write_text('using System;using System.Collections.Generic;using System.Globalization;using System.Text;namespace V3 {\n'+src[src.index('    internal enum Ema8LabelState'):])
        (t/'Program.cs').write_text((HERE/'Extract.cs').read_text())
        major=subprocess.check_output(['dotnet','--version'],text=True).split('.')[0]
        (t/'extract.csproj').write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0</TargetFramework><OutputType>Exe</OutputType><NoWarn>0649</NoWarn></PropertyGroup></Project>')
        subprocess.run(['dotnet','run','--',str(DATA/'MESZ26_7tick_displacement_bars.csv'),str((OUT/'raw.csv').resolve())],cwd=t,check=True)
if '--reuse' not in sys.argv:extract()
def save(filename, rows):
    with (OUT/filename).open('w',newline='') as f:
        w=csv.DictWriter(f,fieldnames=rows[0])
        w.writeheader()
        w.writerows(rows)
def read(p):
    with p.open(encoding='utf-8-sig') as f:return list(csv.DictReader(f))
def convert(s):
    if not s:return None
    try:return int(s)
    except ValueError:
        try:return float(s)
        except ValueError:return s
rows=[{k:convert(v) for k,v in x.items()} for x in read(OUT/'raw.csv')]
dates=sorted({r['time'][:10] for r in rows})
assert len(dates)==30
markers={int(x['BarIndex']):x for x in read(DATA/'Ema8Feedback_MESZ26.csv')}
def replay(r):
    return r['v3'] in ('A+','A','B')
for x in rows:
    m=markers.get(x['index'])
    x['day']=x['time'][:10]
    x['set']='early' if x['day']<='2026-11-27' else 'late'
    x['marker']=int(m['Id']) if m else None
    if replay(x):
        assert m and m['Time']==x['time'] and m['QualityV3']==x['v3']
        if m['ReplayV3']!='Overlap':
            assert m['ReplayV3']==x['exit'] and (not m['ExitTime'] or m['ExitTime']==x['end_time'])
    x['strong']=x['fast']>=40 and x['slow']>=45 and x['sep']>=8 and x['step8']>0 and x['step24']>0
    x['local']=x['box30']>=10
    x['base']=x['strong'] and x['local']
    x['wide']=x['sep']>=10
    x['D']=x['full_ticks']>=7
    x['second']=x['count']==2
    x['plus']=x['base'] and x['D'] and not x['second']
assert len([x for x in rows if replay(x)])==sum(m['ReplayV3'] in ('Target','Stop','Opposite','Unresolved','Ambiguous','Open') or (m['ReplayV3']=='Overlap' and m['QualityV3'] in ('A+','A','B')) for m in markers.values())
save('candidates.csv',rows)
def sequential(xs,first=False):
    until=-1
    last=''
    for x in xs:
        if x['index']<until or (first and last==x['day']):continue
        yield x
        until=x['end_index']
        last=x['day']
def stats(xs):
    n=len(xs)
    ys=[x['ticks'] for x in xs if x['ticks']!=None]
    return dict(signals=n,days=len({x['day'] for x in xs}),targets=ys.count(7),stops=ys.count(-14),
                unresolved=n-len(ys),target_pct=round(100*ys.count(7)/len(ys),2) if ys else None,
                gross=sum(ys),per_trade=round(statistics.mean(ys),3) if ys else None,
                net_1=sum(ys)-len(ys),net_2=sum(ys)-2*len(ys))
def select(xs,g):
    return [r for r in xs if g(r)]
both=lambda x:x['second'] or x['D']
policies={'V3':replay,'Two':lambda x:x['base'] and x['second'],'Distance':lambda x:x['base'] and x['D'],
          'Hybrid':lambda x:x['base'] and both(x),'All flips':lambda x:x['base'],
          'V3 plus':lambda x:replay(x) or x['plus'],
          'V3 plus 1':lambda x:replay(x) or (x['plus'] and x['count']==1),
          'V3 plus 3':lambda x:replay(x) or (x['plus'] and x['count']==3)}
splits={'all':rows,'early':select(rows,lambda x:x['set']=='early'),'late':select(rows,lambda x:x['set']=='late'),
        'Dec':select(rows,lambda x:x['day']>'2026-11-30'),'short':select(rows,lambda x:x['side']=='Short'),
        'long':select(rows,lambda x:x['side']=='Long'),'wide':select(rows,lambda x:x['wide'])}
summaries=[]; daily=[]
for period,xs in splits.items():
    for name,rule in policies.items():
        if period=='wide' and name.startswith('V3'):continue
        signals=select(xs,rule)
        for mode in ['each','first']:
            seq=list(sequential(signals,mode=='first'))
            summaries.append(dict(period=period,model=name,mode=mode,**stats(seq)))
            if period=='all':
                for d in dates:
                    rs=[x for x in seq if x['day']==d]
                    daily.append(dict(date=d,model=name,mode=mode,first_signal=rs[0]['time'] if rs else None,**stats(rs)))
save('strategies.csv',summaries)
save('daily.csv',daily)
groups=[]
for period,xs in splits.items():
    pool=select(xs,lambda x:x['base'])
    for n in [0,1,2,3]:
        for field,breaks in [('full_ticks',[0,4,7,10,13]),('close_ticks',[-100,3,5,7]),('swing_ticks',[0,8,11,14]),('gap_retraced',[0,.5,.75,1,1.25])]:
            for lo,hi in zip(breaks,breaks[1:]+[10000]):
                sub=[x for x in pool if (not n or x['count']==n) and x[field]!=None and lo<=x[field]<hi]
                if sub:groups.append(dict(period=period,bars=n,feature=field,low=lo,below=hi,**stats(sub)))
        for variant,pred in [('all',lambda x:True),('>=7',lambda x:x['D']),('<7',lambda x:not x['D'])]:
            sub=[x for x in pool if (not n or x['count']==n) and pred(x)]
            groups.append(dict(period=period,bars=n,feature=variant,low='',below='',**stats(sub)))
save('strata.csv',groups)
# Exploratory additions. Compare both sequence effects and isolated signal quality.
def extra1(x):return x['base'] and x['count']==1 and x['gap_retraced']!=None and x['gap_retraced']>=1.25
def extra3(x):return x['base'] and x['count']==3 and x['full_ticks']>=10
def extra(x):return extra1(x) or extra3(x)
def add(x):return replay(x) or extra(x)
more={'V3 + relative one':lambda x:replay(x) or extra1(x),'V3 + deep three':lambda x:replay(x) or extra3(x),
      'Selective':add,'Matched selective':lambda x:(x['base'] and x['second']) or extra(x),
      'Gap at least 100%':lambda x:x['base'] and (x['gap_retraced'] or 0)>=1,
      'V3 + gap100':lambda x:replay(x) or (x['base'] and (x['gap_retraced'] or 0)>=1 and x['count']==1),
      'Selective after first':add}
def sequence(xs,name,rule,first=False):
    if name!='Selective after first':return list(sequential(select(xs,rule),first))
    starts={r['day']:r['index'] for r in sequential(select(xs,replay),True)}
    return list(sequential([r for r in xs if rule(r) and r['index']>=starts.get(r['day'],math.inf)],first))
for period,xs in splits.items():
    for name,rule in more.items():
        if period=='wide' and name!='Matched selective':continue
        for mode in ['each','first']:
            seq=sequence(xs,name,rule,mode=='first')
            summaries.append(dict(period=period,model=name,mode=mode,**stats(seq)))
            if period=='all':
                for d in dates:
                    rs=[x for x in seq if x['day']==d]
                    daily.append(dict(date=d,model=name,mode=mode,first_signal=rs[0]['time'] if rs else None,**stats(rs)))
save('strategies.csv',summaries)
save('daily.csv',daily)
def subsets(xs):
    return {'one, below 125%':select(xs,lambda x:x['base'] and x['count']==1 and not extra1(x)),
            'one, 125%+':select(xs,extra1),'three, 10t+':select(xs,extra3),
            'three, below 10t':select(xs,lambda x:x['base'] and x['count']==3 and not extra3(x)),
            'two, 10t+':select(xs,lambda x:x['base'] and x['second'] and x['full_ticks']>=10),
            'two, below 10t':select(xs,lambda x:x['base'] and x['second'] and x['full_ticks']<10),
            'all additions':select(xs,extra)}
detail=[]
for period,xs in splits.items():
    for grade in ('A+','A','B'):
        for bucket in ('all','<10','10+'):
            group=[r for r in xs if r['v3']==grade and (bucket=='all' or (bucket=='<10')==(r['full_ticks']<10))]
            detail.append(dict(period=period,group=grade+' '+bucket,**stats(group)))
    for group,sub in subsets(xs).items():
        detail.append(dict(period=period,group=group,**stats(sub)))
save('grades.csv',detail)
# Resample entire mornings to retain correlations and entry lockouts.
def bootstrap(group1,group2,field):
    rng=random.Random(603)
    def pairs(xs):
        return [(sum(r[field] for r in xs if r['day']==d and r[field]!=None),sum(1 for r in xs if r['day']==d and r[field]!=None)) for d in dates]
    a,b=pairs(group1),pairs(group2)
    def calc(group,days):
        n=sum(group[i][1] for i in days)
        return sum(group[i][0] for i in days)/n if n else None
    ds=[]
    for _ in range(5000):
        samp=rng.choices(range(len(dates)),k=len(dates))
        p,q=calc(a,samp),calc(b,samp)
        if p!=None and q!=None:ds.append(p-q)
    ds.sort()
    return [round(num,4) for num in (calc(a,range(30))-calc(b,range(30)),ds[len(ds)//40],ds[-len(ds)//40])]
comparisons=[]
def compare(name,a,b,field='hit'):
    point,lo,hi=bootstrap(a,b,field)
    comparisons.append(dict(comparison=name,unit=field,difference=point,low=lo,high=hi))
for r in rows:r['hit']=int(r['exit']=='Target') if r['ticks']!=None else None
sub=list(subsets(rows).values())
compare('One 125%+ vs other one',sub[1],sub[0])
compare('Two 10+ vs smaller two',sub[4],sub[5])
compare('Three 10+ vs all two',sub[2],sub[4]+sub[5])
for name in ['V3 plus','Selective','V3 + deep three']:
    seq=sequence(rows,name,(policies|more)[name],True)
    compare(name+' first vs V3 first',seq,sequence(rows,'V3',replay,True))
save('uncertainty.csv',comparisons)
# Which first attempts actually changed?
changed=[]
for name in ['V3 plus','Selective','V3 + deep three']:
    for old,new in zip(sequence(rows,'V3',replay,True),sequence(rows,name,(policies|more)[name],True),strict=True):
        assert old['day']==new['day']
        if old['index']!=new['index']:
            changed.append(dict(model=name,date=old['day'],original=old['marker'],original_result=old['exit'],new_time=new['time'],bars=new['count'],displacement=new['full_ticks'],new_result=new['exit']))
save('changed_first.csv',changed)
# Gradients in ability to predict the target, out of time, including overlapping signals.
# All models share direction-normalized EMA context. L2 penalty shrinks small cells.
def logistic(train,test,features):
    X=[features(r) for r in train+test]
    means=list(map(statistics.mean,zip(*X[:len(train)])))
    sd=[statistics.pstdev(z) or 1 for z in zip(*X[:len(train)])]
    X=[[1]+[(v-m)/s for v,m,s in zip(z,means,sd)] for z in X]
    y=[r['hit'] for r in train]
    w=[0.0]*len(X[0])
    def pred(x):return 1/(1+math.exp(-sum(u*v for u,v in zip(x,w))))
    for step in range(180):
        gradient=[0]+[10*z for z in w[1:]]
        for x,label in zip(X,y):
            error=pred(x)-label
            for k,val in enumerate(x):gradient[k]+=error*val
        w=[coef-.65*g/len(train) for coef,g in zip(w,gradient)]
    return [pred(x) for x in X[len(train):]]
context=lambda x:[x['fast'],x['slow'],x['sep'],x['step8'],x['compression'],x['side']=='Short']
count=lambda x:[x['count']==2,x['count']==3]
dist=lambda x:[x['full_ticks'],x['close_ticks'],x['swing_ticks'],x['gap_retraced']]
score=[]
for signal in ('all','short'):
    data=[r for r in splits[signal] if r['base'] and r['hit']!=None and r['gap_retraced']!=None]
    train=select(data,lambda r:r['set']=='early')
    test=select(data,lambda r:r['set']=='late')
    for label,add_count,add_dist in [('EMA',False,False),('EMA + count',True,False),('EMA + displacement',False,True),('EMA + both',True,True)]:
        def features(x):return context(x)+(count(x) if add_count else [])+(dist(x) if add_dist else [])
        probs=logistic(train,test,features)
        brier=statistics.mean((r['hit']-p)**2 for r,p in zip(test,probs))
        score.append(dict(side=signal,model=label,train=len(train),test=len(test),brier=round(brier,6)))
save('prediction.csv',score)
def risk(xs):
    return {x['index']:x for x in xs}
old=risk(sequential(select(rows,replay)))
new=risk(sequential(select(rows,add)))
def mark(r):
    if extra1(r):return 'R1'
    if extra3(r):return 'R3'
    if replay(r):return r['v3']
    return ''
for x in rows:
    x['watch']=mark(x)
    x['original_in_sequence']=x['index'] in old
    x['hybrid_in_sequence']=x['index'] in new
save('candidates.csv',rows)
save('review.csv',[r for r in rows if extra(r)])
print('Added',stats([new[k] for k in new.keys()-old.keys()]),'displaced',stats([old[k] for k in old.keys()-new.keys()]))
print('short',[(r['watch'],r['time']) for r in rows if r['index'] in [104794,104931,104935]])
# Package offline review data. Leave the production CSV, grading and marker IDs alone.
import json
chart={int(z['Index']):[round(float(z[k]),4) for k in ['Open','High','Low','Close','EMA8','EMA24']] for z in read(DATA/'MESZ26_7tick_displacement_bars.csv')}
assert len(chart)==142114 and sum(r['original_in_sequence'] for r in rows)==524
assert all(x['count']==2 for x in old.values())
assert all(r['time'][:10]==r['day'] for r in rows)
assert all(r['v3']==markers[r['index']]['QualityV3'] for r in rows if replay(r))
items=[]
examples=[104931,104935,104794]
for r in rows:
    i=r['index']
    if not (r['base'] or replay(r)):continue
    data={k:r[k] for k in 'index marker v3 time side entry count close_ticks full_ticks gap_retraced fast slow sep step8 box30 box50 exit ticks elapsed_ms end_index base'.split()}
    data['bars']=[chart[j] for j in range(i-18,i+1)]
    items.append(data)
assert set(examples)<=set(z['index'] for z in items)
template=(HERE/'report.html').read_text()
(OUT/'index.html').write_text(template.replace('/*DATA*/',json.dumps(items,separators=(',',':'))))
