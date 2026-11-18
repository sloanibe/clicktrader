#!/usr/bin/env python3
"""Recent-weighted selective824 research. Today's bars cannot enter calibration."""
import argparse
import csv
import hashlib
import itertools
import json
import math
import subprocess
import tempfile
from collections import Counter
from dataclasses import asdict, dataclass
from datetime import date, timedelta
from pathlib import Path

import optimize_ema8_bounce as engine
import study_ema8_rsi as rsi
from optimize_ema8_signal_quality import wilson, rate_bootstrap
from run_first_trade_daily import session_audit

ROOT = Path(__file__).resolve().parents[1]


@dataclass(frozen=True)
class Leg:
    source: int
    gap: float = 11
    slow: float = 30
    fast: float = -90
    slow8: float = -90
    tail: float = 0
    body: float = 6
    confirmation: str = 'none'

    def complexity(self):
        return sum((self.gap>11,self.slow>30,self.fast>-90,self.slow8>-90,self.tail>0,self.body<6,self.confirmation!='none'))


def calibration_rows(rows, exclude_from):
    """Exclude the entire trade-date session, including the preceding evening."""
    cutoff=date.fromisoformat(exclude_from)
    return [r for r in rows if (r['time']+timedelta(hours=9)).date()<cutoff]


def csharp_signals(rows):
    source = (ROOT/'RangeBarEMA824SelectiveBounce.cs').read_text()
    production = source.split('// ENGINE_BEGIN',1)[1].split('// ENGINE_END',1)[0]
    harness = '''using System;using System.IO;using System.Globalization;
'''+production+'''
class Program {static void Main(string[] args){using(var output=new StreamWriter(args[1]))
foreach(string line in File.ReadLines(args[0])){var x=line.Split(',');var v=new double[24];
for(int j=0;j<24;j++)v[j]=Double.Parse(x[2+j],CultureInfo.InvariantCulture);
var f=new double[10];var s=new double[10];Array.Copy(v,4,f,0,10);Array.Copy(v,14,s,0,10);
int signal=RangeBarEMA824SelectiveBounceRules.Evaluate(f,s,.25,v[0],v[1],v[2],v[3],
Double.Parse(x[26],CultureInfo.InvariantCulture),Double.Parse(x[27],CultureInfo.InvariantCulture),
Double.Parse(x[28],CultureInfo.InvariantCulture),Double.Parse(x[29],CultureInfo.InvariantCulture),
DateTime.Parse(x[1],CultureInfo.InvariantCulture),645,1400,11,30);
output.WriteLine(x[0]+","+signal);}}}
'''
    def win(p):return subprocess.check_output(['wslpath','-w',str(p.resolve())],text=True).strip()
    with tempfile.TemporaryDirectory(prefix='selective824-research-',dir='/mnt/c/Windows/Temp') as folder:
        folder=Path(folder);inputs=folder/'Inputs.csv';outputs=folder/'Outputs.csv';code=folder/'Replay.cs';exe=folder/'Replay.exe'
        code.write_text(harness)
        with inputs.open('w',newline='') as f:
            writer=csv.writer(f)
            for i in range(9,len(rows)):
                r=rows[i]
                writer.writerow([i,r['stamp'],r['o'],r['l'],r['h'],r['c']]+[rows[i-j]['e8'] for j in range(10)]+
                    [rows[i-j]['e24'] for j in range(10)]+[rows[i-1]['l'],rows[i-2]['l'],rows[i-1]['h'],rows[i-2]['h']])
        subprocess.run(['/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/out:'+win(exe),win(code)],check=True)
        subprocess.run([str(exe),win(inputs),win(outputs)],check=True)
        return {int(i):int(signal) for i,signal in csv.reader(outputs.open()) if int(signal)}


def features(rows,groups,days,signals,partial=False):
    closes=[r['c'] for r in rows]
    series={n:rsi.wilder_rsi(closes,n) for n in (5,7,14,28)}
    events=[]
    for i,value in signals.items():
        r=rows[i];day=r['session']
        if day not in days:continue
        ids=groups[day]
        if i<ids[0]+9 or i<280:continue
        d=1 if value>0 else -1
        def angle(key):return d*math.degrees(math.atan2(r[key]-rows[i-3][key],.75))
        outcome=engine.evaluate_outcome(rows,i,d,ids[-1])
        # A partial session's final bar is only a data cutoff, not a market close.
        reason='PENDING_AT_EXPORT' if partial and outcome.reason=='SESSION_CLOSE' else outcome.reason
        e=dict(i=i,bar=r['bar'],time=r['stamp'],session=day,d=d,entry=r['c'],sources=abs(value),
            gap=abs(r['e8']-r['e24'])/.25,fast=angle('e8'),slow=angle('e24'),
            tail=(min(r['o'],r['c'])-r['l'])/.25 if d>0 else (r['h']-max(r['o'],r['c']))/.25,
            body=abs(r['c']-r['o'])/.25,win=reason=='TARGET',reason=reason,exit_time=rows[outcome.exit_index]['stamp'],
            ambiguous=outcome.ambiguous,close_ticks=outcome.ticks if reason=='SESSION_CLOSE' else None)
        for n,values in series.items():
            align=lambda j:values[j] if d>0 else 100-values[j]
            e['r'+str(n)]=align(i)
            e['delta'+str(n)+'_3']=align(i)-align(i-3)
            e['delta'+str(n)+'_5']=align(i)-align(i-5)
            e['mean'+str(n)]=sum(align(i-j) for j in range(3))/3
        events.append(e)
    return sorted(events,key=lambda e:e['i'])


def confirms(e,name):
    if name=='none':return True
    if name=='r28_recovery':return e['delta28_3']>1e-10 and e['r28']>e['mean28']+1e-10
    if name=='r5_recovery65':return e['delta5_5']>1e-10 and e['r5']<=65+1e-10
    if name=='r7_strong':return e['r7']>=60-1e-10 and e['r7']>e['mean7']+1e-10
    period,lo,momentum=name.split('_');period=period[1:]
    return e['r'+period]>=float(lo)-1e-10 and (momentum=='level' or e['delta'+period+'_3']>1e-10)


def accepts(e,p):
    if not e['sources']&p.source:return False
    if p.source==1 and (e['gap']<p.gap or e['slow']<p.slow8):return False
    if p.source==2 and e['slow']<p.slow:return False
    return e['fast']>=p.fast and e['tail']+1e-8>=p.tail and e['body']<=p.body+1e-8 and confirms(e,p.confirmation)


def library(source):
    base=Leg(source)
    confirmations=['none','r28_recovery','r5_recovery65','r7_strong']+[
        f'r{n}_{lo}_{mode}' for n in (7,14,28) for lo in (50,55,60) for mode in ('level','momentum')]
    # Limited, preregistered families: one geometry gate plus one RSI filter.
    geometry=[base]
    if source==1:
        geometry += [Leg(source,gap=g) for g in (13,15)]
        geometry += [Leg(source,slow8=s) for s in (0,15,30)]
    else:geometry += [Leg(source,slow=s) for s in (35,40,45)]
    geometry += [Leg(source,fast=f) for f in (0,15,30,40)]
    geometry += [Leg(source,tail=t) for t in (1,2,3)]
    geometry += [Leg(source,body=b) for b in (3,4,5)]
    # Only a few intuitive two-geometry combinations, rather than an unrestricted grid.
    geometry += [Leg(source,fast=f,tail=t) for f in (0,20) for t in (1,2)]
    return sorted({Leg(**{**asdict(g),'confirmation':c}) for g in geometry for c in confirmations},key=lambda p:json.dumps(asdict(p),sort_keys=True))


def masks(events,legs):
    return [sum(1<<i for i,e in enumerate(events) if accepts(e,p)) for p in legs]


def stats(events,mask,days,weight=3):
    selected=[e for i,e in enumerate(events) if (mask>>i)&1 and e['session'] in days]
    n=len(selected);wins=sum(e['win'] for e in selected)
    recent=set(days[-5:]);weights=[weight if e['session'] in recent else 1 for e in selected]
    weighted_n=sum(weights);weighted_w=sum(w for e,w in zip(selected,weights) if e['win'])
    counts=Counter(e['session'] for e in selected);win_counts=Counter(e['session'] for e in selected if e['win'])
    first={}
    for e in selected:first.setdefault(e['session'],e)
    low,high=wilson(wins,n)
    return dict(signals=n,wins=wins,failures=sum(e['reason'] in ('STOP','STOP_GAP','AMBIGUOUS_STOP_FIRST') for e in selected),
        session_close=sum(e['reason']=='SESSION_CLOSE' for e in selected),pending=sum(e['reason']=='PENDING_AT_EXPORT' for e in selected),
        success_rate=wins/n if n else 0,weighted_rate=weighted_w/weighted_n if weighted_n else 0,
        daily_weighted_rate=sum((weight if day in recent else 1)*win_counts[day]/counts[day] for day in days if counts[day]) /
            sum(weight if day in recent else 1 for day in days) if days else 0,
        active_days=len(counts),days=len(days),minimum_daily_signals=min((counts[day] for day in days),default=0),
        signals_per_day=n/len(days) if days else 0,first_signals=len(first),first_wins=sum(e['win'] for e in first.values()),
        first_rate=sum(e['win'] for e in first.values())/len(first) if first else 0,wilson_low=low,wilson_high=high)


def select_pair(events,days,legs8,legs24,m8,m24,weight=3):
    day_masks=[sum(1<<i for i,e in enumerate(events) if e['session']==day) for day in days]
    all_mask=sum(day_masks);recent_mask=sum(day_masks[-5:]);win_mask=sum(1<<i for i,e in enumerate(events) if e['win'])
    minimum=max(30,2*len(days));scored=[]
    for i,a in enumerate(m8):
        for j,b in enumerate(m24):
            mask=(a|b)&all_mask;n=mask.bit_count()
            if n<minimum or any(not (mask&dm) for dm in day_masks):continue
            wins=(mask&win_mask).bit_count();recent_n=(mask&recent_mask).bit_count();recent_w=(mask&recent_mask&win_mask).bit_count()
            rate=(wins+(weight-1)*recent_w)/(n+(weight-1)*recent_n)
            complexity=legs8[i].complexity()+legs24[j].complexity()
            scored.append((rate,wilson(wins,n)[0],-complexity,n,-i,-j))
    if not scored:raise ValueError('No candidate meets at-least-one-signal-every-day and minimum sample support')
    best=max(scored);return -best[4],-best[5],len(scored)


def daily_records(events,mask,days,profile):
    result=[]
    for day in days:
        selected=[e for i,e in enumerate(events) if mask>>i&1 and e['session']==day]
        result.append(dict(profile=profile,session=day,signals=len(selected),wins=sum(e['win'] for e in selected),
            success_rate=sum(e['win'] for e in selected)/len(selected) if selected else '',
            first_time=selected[0]['time'] if selected else '',first_reason=selected[0]['reason'] if selected else 'NO_SIGNAL'))
    return result


def calibrate(args):
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    raw=engine.read_data(args.dataset)
    # Physically remove today's entire trading session before features, RSI, labels, or scoring.
    rows=calibration_rows(raw,args.exclude_from)
    assert rows and max(r['time'].date().isoformat() for r in rows)<args.exclude_from
    protocol=json.loads((ROOT/'config/first_trade_daily_v1.json').read_text())
    groups,audit=session_audit(rows,protocol)
    days=[a['session'] for a in audit if a['eligible'] and a['session']<args.exclude_from]
    assert len(days)>=20
    signals=csharp_signals(rows);events=features(rows,groups,set(days),signals)
    assert all(e['session']<args.exclude_from and e['exit_time'][:10]<args.exclude_from for e in events)
    legs8,legs24=library(1),library(2);m8,m24=masks(events,legs8),masks(events,legs24)
    base8,base24=legs8.index(Leg(1)),legs24.index(Leg(2));baseline=m8[base8]|m24[base24]
    i,j,feasible=select_pair(events,days,legs8,legs24,m8,m24,args.recent_weight);selected=m8[i]|m24[j]
    lock=dict(version='selective824_recent_weighted_research_v1',exclude_from=args.exclude_from,
        calibration_last_timestamp=rows[-1]['stamp'],calibration_days=days,recent_days=days[-5:],recent_weight=args.recent_weight,
        objective='Weighted independent-signal +6-before-12 target percentage; require >=1 signal each clean historical day',
        minimum_support=max(30,2*len(days)),selected8=asdict(legs8[i]),selected24=asdict(legs24[j]),
        baseline8=asdict(Leg(1)),baseline24=asdict(Leg(2)),candidate_legs8=len(legs8),candidate_legs24=len(legs24),feasible_pairs=feasible,
        dataset=str(args.dataset),dataset_sha256=hashlib.sha256(args.dataset.read_bytes()).hexdigest(),
        pre_cutoff_sha256=hashlib.sha256(json.dumps([{k:str(v) for k,v in r.items()} for r in rows],sort_keys=True).encode()).hexdigest(),
        indicator_sha256=hashlib.sha256((ROOT/'RangeBarEMA824SelectiveBounce.cs').read_bytes()).hexdigest(),
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        rules_locked_before_opening_holdout_results=True)
    # Persist the selection before any post-cutoff result is calculated.
    (out/'selection_lock.json').write_text(json.dumps(lock,indent=2)+'\n')
    records=[];daily=[]
    periods={'all_prior_clean':days,'older_prior':days[:-5],'latest_five_clean':days[-5:]}
    for name,mask in [('current',baseline),('recalibrated',selected)]:
        for label,period in periods.items():records.append(dict(profile=name,period=label,**stats(events,mask,period,args.recent_weight)))
        daily+=daily_records(events,mask,days,name)
    wfmask=0;wfbases=0;wfchoices=[]
    # Re-select before each day; the chosen day's outcome cannot influence that day's thresholds.
    for k in range(12,len(days)):
        a,b,_=select_pair(events,days[:k],legs8,legs24,m8,m24,args.recent_weight)
        dm=sum(1<<z for z,e in enumerate(events) if e['session']==days[k])
        wfmask|=(m8[a]|m24[b])&dm;wfbases|=baseline&dm
        wfchoices.append(dict(session=days[k],trained_through=days[k-1],selected8=json.dumps(asdict(legs8[a])),selected24=json.dumps(asdict(legs24[b]))))
    for name,mask in [('current',wfbases),('rolling_recalibration',wfmask)]:
        records.append(dict(profile=name,period='rolling_prior_only',**stats(events,mask,days[12:],args.recent_weight)))
        daily+=daily_records(events,mask,days[12:],name+'_rolling')
    sensitivity=[]
    for weight in (1,2,3,5):
        a,b,_=select_pair(events,days,legs8,legs24,m8,m24,weight)
        sensitivity.append(dict(recent_weight=weight,selected8=json.dumps(asdict(legs8[a])),selected24=json.dumps(asdict(legs24[b])),
            **stats(events,m8[a]|m24[b],days,weight)))
    engine.write_csv(out/'summary.csv',records);engine.write_csv(out/'daily.csv',daily);engine.write_csv(out/'walkforward_choices.csv',wfchoices)
    engine.write_csv(out/'weight_sensitivity.csv',sensitivity);engine.write_csv(out/'session_audit.csv',audit)
    engine.write_csv(out/'prior_events.csv',[dict(**e,current=bool(baseline>>z&1),recalibrated=bool(selected>>z&1)) for z,e in enumerate(events)])
    chosen=[dict(session=e['session'],outcome=engine.Outcome(0,'TARGET' if e['win'] else e['reason'],0)) for z,e in enumerate(events) if selected>>z&1]
    base=[dict(session=e['session'],outcome=engine.Outcome(0,'TARGET' if e['win'] else e['reason'],0)) for z,e in enumerate(events) if baseline>>z&1]
    uncertainty=rate_bootstrap(base,chosen,days)
    (out/'bootstrap.json').write_text(json.dumps(uncertainty,indent=2)+'\n')
    print(json.dumps(lock,indent=2));print(json.dumps(records,indent=2))


def holdout(args):
    out=args.output;lock=json.loads((out/'selection_lock.json').read_text())
    assert hashlib.sha256(args.dataset.read_bytes()).hexdigest()==lock['dataset_sha256']
    rows=engine.read_data(args.dataset);groups,audit=engine.classify_sessions(rows)
    # Only the previously locked pair is evaluated. No alternative is chosen on today's outcomes.
    days=sorted({r['session'] for r in rows if r['time'].date().isoformat()>=lock['exclude_from'] and 405<=r['time'].hour*60+r['time'].minute<840})
    events=features(rows,groups,set(days),csharp_signals(rows),partial=True)
    result=[];trades=[]
    for profile,a,b in [('current',Leg(1),Leg(2)),('locked_recalibration',Leg(**lock['selected8']),Leg(**lock['selected24']))]:
        mask=sum(1<<i for i,e in enumerate(events) if accepts(e,a) or accepts(e,b))
        result.append(dict(profile=profile,period='post_lock_partial_day',**stats(events,mask,days,lock['recent_weight'])))
        trades += [dict(profile=profile,**e) for i,e in enumerate(events) if mask>>i&1]
    engine.write_csv(out/'holdout_summary.csv',result);engine.write_csv(out/'holdout_signals.csv',trades)
    print(json.dumps(result,indent=2))


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--dataset',type=Path,required=True)
    p.add_argument('--output',type=Path,default=ROOT/'analysis_output/selective824_recalibration_2026_11_12')
    p.add_argument('--exclude-from',default='2026-11-12');p.add_argument('--recent-weight',type=int,default=3)
    p.add_argument('--stage',choices=('calibrate','holdout'),default='calibrate')
    args=p.parse_args()
    if args.recent_weight<1:raise ValueError('Recent weight must be >=1')
    (calibrate if args.stage=='calibrate' else holdout)(args)


if __name__=='__main__':main()
