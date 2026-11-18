#!/usr/bin/env python3
"""RSI confirmation research on current RangeEMA8Bounce or RangeEMA24Bounce.

Standard close-based Wilder RSI; mirrored long/short confirmations. Existing
entry rules remain frozen, target/failure labels +6/-12 ticks, no P&L ranking.
"""
import argparse
import csv
import hashlib
import itertools
import json
import math
from dataclasses import asdict,dataclass
from pathlib import Path

import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score,rate_bootstrap

PERIODS=(5,7,9,14,21,28)
EPSILON=1e-10  # Do not treat floating-point RSI noise as directional momentum.


def wilder_rsi(closes,length):
    if length<1:raise ValueError('RSI length must be positive')
    values=[None]*len(closes)
    if len(closes)<=length:return values
    changes=[b-a for a,b in zip(closes,closes[1:])]
    gain=sum(max(x,0) for x in changes[:length])/length
    loss=sum(max(-x,0) for x in changes[:length])/length
    def result(g,l):return 100*g/(g+l) if g+l else 50.0
    values[length]=result(gain,loss)
    for i in range(length+1,len(closes)):
        change=changes[i-1]
        gain=(gain*(length-1)+max(change,0))/length
        loss=(loss*(length-1)+max(-change,0))/length
        values[i]=result(gain,loss)
    return values


def rsi_net_absolute_reference(closes,length):
    """Independent algebraic formulation using smoothed net/absolute changes."""
    values=[None]*len(closes)
    if len(closes)<=length:return values
    changes=[b-a for a,b in zip(closes,closes[1:])]
    net=sum(changes[:length])/length;total=sum(abs(c) for c in changes[:length])/length
    values[length]=50*(1+net/total) if total else 50.0
    for i in range(length+1,len(closes)):
        delta=changes[i-1]
        net+=(delta-net)/length;total+=(abs(delta)-total)/length
        values[i]=50*(1+net/total) if total else 50.0
    return values


@dataclass(frozen=True)
class RSIRule:
    length: int = 14
    family: str = 'level'
    minimum: float = 0
    maximum: float = 100
    momentum_bars: int = 0
    momentum_points: float = 0
    mean_bars: int = 0
    dip_bars: int = 5
    dip_level: float = 40


def matches(f,p):
    if p.family=='none':return True
    k=str(p.length);value=f['aligned_'+k]
    if value is None or value<p.minimum-EPSILON or value>p.maximum+EPSILON:return False
    if p.momentum_bars:
        delta=f['delta_'+k+'_'+str(p.momentum_bars)]
        if delta<=EPSILON or delta<p.momentum_points-EPSILON:return False
    if p.mean_bars and value<=f['mean_'+k+'_'+str(p.mean_bars)]+EPSILON:return False
    if p.family=='dip_reclaim' and f['recent_low_'+k+'_'+str(p.dip_bars)]>p.dip_level+EPSILON:return False
    if p.family=='crossback' and not (f['previous_'+k]<p.minimum-EPSILON and value>=p.minimum-EPSILON):return False
    if p.family=='turn' and not (value>f['previous_'+k]+EPSILON and f['previous_'+k]<=f['older_'+k]+EPSILON):return False
    return True


def select(fs,p):return [f for f in fs if matches(f,p)]


def complexity(p):
    return sum((p.family not in ('none','level'),p.minimum>0,p.maximum<100,
                p.momentum_bars>0,p.mean_bars>0,p.length!=14))


def rank(items,minimum,evidence=False):
    return sorted(((p,s) for p,s in items if s['signals']>=minimum and s['active_days']>=8),
        key=lambda x:((x[1]['wilson_low'] if evidence else x[1]['success_rate']),
                      x[1]['wilson_low'],-complexity(x[0])),reverse=True)


def candidate_rules():
    momentum=[(0,0)]+[(bars,points) for bars in (1,3,5) for points in (0,2,5,10)]
    rules=set()
    for length,lo,hi,(bars,points),mean in itertools.product(
            PERIODS,(0,40,45,50,55,60,65,70),(60,65,70,75,80,100),momentum,(0,3,5)):
        if lo<hi:rules.add(RSIRule(length,'level',lo,hi,bars,points,mean))
    for length,window,dip,reclaim in itertools.product(PERIODS,(3,5,8),(30,40,45,50),(45,50,55,60,65)):
        if reclaim>=dip:rules.add(RSIRule(length,'dip_reclaim',reclaim,100,0,0,0,window,dip))
    for length,level in itertools.product(PERIODS,(30,40,45,50,55,60,65)):
        rules.add(RSIRule(length,'crossback',level))
    for length,lo,hi in itertools.product(PERIODS,(45,50,55,60),(70,80,100)):
        rules.add(RSIRule(length,'turn',lo,hi))
    return sorted(rules,key=lambda p:json.dumps(asdict(p),sort_keys=True))


def populate_rsi_features(fs,rows,series):
    for f in fs:
        i,d=f['i'],f['d']
        for length,values in series.items():
            k=str(length)
            def aligned(j):return values[j] if d>0 else 100-values[j]
            assert i>=max(250,10*length) and values[i-8] is not None
            f['raw_'+k]=values[i];f['aligned_'+k]=aligned(i)
            f['previous_'+k]=aligned(i-1);f['older_'+k]=aligned(i-2)
            for bars in (1,3,5):f['delta_'+k+'_'+str(bars)]=d*(values[i]-values[i-bars])
            for bars in (3,5):f['mean_'+k+'_'+str(bars)]=sum(aligned(i-j) for j in range(bars))/bars
            for bars in (3,5,8):f['recent_low_'+k+'_'+str(bars)]=min(aligned(i-j) for j in range(1,bars+1))


def run(args):
    bounce=getattr(args,'bounce','8')
    if args.output is None:args.output=Path('analysis_output/ema'+bounce+'_rsi_2026_11_11')
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    old=json.loads((args.experiment/'manifest.json').read_text())
    if bounce=='8':
        proof=json.loads((args.verification/'verification.json').read_text())
        expected_count,expected_wins=1531,1114
        source=Path(__file__).resolve().parents[1]/'RangeEMA8Bounce.cs'
        expected_source_hash=proof['indicator_sha256'];expected_data_hash=proof['dataset_sha256']
        current_base='Broadened EMA8; fixed minimum gap4 ticks, no prior pattern, no min tail, no EMA50; existing slopes/depth/new-extreme filters unchanged.'
    else:
        proof=json.loads((args.ema24_experiment/'manifest.json').read_text())
        expected_count,expected_wins=1768,1224
        source=Path(__file__).resolve().parents[1]/'RangeEMA24Bounce.cs'
        expected_source_hash=proof['indicator_sha256'];expected_data_hash=proof['dataset_sha256']
        assert proof['csharp_parity']['mismatches']==0
        current_base='Current C# EMA24 baseline: recent fast slope18, average slow slope20 over five readings, dynamic average gap2/3, near-touch1, strict body/close; no prior pattern or EMA50.'
    data=Path(old['dataset'])
    assert hashlib.sha256(data.read_bytes()).hexdigest()==old['sha256']==expected_data_hash
    assert hashlib.sha256(source.read_bytes()).hexdigest()==expected_source_hash
    rows=engine.read_data(data);groups,audit=engine.classify_sessions(rows)
    days=old['eligible_sessions'];parts=old['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    if bounce=='8':
        fs=engine.make_features(rows,groups,set(days))
        fs=[f for f in fs if engine.matches(f,engine.Rule(pattern='any',baseline=True))]
    else:
        import optimize_ema24_signal_quality as ema24
        fs=[f for f in ema24.make_features(rows,groups,days) if ema24.matches(f,ema24.Rule24())]
        with (args.ema24_experiment/'signals.csv').open() as f:
            previous={(int(r['bar']),int(r['direction'])) for r in csv.DictReader(f) if r['rule']=='baseline'}
        assert {(f['bar'],f['d']) for f in fs}==previous
    assert len(fs)==expected_count and sum(f['outcome'].reason=='TARGET' for f in fs)==expected_wins
    closes=[r['c'] for r in rows];series={n:wilder_rsi(closes,n) for n in PERIODS}
    math_errors={}
    for n,values in series.items():
        reference=rsi_net_absolute_reference(closes,n)
        error=max(abs(a-b) for a,b in zip(values,reference) if a is not None)
        assert error<1e-9
        assert all(v is None or -1e-9<=v<=100+1e-9 for v in values)
        math_errors[n]=error
    populate_rsi_features(fs,rows,series)
    # Bars since a visibly oversized price bar/internal data hole: descriptive
    # convergence check, not a new entry filter or a nightly RSI reset.
    last_bad=-1;distance={}
    for i,r in enumerate(rows):
        if r['range']>6+1e-5 or (i and r['session']==rows[i-1]['session'] and
                (r['time']-rows[i-1]['time']).total_seconds()>3600):last_bad=i
        distance[i]=i-last_bad
    warmup_min=min(distance[f['i']] for f in fs)
    train=[f for f in fs if f['session'] in parts['development']]
    rules=candidate_rules();development=[(p,score(select(train,p),parts['development'])) for p in rules]
    baseline=RSIRule(family='none')
    development.append((baseline,score(train,parts['development'])))
    names={'baseline':baseline}
    for name,minimum,evidence in (('percentage_selective',60,False),('percentage_moderate',120,False),
                                  ('retain_half_frequency',math.ceil(len(train)*.5),False),
                                  ('retain_three_quarters',math.ceil(len(train)*.75),False),
                                  ('evidence_weighted',60,True)):
        choices=rank(development,minimum,evidence)
        if choices:names[name]=choices[0][0]
    val=[f for f in fs if f['session'] in parts['validation']]
    val_stats={n:score(select(val,p),parts['validation']) for n,p in names.items()}
    viable=[n for n in names if val_stats[n]['signals']>=20 and val_stats[n]['active_days']>=3]
    chosen=max(viable,key=lambda n:(val_stats[n]['success_rate'],val_stats[n]['wilson_low'],-complexity(names[n]))) if viable else 'baseline'
    names['selected_candidate']=names[chosen]
    lock=dict(selected=chosen,rules={n:asdict(p) for n,p in names.items()},validation_scores=val_stats,
        policy='Highest development success percentage with evidence/retention minimums across eight days; choose validation percentage with 20 signals across three days. No later threshold fitting.')
    (out/'selection_lock.json').write_text(json.dumps(lock,indent=2)+'\n')
    print('RSI rules',len(rules),'warmup minimum',warmup_min,'locked choice',chosen,asdict(names[chosen]),flush=True)
    summary=[];daily=[];ledger=[];uncertainty={}
    for name,p in names.items():
        sig=select(fs,p);uncertainty[name]={}
        for part,period in parts.items():
            subset=[f for f in sig if f['session'] in period]
            summary.append(dict(profile=name,period=part,**score(subset,period)))
            if part in ('all_clean','test'):
                b=[f for f in fs if f['session'] in period]
                uncertainty[name][part]=rate_bootstrap(b,subset,period) if subset else None
        for day in days:daily.append(dict(profile=name,session=day,**score([f for f in sig if f['session']==day],[day])))
        for f in sig:
            o=f['outcome'];k=str(p.length)
            ledger.append(dict(profile=name,session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],
                reference_entry=f['entry'],rsi_length=p.length,raw_rsi=f['raw_'+k],aligned_rsi=f['aligned_'+k],
                classification=o.reason,classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar']))
    presets={}
    for length in PERIODS:presets['RSI'+str(length)+'_trend55']=RSIRule(length,minimum=55)
    for lo in (50,55,60,65,70):presets['RSI14_min'+str(lo)]=RSIRule(14,minimum=lo)
    for hi in (60,65,70,75,80):presets['RSI14_50_to_'+str(hi)]=RSIRule(14,minimum=50,maximum=hi)
    for bars in (1,3,5):presets['RSI14_rising_'+str(bars)]=RSIRule(14,momentum_bars=bars)
    presets['RSI14_above_mean3']=RSIRule(14,mean_bars=3)
    presets['RSI14_dip45_reclaim50']=RSIRule(14,'dip_reclaim',50,100,dip_bars=5,dip_level=45)
    presets['RSI14_cross50']=RSIRule(14,'crossback',50)
    if bounce=='24':
        presets['EMA8_transfer_RSI7_level60_mean3']=RSIRule(7,minimum=60,mean_bars=3)
        presets['EMA8_transfer_RSI28_momentum3_mean3']=RSIRule(28,momentum_bars=3,mean_bars=3)
        presets['RSI5_momentum5_only']=RSIRule(5,momentum_bars=5)
        presets['RSI5_cap65_only']=RSIRule(5,maximum=65)
    comparisons=[]
    for name,p in presets.items():
        sig=select(fs,p)
        for part,period in parts.items():
            comparisons.append(dict(condition=name,period=part,**score([f for f in sig if f['session'] in period],period)))
    bins=[]
    for length in PERIODS:
        for lo,hi in zip((0,40,45,50,55,60,65,70,75,80),(40,45,50,55,60,65,70,75,80,100.000001)):
            sig=[f for f in fs if lo<=f['aligned_'+str(length)]<hi]
            bins.append(dict(rsi_length=length,lower_inclusive=lo,upper_exclusive=hi,**score(sig,days)))
    installed=Path('/mnt/c/ProgramData/TS Support/MultiCharts .NET64 Special Edition/StudyServer/Techniques/CS/RSI.Indicator.CS')
    manifest=dict(bounce_ema=int(bounce),dataset=str(data),dataset_sha256=old['sha256'],indicator_sha256=expected_source_hash,
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        installed_rsi_study=str(installed),installed_rsi_study_sha256=hashlib.sha256(installed.read_bytes()).hexdigest(),
        installed_defaults='Close-based, length14; overbought70/oversold30 display levels.',
        rsi_definition='Wilder average gain/loss, SMA of first n changes, subsequent smoothing coefficient1/n. Flat=50; gains only=100; losses only=0.',
        orientation='Long raw RSI, short 100-raw RSI. Levels and momentum mirror; no long-only bias.',
        periods=PERIODS,minimum_global_warmup_bars=280,minimum_bars_since_visible_bad_source_bar=warmup_min,
        numerical_reference_max_error=math_errors,
        comparison_epsilon_rsi_points=EPSILON,
        platform_parity='Installed study defaults inspected; underlying Function.RSI not executed point-for-point. Research formula explicitly specified and independently numerically verified.',
        calculation_reference='https://www.fidelity.com/bin-public/060_www_fidelity_com/documents/learning-center/trading-with-momentum-transcript.pdf',
        entry_window='06:30–14:00 chart timestamps assumed Pacific local time; overnight closes provide RSI history only.',
        current_base=current_base,
        baseline_verification=(str(args.verification/'verification.json') if bounce=='8' else str(args.ema24_experiment/'manifest.json')),
        target_ticks=6,failure_ticks=12,baseline_signals=expected_count,baseline_successes=expected_wins,objective='Percentage of successful independent entries; no profit/cost ranking.',
        classification='Reach +6 ticks before -12; no time limit until session close. Unresolved separate and in denominator.',
        rules_tested=len(rules),partitions=parts,selection=lock,bootstrap_difference_pp=uncertainty,
        limitations=['Same previously examined 27 clean days, not a fresh holdout.',
                     'RSI is computed continuously across all exported closes; no nightly reset.',
                     'Sixteen earlier development/five validation/six later-check sessions; later data never retunes rules.',
                     'Day-bootstrap intervals are descriptive; no correction for the entire RSI search or earlier studies.',
                     'RSI confirmation is additional filtering, so cannot create new entries over baseline.',
                     'No chart indicator or trading-exit code changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    engine.write_csv(out/'summary.csv',summary);engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'signals.csv',ledger);engine.write_csv(out/'standard_comparisons.csv',comparisons)
    engine.write_csv(out/'rsi_bins.csv',bins)
    engine.write_csv(out/'development_scan.csv',[dict(**asdict(p),**s) for p,s in development])
    features=[dict(session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],
                   classification=f['outcome'].reason,**{k:v for k,v in f.items() if k.startswith(
                       ('raw_','aligned_','delta_','mean_','previous_','older_','recent_low_'))}) for f in fs]
    engine.write_csv(out/'features.csv',features)
    report(out,manifest,summary,comparisons)
    print((out/'report.md').read_text())


def pct(s):return f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'


def report(out,m,summary,comparisons):
    base=next(s for s in summary if s['profile']=='baseline' and s['period']=='all_clean')
    lines=[f"# RSI confirmation on current RangeEMA{m['bounce_ema']}Bounce",'',
        '**Additional RSI filters only; independent success classification, no profit/cost ranking.**','',
        f"- Baseline: {base['successes']:,}/{base['signals']:,} = {100*base['success_rate']:.2f}%, {base['signals_per_day']:.2f} signals/day. Same 27 clean MESZ26 sessions.",
        '- Full 06:30–14:00 Pacific/chart-time window. Fixed +6/−12 ticks through session close.',
        '- Current baseline entry rules retained: '+m['current_base'],
        '- Close-based Wilder RSI; tested lengths 5, 7, 9, 14, 21, 28.',
        '- Align direction: RSI for longs, 100−RSI for shorts. For example, aligned≥60 is long RSI≥60 or short RSI≤40.',
        '- RSI uses only closes available by the signal bar, with prior and overnight bars as history; no evening entries.',
        f"- All signals have at least {m['minimum_bars_since_visible_bad_source_bar']} bars since a visibly corrupt source bar/start; global warmup at least 280 bars.",
        '- Installed native study uses closing prices and length14 by default. Native function point-for-point parity is not claimed.',
        '- Calculation reference: [Fidelity description of Wilder smoothing](https://www.fidelity.com/bin-public/060_www_fidelity_com/documents/learning-center/trading-with-momentum-transcript.pdf).','',
        '## Fixed standard confirmations','',
        '| Confirmation | Successes/signals | Success % | Signals/day | Later six-day % |',
        '|---|---:|---:|---:|---:|']
    for name in dict.fromkeys(x['condition'] for x in comparisons):
        a=next(x for x in comparisons if x['condition']==name and x['period']=='all_clean')
        t=next(x for x in comparisons if x['condition']==name and x['period']=='test')
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {pct(a)} | {a['signals_per_day']:.2f} | {pct(t)} |")
    lines+=['','## Joint RSI combinations','',
        f"Tested {m['rules_tested']:,} rules on development only: level bands, directional RSI momentum over "+
        '1/3/5 bars, above a 3/5-bar RSI mean, recent dips followed by reclaim, threshold crossback, and upward turns.',
        'Select percentage profiles with 60/120 development signals across eight days, plus half/three-quarter '+
        'frequency-retention profiles and an evidence-weighted profile. Compare the locked shortlist on '+
        'validation percentage, requiring 20 signals across three days. Later checks do not retune thresholds.',
        f"Validation selection: **{m['selection']['selected']}**.",
        '**All dates were previously examined; later checks are not a fresh holdout.**','',
        '| Period | Profile | Successes/signals | Success % | Signals/day |',
        '|---|---|---:|---:|---:|']
    for part in ('development','validation','test','all_clean'):
        for s in summary:
            if s['period']==part:lines.append(f"| {part} | {s['profile']} | {s['successes']}/{s['signals']} | {pct(s)} | {s['signals_per_day']:.2f} |")
    lines+=['','## Selected research criteria','', '```json',json.dumps(m['selection']['rules']['selected_candidate'],indent=2),'```','',
        'All min/max levels use aligned RSI and are inclusive. Nonzero momentum_bars requires strictly positive '+
        'aligned RSI change, also at least momentum_points. Nonzero mean_bars requires current aligned RSI above '+
        'that mean, including current value. Dip/reclaim looks only at preceding bars; crossback requires '+
        'previous below minimum and now at/above; turn requires now above previous and previous at/below older.',
        'Selected-minus-baseline paired day-bootstrap percentage intervals:']
    for part in ('all_clean','test'):
        ci=m['bootstrap_difference_pp']['selected_candidate'][part]
        if ci:lines.append(f"- {part}: {ci[0]:+.2f} to {ci[1]:+.2f} percentage points.")
    lines+=['','RSI and EMA strength are correlated price-derived measurements. Associations are not '+
        'causal effects, and many tested combinations can look favorable by chance. Intervals do not correct '+
        'for the complete multiple-testing/repeated-data-use process. Fresh sessions and native RSI-value '+
        'checks are needed before implementing a filter. No indicator code changed.','',
        '## Reproduce','', '```bash',f"python3 tools/study_ema8_rsi.py --bounce {m['bounce_ema']} --output {out}",'```']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--bounce',choices=('8','24'),default='8')
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--verification',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    p.add_argument('--ema24-experiment',type=Path,default=Path('analysis_output/ema24_signal_quality_full_day_2026_11_11'))
    p.add_argument('--output',type=Path)
    run(p.parse_args())
