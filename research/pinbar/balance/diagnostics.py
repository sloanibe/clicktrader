"""Post-selection checks. The older contract and local perturbations do not determine choice.json."""
from search import *
from collections import Counter
from random import Random

chosen=tuple(json.loads((D/'choice.json').read_text()).values())
assert chosen==('break10','12','sep10','3x32')
simple=('all','7','all','3x32')
variants={
    'Unrestricted first +7':('all','7','all','free'),
    'Unrestricted first +14':('all','14','all','free'),
    'Three trades, first +7':simple,
    'Three trades, first +12':('all','12','all','3x32'),
    'Breakout only':('break10','12','all','3x32'),
    'Separation only':('all','12','sep10','3x32'),
    'Proposed':chosen,
    'Same filters, first +7':('break10','7','sep10','3x32'),
    'Same filters, first +13':('break10','13','sep10','3x32'),
    'Either family first':('either','12','sep10','3x32'),
    'EMA recovery only':('break10','12','EMA','3x32'),
    'Pins in recovery only':('break10','12','pin','3x32'),
    'Two trades':('break10','12','sep10','2x32'),
    'Five trades':('break10','12','sep10','5x32'),
    'No recovery limit':('break10','12','sep10','free'),
    'Most goal days':('break10','7','pin_v2','5x32'),
    'Higher opening target':('break10','14','sep10','3x32'),
    'All winners run':('break10','runner','sep10','3x32'),
    'Protect after strong close':('break10','protect','sep10','3x32'),
    'Pace or efficient':('pace15_or_dir40','12','sep10','3x32'),
}
stress={**TESTS,'entry1_exit3':Costs(entry=1,exit=3),'entry1_through':Costs(entry=1,through=1),
        'entry2':Costs(entry=2),'stop12':Costs(stop=12),'stop13':Costs(stop=13),'stop15':Costs(stop=15),'stop16':Costs(stop=16)}

def make_detail(panel):
    p=Study(panel)
    features=[]
    for s in p.all:
        features.append(dict(day=s.day,id=s.sid,time=s.time,grade=s.grade,side='Long' if s.d>0 else 'Short',
             box100=s.box if not s.pin else '',separation=s.sep,pace6=s.sec,efficiency=s.eff,pb_ratio=s.ratio if not s.pin else '',
             grade_eligible=not s.pin and s.box>=10,recovery_eligible=s.sep>=10))
    write(D/(panel+'_features.csv'),features)
    print(panel,'signals, median 6 bars',len(p.all),median(s.sec for s in p.all))
    all_stats=[];all_trades=[];all_days=[]
    for name,c in variants.items():
        if panel=='U' and name not in ('Proposed','Three trades, first +7','Higher opening target','Most goal days'):continue
        for fill,m in stress.items():
            if fill not in TESTS and name!='Proposed':continue
            audit=[]
            a=p.run(c,m,audit=audit)
            if c==chosen and fill=='base':write(D/(panel+'_selected.csv'),audit)
            if panel=='Z' and fill=='base':
                if name=='Unrestricted first +7': assert stats(a)['net']==96
                if name=='Unrestricted first +14': assert stats(a)['net']==173
            first={r['day']:r['id'] for r in audit if r['n']==1}
            for day,row in zip(p.days,a):
                all_days.append(dict(name=name,fill=fill,day=day,first_id=first.get(day,''),
                    **dict(zip(['net','trades','first','low','stops'],map(int,row)))))
            all_trades.extend(dict(name=name,scenario=fill,**r) for r in audit)
            all_stats.append(dict(name=name,fill=fill,**dict(zip(NAMES,c)),**stats(a),
                first20=int(a[:20,0].sum()),remaining=int(a[20:,0].sum())))
    for rows,fn in [(all_stats,'benchmarks'),(all_days,'daily'),(all_trades,'trades')]:
        write(D/(panel+'_'+fn+'.csv'),rows)
    if panel=='U':return
    # Account for each available marker without relying on the live indicator's overlap policy.
    fills=[x for x in all_trades if x['name']=='Proposed' and x['scenario']=='base']
    byid={r['id']:r for r in fills}
    log=[]
    for day,events in p.ev.items():
        n=net=0
        until=-1
        for s in events:
            j=s.i
            if net>=7:reason='Goal reached'
            elif n>=3:reason='Entry limit'
            elif net< -16:reason='Risk limit'
            elif j<until:reason='In position'
            elif n==0 and s.pin:reason='EMA must open'
            elif n==0 and s.box<10:reason='Breakout below 10'
            elif n and s.sep<10:reason='EMA gap below 10'
            else:reason='Taken'
            assert (reason=='Taken')==(s.sid in byid)
            log.append(dict(day=day,id=s.sid,time=s.time,decision=reason,box100=s.box if not s.pin else '',sep=s.sep))
            if reason=='Taken':
                until,change,_=p.exit(s,'12' if not n else '7',net,Costs())
                n+=1;net+=change
                assert net==byid[s.sid]['net']
    write(D/'decisions.csv',log)
    a=p.run(chosen)
    # Local stability around the three key choices.
    for thresh in range(6,15):
        for s in p.all:
            if s.box>=thresh:s.pass_set.add('box'+str(thresh))
        for day,ev in p.ev.items():p.later[day,'gap'+str(thresh)]=[x for x in ev if x.sep>=thresh]
    nearby=[]
    for box,gap,t in product(range(6,15),range(6,15),range(7,18)):
        cfg=('box'+str(box),str(t),'gap'+str(gap),'3x32')
        nearby.append(dict(box=box,sep=gap,target=t,**stats(p.run(cfg)),
                           **{k:int(p.run(cfg,v)[:,0].sum()) for k,v in stress.items() if k in ['through','entry1','exit3','entry1_exit3']}))
    write(D/'nearby.csv',nearby)
    for fn,ix,settings in [('entry',0,OPEN),('exit',1,EXITS),('recovery',2,LATER)]:
        rr=[]
        for item in settings:
            c=list(chosen)
            c[ix]=item
            rr.append(dict(rule=item,**stats(p.run(c)),**{k:int(p.run(c,v)[:,0].sum()) for k,v in list(TESTS.items())[1:]}))
        write(D/(fn+'.csv'),rr)
    # Max pace and other hypotheses, exploratory only.
    tempo=[]
    for stage in ['first','later','both']:
        for lo,hi in [(0,1e6),(10,1e6),(15,1e6),(20,1e6),(25,1e6),(0,35),(0,45),(0,60),(0,90),(15,60)]:
            for s in p.all:
                if s.box>=10 and (stage=='later' or lo<=s.sec<=hi):s.pass_set.add('tempo')
                else:s.pass_set.discard('tempo')
            for day,ev in p.ev.items():
                p.later[day,'timed']=[x for x in ev if x.sep>=10 and (stage=='first' or lo<=x.sec<=hi)]
            tempo.append(dict(stage=stage,minimum=lo,maximum=hi if hi!=1e6 else '',**stats(p.run(('tempo','12','timed','3x32')))))
    write(D/'timing.csv',tempo)

    # Whole-day paired resampling, conditional on the fitted rules.
    rng=np.random.default_rng(1213)
    idx=rng.integers(0,30,(20000,30))
    pairs=[]
    for name,c in variants.items():
        comp=p.run(c); delta=a[:,0]-comp[:,0]
        bs=delta[idx].sum(axis=1)
        pairs.append(dict(versus=name,delta=int(delta.sum()),better=int((delta>0).sum()),worse=int((delta<0).sum()),
                          equal=int((delta==0).sum()),remove_best=int(delta.sum()-delta.max()),
                          low=float(np.quantile(bs,.025)),high=float(np.quantile(bs,.975))))
    write(D/'paired.csv',pairs)
    omissions=[]
    log=[]
    p.run(chosen,audit=log)
    for r in log:
        comp=p.run(chosen,omit=r['id'])
        k=p.days.index(r['day'])
        omissions.append(dict(id=r['id'],day=r['day'],original=a[k,0],replayed=comp[k,0],**stats(comp)))
    write(D/'missed.csv',omissions)
    # Stochastic fill stresses. Random assignment per eligible signal, re-evaluate the whole day after every change.
    mixed=[]
    rng=Random(1213)
    for rate in [0,.05,.1,.2]:
        for severity in [0,.15,.35]:
            sample=[]
            for k in range(1000):
                net=goals=trades=0
                for day,events in p.ev.items():
                    bal=0;j=-1;n=0
                    for s in events:
                        if n>=3 or bal>=7 or bal-16< -32:break
                        if s.i<j:continue
                        if (n==0 and (s.pin or s.box<10)) or (n and s.sep<10):continue
                        if rate and rng.random()<rate:continue
                        m=Costs(int(rng.random()<severity),2+int(rng.random()<severity),int(rng.random()<severity))
                        j,pnl,why=p.exit(s,'7' if n else '12',bal,m)
                        n+=1;bal+=pnl
                    net+=bal;goals+=int(bal>=7);trades+=n
                sample.append((net,goals,net-trades))
            data=np.array(sample)
            mixed.append(dict(drop_rate=rate,each_adverse_probability=severity,net05=np.quantile(data[:,0],.05),
                             median=median(data[:,0]),net95=np.quantile(data[:,0],.95),median_goals=median(data[:,1]),
                             median_after_fee=median(data[:,2]),negative_after_fee=np.mean(data[:,2]<0)))
    write(D/'mixed.csv',mixed)

def stability():
    a=np.load(HERE/'cache.npy')
    idx=np.arange(30)
    folds=[]
    for length in [5,1]:
        for k in range(0,30,length):
            test=idx[k:k+length]
            i=select(a,np.setdiff1d(idx,test))
            folds.append(dict(length=length,start=k+1,**dict(zip(NAMES,CANDIDATES[i])),
                             **stats(a[i,0,test,:]),fixed=int(a[CANDIDATES.index(simple),0,test,0].sum())))
    write(D/'omitted_folds.csv',folds)
    print('omitted',[(length,sum(r['net'] for r in folds if r['length']==length)) for length in (5,1)])
if __name__=='__main__':
    make_detail('Z')
    make_detail('U')
    stability()
