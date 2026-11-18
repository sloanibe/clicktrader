#!/usr/bin/env python3
"""Current RangeEMA24Bounce entry-quality research, without P&L optimization.

Reconstructs the current C# engine; the old diagnostic Ema24Bounce flag is not
the baseline. Uses only EMA8/EMA24, independent signals and +6/-12 tick labels.
"""
import argparse
import csv
import hashlib
import itertools
import json
import math
import subprocess
import tempfile
from dataclasses import asdict, dataclass, replace
from pathlib import Path

import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score, rate_bootstrap


@dataclass(frozen=True)
class Rule24:
    gap: object = 'dynamic'       # original: 2 ticks if current fast >=20°, else 3
    gap_mode: str = 'average'     # original: mean absolute gap over five bars
    fast_min: float = 18
    slow_min: float = 20
    near: float = 1
    penetration_max: float = 6    # neutral on a six-tick bar closing past EMA24
    tail_min: float = 0           # ticks
    current8_min: float = -999
    current24_min: float = -999
    pattern: str = 'any'
    ordered_bars: int = 0         # 0 disables persistent-order requirement
    efficiency: float = 0
    fast_window: int = 7
    slow_window: int = 5
    allow_doji: bool = False
    body_max: float = 6           # ticks


def angle(values, i):
    return math.degrees(math.atan2(values[i]-values[i-3],3*engine.TICK))


def make_features(rows,groups,days):
    fast=[r['e8'] for r in rows];slow=[r['e24'] for r in rows]
    s8=[0.0]*len(rows);s24=[0.0]*len(rows)
    for i in range(3,len(rows)):
        s8[i]=angle(fast,i);s24[i]=angle(slow,i)
    fs=[]
    for day in days:
        ids=groups[day];first,last=ids[0],ids[-1]
        for i in ids:
            r=rows[i];minute=r['time'].hour*60+r['time'].minute
            if not (390<=minute<840 and i>=first+9 and i<last and abs(r['range']-6)<1e-5):continue
            d=1 if fast[i]>slow[i] else -1 if fast[i]<slow[i] else 0
            if not d or d*(r['c']-slow[i])<=0 or d*(r['c']-r['o'])<0:continue
            penetration=(slow[i]-r['l'])/.25 if d>0 else (r['h']-slow[i])/.25
            if penetration < -2:continue  # broad two-tick near-touch universe
            colors=[d*(rows[i-j]['c']-rows[i-j]['o']) for j in range(1,9)]
            counter=0
            for c in colors:
                if c>=0:break
                counter+=1
            trend_before=0
            for c in colors[counter:]:
                if c<=0:break
                trend_before+=1
            tail=(min(r['o'],r['c'])-r['l'])/.25 if d>0 else (r['h']-max(r['o'],r['c']))/.25
            path=sum(abs(rows[j]['c']-rows[j-1]['c']) for j in range(i-7,i+1))
            f=dict(i=i,bar=r['bar'],time=r['stamp'],minute=minute,session=day,d=d,entry=r['c'],
                pen=penetration,current_gap=abs(fast[i]-slow[i])/.25,
                average_gap=sum(abs(fast[i-j]-slow[i-j])/.25 for j in range(5))/5,
                current8=d*s8[i],current24=d*s24[i],
                tail=tail,body=d*(r['c']-r['o'])/.25,
                ordered=sum(d*(fast[i-j]-slow[i-j])>0 for j in range(5)),
                strict=all(c<0 for c in colors[:2]) and all(c>0 for c in colors[2:4]),
                counter=counter,trend_before=trend_before,mixed=sum(c<0 for c in colors[:3]),
                efficiency=d*(r['c']-rows[i-8]['c'])/path if path else 0,
                outcome=engine.evaluate_outcome(rows,i,d,last))
            for window in (1,3,7):f['best8_'+str(window)]=max(d*s8[i-j] for j in range(window))
            for window in (3,5,7):f['slow_'+str(window)]=sum(d*s24[i-j] for j in range(window))/window
            fs.append(f)
    return fs


def matches(f,p):
    if not p.allow_doji and f['body']<=0:return False
    if f['body']>p.body_max or f['tail']<p.tail_min:return False
    if f['best8_'+str(p.fast_window)]<p.fast_min or f['slow_'+str(p.slow_window)]<p.slow_min:return False
    gap_min=(2 if f['current8']>=20 else 3) if p.gap=='dynamic' else p.gap
    gap=f['average_gap'] if p.gap_mode=='average' else f['current_gap']
    if gap<gap_min or not (-p.near<=f['pen']<=p.penetration_max):return False
    if f['current8']<p.current8_min or f['current24']<p.current24_min:return False
    if f['ordered']<p.ordered_bars:return False
    if p.efficiency>0 and f['efficiency']<p.efficiency:return False
    if p.pattern=='strict' and not f['strict']:return False
    if p.pattern=='oneplus' and not (1<=f['counter']<=4 and f['trend_before']>=1):return False
    if p.pattern=='mixed3' and f['mixed']<1:return False
    return True


def complexity(p):
    return sum((p.tail_min>0,p.current8_min>-999,p.current24_min>-999,
                p.pattern!='any',p.ordered_bars>0,p.efficiency>0,p.fast_window!=7,
                p.slow_window!=5,p.allow_doji,p.body_max<6))


def rank(items,minimum,evidence=False):
    valid=[(p,s) for p,s in items if s['signals']>=minimum and s['active_days']>=8]
    return sorted(valid,key=lambda x:((x[1]['wilson_low'] if evidence else x[1]['success_rate']),
                                     x[1]['wilson_low'],-complexity(x[0])),reverse=True)


def scan(fs,days,rules):
    return [(p,score([f for f in fs if matches(f,p)],days)) for p in rules]


def choose_seeds(items):
    seeds=[]
    for minimum,evidence in ((60,False),(120,False),(240,False),(60,True)):
        seen=set()
        for p,s in rank(items,minimum,evidence):
            signature=(p.gap,p.gap_mode,p.penetration_max,p.near)
            if signature in seen:continue
            seen.add(signature)
            if p not in seeds:seeds.append(p)
            if len(seen)==2:break
    return seeds[:6]


def verify_csharp(rows,fs,source):
    """Compare Python baseline with the actual extracted C# rule engine."""
    csc=Path('/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
    if not csc.exists():raise RuntimeError('C# verification requires the WSL .NET Framework compiler')
    production=source.read_text().split('// ENGINE_BEGIN',1)[1].split('// ENGINE_END',1)[0]
    harness='''using System;
using System.IO;
using System.Globalization;
'''+production+'''
class Program {
 static void Main(string[] args) {
  using (var output=new StreamWriter(args[1])) {
   foreach(string line in File.ReadLines(args[0])) {
    string[] x=line.Split(','); double[] fast=new double[10],slow=new double[10];
    for(int j=0;j<10;j++) {fast[j]=Double.Parse(x[5+j],CultureInfo.InvariantCulture);
                          slow[j]=Double.Parse(x[15+j],CultureInfo.InvariantCulture);}
    int d=Range24BounceRules.Evaluate(fast,slow,.25,
       Double.Parse(x[1],CultureInfo.InvariantCulture),Double.Parse(x[2],CultureInfo.InvariantCulture),
       Double.Parse(x[3],CultureInfo.InvariantCulture),Double.Parse(x[4],CultureInfo.InvariantCulture));
    output.WriteLine(x[0]+","+d.ToString());
   }
  }
 }
}
'''
    def win(p):return subprocess.check_output(['wslpath','-w',str(p.resolve())],text=True).strip()
    with tempfile.TemporaryDirectory(prefix='ema24-quality-',dir='/mnt/c/Windows/Temp') as folder:
        folder=Path(folder);code=folder/'Parity.cs';exe=folder/'Parity.exe'
        inputs=folder/'Inputs.csv';outputs=folder/'Outputs.csv';code.write_text(harness)
        with inputs.open('w',newline='') as f:
            w=csv.writer(f)
            for x in fs:
                i=x['i'];r=rows[i]
                w.writerow([x['bar'],r['o'],r['l'],r['h'],r['c']]+
                           [rows[i-j]['e8'] for j in range(10)]+[rows[i-j]['e24'] for j in range(10)])
        subprocess.run([str(csc),'/nologo','/out:'+win(exe),win(code)],check=True)
        subprocess.run([str(exe),win(inputs),win(outputs)],check=True)
        compiled={int(line.split(',')[0]):int(line.split(',')[1]) for line in outputs.read_text().splitlines()}
    mismatch=[];expected=0
    for f in fs:
        python=f['d'] if matches(f,Rule24()) else 0
        expected+=python!=0
        if python!=compiled[f['bar']]:mismatch.append(f['bar'])
    if mismatch:raise AssertionError('C# baseline mismatches: '+str(mismatch[:10]))
    return dict(checked=len(fs),baseline_signals=expected,mismatches=0,
                scope='Broad candidate universe, a mathematical superset of current baseline; exported rounded EMA inputs.')


def run(args):
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    parent=json.loads((args.experiment/'manifest.json').read_text())
    dataset=Path(parent['dataset'])
    assert hashlib.sha256(dataset.read_bytes()).hexdigest()==parent['sha256']
    rows=engine.read_data(dataset);groups,audit=engine.classify_sessions(rows)
    days=parent['eligible_sessions'];parts=parent['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    fs=make_features(rows,groups,days)
    source=Path(__file__).resolve().parents[1]/'RangeEMA24Bounce.cs'
    parity=verify_csharp(rows,fs,source) if args.verify_csharp else dict(status='not_run')
    print('Current-source C# parity:',parity,flush=True)
    train=[f for f in fs if f['session'] in parts['development']]
    core=[Rule24(gap,mode,fast,slow,near,pen) for gap,mode,fast,slow,near,pen in
          itertools.product(('dynamic',1.5,2,3,4.5,6,9),('average','current'),
                            (0,18,30,39,50),(10,20,30,39),(0,.5,1,2),(2,3,4.5,6))]
    print('Full-day candidates',len(fs),'core rules',len(core),flush=True)
    coarse=scan(train,parts['development'],core)
    refinements=set()
    for p in choose_seeds(coarse):
        for tail,c8,c24,pattern,order in itertools.product(
                (0,1,2,3),(-999,0,20,39),(-999,0,20),('any','mixed3','oneplus','strict'),(0,5)):
            refinements.add(replace(p,tail_min=tail,current8_min=c8,current24_min=c24,
                                    pattern=pattern,ordered_bars=order))
    refinements=sorted(refinements,key=lambda p:json.dumps(asdict(p),sort_keys=True))
    fine=scan(train,parts['development'],refinements)
    contexts=set()
    for p in choose_seeds(coarse+fine):
        for fast_window,slow_window,efficiency,doji,body in itertools.product(
                (1,3,7),(3,5,7),(0,.2,.4),(False,True),(6,4,2)):
            contexts.add(replace(p,fast_window=fast_window,slow_window=slow_window,
                                 efficiency=efficiency,allow_doji=doji,body_max=body))
    contexts=sorted(contexts,key=lambda p:json.dumps(asdict(p),sort_keys=True))
    context_scores=scan(train,parts['development'],contexts)
    combined=coarse+fine+context_scores
    print('Refinements',len(fine),'context rules',len(context_scores),flush=True)
    names={'baseline':Rule24()}
    for name,minimum,evidence in (('selective',60,False),('moderate',120,False),
                                  ('broad',240,False),('evidence_weighted',60,True)):
        valid=rank(combined,minimum,evidence)
        if valid:names[name]=valid[0][0]
    val=[f for f in fs if f['session'] in parts['validation']]
    val_stats={n:score([f for f in val if matches(f,p)],parts['validation']) for n,p in names.items()}
    viable=[n for n in names if val_stats[n]['signals']>=20 and val_stats[n]['active_days']>=3]
    selected=max(viable,key=lambda n:(val_stats[n]['success_rate'],val_stats[n]['wilson_low'],-complexity(names[n]))) if viable else 'baseline'
    names['selected_candidate']=names[selected]
    (out/'selection_lock.json').write_text(json.dumps(dict(selected=selected,rules={n:asdict(p) for n,p in names.items()},
        validation_scores=val_stats,policy='Highest success percentage with sample/coverage minimums; no P&L ranking.'),indent=2)+'\n')
    print('Locked validation selection:',selected,asdict(names[selected]),flush=True)
    singles={'fixed_average_gap_3':Rule24(gap=3),'fixed_average_gap_6':Rule24(gap=6),
             'fixed_average_gap_9':Rule24(gap=9),'actual_touch_only':Rule24(near=0),
             'penetration_cap_2':Rule24(penetration_max=2),
             'penetration_cap_3':Rule24(penetration_max=3),
             'slow_average_30':Rule24(slow_min=30),'tail_min_1':Rule24(tail_min=1),
             'tail_min_2':Rule24(tail_min=2),'current_fast_20':Rule24(current8_min=20),
             'efficiency_0_2':Rule24(efficiency=.2),'efficiency_0_4':Rule24(efficiency=.4)}
    summary=[];daily=[];ledger=[];ablation=[];uncertainty={};single_ci={};breakdowns=[]
    signals={n:[f for f in fs if matches(f,p)] for n,p in names.items()}
    for name,sig in signals.items():
        for part,period in parts.items():
            subset=[f for f in sig if f['session'] in period]
            summary.append(dict(rule=name,period=part,**score(subset,period)))
            for label,group in (
                    ('long',[f for f in subset if f['d']>0]),
                    ('short',[f for f in subset if f['d']<0]),
                    ('0630_0900',[f for f in subset if f['minute']<540]),
                    ('0900_1400',[f for f in subset if f['minute']>=540])):
                breakdowns.append(dict(rule=name,period=part,group=label,**score(group,period)))
        for day in days:daily.append(dict(rule=name,session=day,**score([f for f in sig if f['session']==day],[day])))
        for f in sig:
            o=f['outcome'];ledger.append(dict(rule=name,session=f['session'],time=f['time'],bar=f['bar'],
                direction=f['d'],reference_entry=f['entry'],classification=o.reason,
                classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                average_gap=f['average_gap'],current_gap=f['current_gap'],best_fast=f['best8_7'],
                average_slow=f['slow_5'],current_fast=f['current8'],current_slow=f['current24'],
                penetration=f['pen'],tail_ticks=f['tail'],body_ticks=f['body']))
    for part,period in parts.items():
        base=[f for f in signals['baseline'] if f['session'] in period]
        candidate=[f for f in signals['selected_candidate'] if f['session'] in period]
        uncertainty[part]=rate_bootstrap(base,candidate,period)
    for name,p in singles.items():
        sig=[f for f in fs if matches(f,p)];single_ci[name]={}
        for part,period in parts.items():
            subset=[f for f in sig if f['session'] in period]
            ablation.append(dict(change=name,period=part,**score(subset,period)))
            base=[f for f in signals['baseline'] if f['session'] in period]
            single_ci[name][part]=rate_bootstrap(base,subset,period)
    # Precision is calculated from exported EMA values. Old flag identities
    # are recorded only to expose diagnostic drift, never for optimization.
    with dataset.open(newline='') as f:old_flags={int(r['BarNumber']):r['Ema24Bounce']=='True' for r in csv.DictReader(f)}
    legacy_in_pool=sum(old_flags[f['bar']] for f in fs)
    legacy_disagreement=sum(old_flags[f['bar']]!=matches(f,Rule24()) for f in fs)
    manifest=dict(dataset=str(dataset),dataset_sha256=parent['sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        indicator_source=str(source),indicator_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),
        outcome_engine_sha256=hashlib.sha256(Path(engine.__file__).read_bytes()).hexdigest(),
        original_experiment=str(args.experiment),partitions=parts,eligible_sessions=days,
        objective='Maximize percentage of independent signals reaching +6 ticks before -12 ticks.',
        entry_window='06:30 <= chart timestamp < 14:00; assumed Pacific local time',
        evaluation_end='Session close, no earlier time limit; barriers classify entry quality, not actual exits.',
        baseline=asdict(Rule24()),csharp_parity=parity,
        diagnostic_flag_used=False,old_24_flags_in_candidate_universe=legacy_in_pool,
        flag_disagreements_in_candidate_universe=legacy_disagreement,
        selected_profile=selected,selected_rule=asdict(names[selected]),
        single_filter_rules={name:asdict(p) for name,p in singles.items()},
        counts=dict(core=len(coarse),candle_refinements=len(fine),context_refinements=len(context_scores)),
        bootstrap_difference_percentage_points=uncertainty,single_filter_bootstrap=single_ci,
        evidence_minimums='60/120/240 development signals across 8 days; validation 20 signals across 3 days.',
        data_reuse='Same data already examined in EMA8 studies; chronological later check is not a fresh holdout.',
        no_profit_ranking=True,no_cost_ranking=True,no_ema50=True,
        denominator='All signals, including unresolved at close; resolved rate reported separately.',
        assumptions=['Same four incomplete/corrupt-session exclusions as the EMA8 study.',
                     'First nine bars of each session excluded for causal same-session context.',
                     'Exported rounded EMA inputs; actual installed chart version is not independently known.',
                     'No matching MESZ26 tick replay; ambiguous bar sequences scored stop-first and flagged.',
                     'Strict directional close beyond EMA24; dojis excluded in baseline, optionally tested.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    engine.write_csv(out/'summary.csv',summary);engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'signals.csv',ledger);engine.write_csv(out/'baseline_filters.csv',ablation)
    engine.write_csv(out/'direction_and_hours.csv',breakdowns)
    engine.write_csv(out/'session_audit.csv',audit)
    engine.write_csv(out/'development_scan.csv',[
        dict(stage=stage,**asdict(p),**s) for stage,items in
        [('core',coarse),('candle',fine),('context',context_scores)] for p,s in items])
    features=[{**{k:v for k,v in f.items() if k!='outcome'},
               'classification':f['outcome'].reason,'classified_bar':rows[f['outcome'].exit_index]['bar']} for f in fs]
    engine.write_csv(out/'features.csv',features)
    make_report(out,manifest,summary,ablation)
    print((out/'report.md').read_text())


def make_report(out,m,summary,ablation):
    lines=['# RangeEMA24Bounce signal-quality research','',
        'Independent entry classification: +1 range before -2 ranges. **No profit or cost ranking.**','',
        '- MESZ26 six-tick bars, +6-tick success / −12-tick failure.',
        '- Entry window 06:30–14:00 in chart timestamps assumed Pacific local time. Classify until session close.',
        '- Same 27 clean sessions and exclusions as the EMA8 research. Only EMA8 and EMA24 are used.',
        '- All signals remain in the success-rate denominator; unresolved-at-close cases are shown separately.',
        '- No position lock inferred from classification barriers; overlapping signals evaluated independently.','',
        '## Baseline source and verification','',
        'The current `RangeEMA24Bounce.cs` differs from the old diagnostic `Ema24Bounce` flag. '+
        '**Reconstruct from the current source; never use that flag as baseline.**',
        '- Current EMA8 above EMA24 for long; reverse for short.',
        '- At least one directional three-bar EMA8 slope ≥18° in the recent seven readings.',
        '- Average of five directional three-bar EMA24 slope angles ≥20°.',
        '- Mean absolute 8/24 separation over five bars ≥3 ticks, reduced to ≥2 only when current directional 8 slope ≥20°.',
        '- Signal range touches EMA24 or comes within one tick, with a strictly directional body closing strictly past EMA24.',
        '- No mandatory preceding candle pattern or 50 EMA criterion.',
        f"C# parity result: `{json.dumps(m['csharp_parity'])}`.",
        f"Within the broad candidate universe, {m['flag_disagreements_in_candidate_universe']} bar labels differ from the old diagnostic flag.",'',
        '## Search and selection','',
        f"Rule counts: {json.dumps(m['counts'])}. Fit only on the original 16 development days.",
        'Search tests average/current EMA spacing, slope thresholds, near touches, penetration caps, '+
        'tail sizes, current slopes, preceding candles, persistent EMA order, slope averaging windows, '+
        'directional efficiency, body size, and whether to admit zero-body candles.',
        'Profiles require 60/120/240 development signals across at least eight days. Rank by percentage; '+
        'an evidence-weighted profile uses the Wilson lower bound. On validation, choose highest percentage '+
        'with at least 20 signals across three days. Later checks never retune thresholds.',
        f"Locked validation choice: **{m['selected_profile']}**.",
        '**These dates were examined previously; later chronological checks are not a fresh holdout.**','',
        '| Period | Profile | Successes / signals | Failures | Unresolved | Success % | Signals/day |',
        '|---|---|---:|---:|---:|---:|---:|']
    for part in ('development','validation','test','all_clean'):
        for s in summary:
            if s['period']==part:
                lines.append(f"| {part} | {s['rule']} | {s['successes']}/{s['signals']} | {s['failures']} | {s['unresolved']} | {100*s['success_rate']:.2f} | {s['signals_per_day']:.2f} |")
    lines+=['','## Single changes to baseline','',
        'Descriptive, predeclared one-filter comparisons; not selected using later outcomes.','',
        '| Change | All-days successes/signals | All-days % | Later successes/signals | Later % |',
        '|---|---:|---:|---:|---:|']
    for name in dict.fromkeys(s['change'] for s in ablation):
        a=next(s for s in ablation if s['change']==name and s['period']=='all_clean')
        b=next(s for s in ablation if s['change']==name and s['period']=='test')
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {100*a['success_rate']:.2f} | {b['successes']}/{b['signals']} | {100*b['success_rate']:.2f} |")
    lines+=['','## Validation-selected candidate','', '```json',json.dumps(m['selected_rule'],indent=2),'```','',
        '`gap`, `near`, `penetration_max`, `tail_min`, and `body_max` use ticks. `gap=dynamic` '+
        'uses the original 2/3-tick rule. Average gap is mean absolute distance, not directionally signed. '+
        'The slow threshold applies to mean angles, not the angle of an averaged EMA. '+
        '`current8_min`/`current24_min` are current three-bar slopes; −999 disables a requirement.',
        '`fast_window` is the number of recent three-bar fast slopes searched; `slow_window` is '+
        'the number of three-bar slow angles averaged. `ordered_bars=5` requires correct current '+
        'and prior four EMA orders. Efficiency is signed eight-bar close progress divided by '+
        'total absolute close movement; zero disables it. All rules mirror longs/shorts.','',
        '## Uncertainty','']
    for part in ('all_clean','test'):
        ci=m['bootstrap_difference_percentage_points'][part]
        lines.append(f"- Candidate minus baseline, {part}, paired day-bootstrap 95% interval: {ci[0]:+.2f} to {ci[1]:+.2f} percentage points.")
    lines+=['','Daily clustering matters because labels overlap. Confidence intervals are descriptive '+
        'and do not correct for the entire multiple-testing/repeated-data-use process. Validate hypotheses '+
        'on fresh dates before claiming an optimum. No indicator or trading-signal code changed.',
        'Full candidate counts, classifications, source hashes, daily results, and direct-filter comparisons are saved.','',
        '## Reproduce','', '```bash',
        'python3 tools/check_range_ema24_bounce.py',
        f"python3 tools/optimize_ema24_signal_quality.py --verify-csharp --output {out}",
        '```']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema24_signal_quality_full_day_2026_11_11'))
    p.add_argument('--verify-csharp',action='store_true')
    run(p.parse_args())
