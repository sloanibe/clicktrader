"""Compare timed extensions with arbitrary, equally frequent extensions."""
from math import comb
from timing import *
from collections import defaultdict

def chance(values,n,gain):
    # Count every choice of n sessions once (no resampling).
    ways=Counter({(0,0):1})
    for val in values:
        ways.update({(count+1,total+int(val)):num for (count,total),num in ways.items() if count<n})
    den=comb(len(values),n)
    assert sum(num for (count,t),num in ways.items() if count==n)==den
    return sum(num for (count,t),num in ways.items() if count==n and t>=gain)/den

def check(panel):
    sim,cases,a=test(panel)
    baseline=a[0,0,:,0]
    full=a[cases.index(Rule('fixed','none',14,14)),0,:,0]
    active=a[0,0,:,1]>0
    diffs=(full-baseline)[active]
    dates=np.array(sim.days)[active]
    first=[sim.p.first[d,'break10'] for d in dates]
    table=[]
    for cutoff in [50,75,90,100,110,125,150,200]:
        for s in sim.p.all:
            s.factors['threshold']=s.fields['ms6']*100<cutoff*s.fields['ms5']
        table.append(('last_'+str(cutoff)+'pct',Rule('at_entry','threshold',12,14),
                      np.array([sim.run(Rule('at_entry','threshold',12,14),m) for m in COSTS.values()])))
    for r in cases:
        if r.stage=='at_entry' and {r.yes,r.no}=={12,14}:
            table.append((r.name(),r,a[cases.index(r)]))
    rows=[]
    for name,r,arr in table:
        if r.factor=='threshold':
            cutoff=int(name[5:-3])
            for s in first:s.factors['threshold']=s.fields['ms6']*100<cutoff*s.fields['ms5']
        take=np.array([s.fields['usable'] and (r.yes if s.factors[r.factor] else r.no)==14 for s in first])
        assert np.array_equal(arr[0,active,0]-baseline[active],take*diffs)
        k=int(take.sum());gain=int(diffs[take].sum())
        row=dict(name=name,extended=k,**stats(arr[0]),gain=gain,expected=k*float(diffs.mean()),
                 fraction_at_least=chance(diffs,k,gain),**{key:int(arr[i,:,0].sum()) for i,key in enumerate(COSTS) if i})
        rows.append(row)
        if name.startswith('last_') or name in ['at_entry / three_slowing / 14:12','at_entry / trigger_fast / 12:14']:
            print(name,*(round(row[t],3) for t in 'extended net one gain expected fraction_at_least through entry1 exit3 both'.split()))
    write(OUT/(panel+'_allocation.csv'),rows)
    groups=[]
    for label,group in [('first',first),('other',[s for s in sim.p.all if s.fields['eligible_first'] and s not in first])]:
        for factor in ('trigger_fast','faster_than_last','three_slowing'):
            for flag in (True,False):
                g=[s for s in group if s.fields['usable'] and s.factors[factor]==flag]
                for t in ('12','14'):
                    x=[sim.p.exit(s,t,0,Costs()) for s in g]
                    outcomes=Counter(v[2] for v in x)
                    n=len(g)
                    net=sum(v[1] for v in x)
                    row=dict(group=label,factor=factor,flag=flag,target=t,count=n,targets=outcomes['target'],
                             stops=outcomes['stop'],flips=outcomes['opposite'],net=net,avg=net/n if n else None)
                    groups.append(row)
                    if factor!='three_slowing':print(*list(row.values())[:-1])
    write(OUT/(panel+'_groups.csv'),groups)
    # Repeat 5-day selection using only past days. All choices were devised on known data.
    folds=[]
    for first_day in range(10,len(sim.days),5):
        for kind in ['all','fixed','adaptive','timing_only']:
            options=[i for i,r in enumerate(cases) if kind=='all' or r.stage=='baseline' or (kind=='fixed' and r.stage=='fixed') or (kind in ('adaptive','timing_only') and r.stage!='fixed' and (kind=='adaptive' or r.factor not in ('favorable','plus_four','positive_clean','two_positive')))]
            def score(i):
                x=a[i,:,:first_day]
                return (x[0,:,1].sum()>0 and (x[0,:,1]>0).sum()>=0.9*first_day,
                        (x[0,:,0].sum()),-i)
            sel=max(options,key=score)
            sl=slice(first_day,first_day+5)
            folds.append(dict(start=sim.days[first_day],end=sim.days[sl][-1],kind=kind,choice=cases[sel].name(),
                              held_net=a[sel,0,sl,0].sum(),base_net=baseline[sl].sum()))
    write(OUT/(panel+'_folds.csv'),folds)
    print([(x['kind'],x['choice'],x['held_net'],x['base_net']) for x in folds if x['kind']=='timing_only'])
if __name__=='__main__':
    for panel in 'ZU':check(panel)
