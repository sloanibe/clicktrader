#!/usr/bin/env python3
"""Fixed +6-tick success barrier versus smaller failure distances on EMA8.

Current broadened entry rules stay frozen. Classifications are not a model of
the user's actual profit-taking strategy. No P&L ranking or indicator changes.
"""
import argparse
import hashlib
import json
import random
from collections import Counter
from dataclasses import dataclass
from pathlib import Path

import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score


@dataclass(frozen=True)
class BarrierResult:
    exit_index: int
    reason: str
    ambiguous: bool = False


def classify(rows,index,direction,last,failure_ticks,target_ticks=6):
    if failure_ticks<=0 or target_ticks<=0:raise ValueError('Barrier distances must be positive')
    entry=rows[index]['c']
    for j in range(index+1,last+1):
        r=rows[j]
        opening=direction*(r['o']-entry)/engine.TICK
        if opening<=-failure_ticks:return BarrierResult(j,'STOP_GAP')
        if opening>=target_ticks:return BarrierResult(j,'TARGET')
        favorable=((r['h']-entry) if direction>0 else (entry-r['l']))/engine.TICK
        adverse=((r['l']-entry) if direction>0 else (entry-r['h']))/engine.TICK
        if adverse<=-failure_ticks:
            both=favorable>=target_ticks
            return BarrierResult(j,'AMBIGUOUS_STOP_FIRST' if both else 'STOP',both)
        if favorable>=target_ticks:return BarrierResult(j,'TARGET')
    return BarrierResult(last,'SESSION_CLOSE')


def quantile(values,p):
    values=sorted(values);at=p*(len(values)-1);i=int(at);j=min(i+1,len(values)-1)
    return values[i]+(values[j]-values[i])*(at-i)


def bootstrap_curve(populations,days,repeats):
    counts={width:([(sum(f['session']==day for f in sig),
                     sum(f['session']==day and f['outcome'].reason=='TARGET' for f in sig))
                    for day in days]) for width,sig in populations.items()}
    rng=random.Random(612);rates={w:[] for w in populations};deltas={w:[] for w in populations}
    for _ in range(repeats):
        sample=[rng.randrange(len(days)) for _ in days]
        draw={}
        for width,values in counts.items():
            n=sum(values[i][0] for i in sample)
            draw[width]=100*sum(values[i][1] for i in sample)/n
            rates[width].append(draw[width])
        for width in populations:deltas[width].append(draw[width]-draw[12])
    return {w:dict(success_percentage_95=[quantile(rates[w],.025),quantile(rates[w],.975)],
                   difference_from_12ticks_pp_95=[quantile(deltas[w],.025),quantile(deltas[w],.975)])
            for w in populations}


def run(args):
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    parent=json.loads((args.experiment/'manifest.json').read_text())
    verification=json.loads((args.verification/'verification.json').read_text())
    source=Path(__file__).resolve().parents[1]/'RangeEMA8Bounce.cs'
    assert hashlib.sha256(source.read_bytes()).hexdigest()==verification['indicator_sha256']
    data=Path(parent['dataset'])
    assert hashlib.sha256(data.read_bytes()).hexdigest()==parent['sha256']==verification['dataset_sha256']
    rows=engine.read_data(data);groups,audit=engine.classify_sessions(rows)
    days=parent['eligible_sessions'];parts=parent['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    features=engine.make_features(rows,groups,set(days))
    baseline=[f for f in features if engine.matches(f,engine.Rule(baseline=True,pattern='any'))]
    assert len(baseline)==1531
    populations={};ledger=[]
    for width in range(3,13):
        sig=[]
        for f in baseline:
            o=classify(rows,f['i'],f['d'],groups[f['session']][-1],width)
            if width==12:
                assert (o.exit_index,o.reason,o.ambiguous)==(f['outcome'].exit_index,f['outcome'].reason,f['outcome'].ambiguous)
            item={**f,'outcome':o};sig.append(item)
            ledger.append(dict(failure_ticks=width,session=f['session'],time=f['time'],bar=f['bar'],
                direction=f['d'],reference_entry=f['entry'],classification=o.reason,
                classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar']))
        populations[width]=sig
    for a,b in zip(range(3,12),range(4,13)):
        wins_a={f['bar'] for f in populations[a] if f['outcome'].reason=='TARGET'}
        wins_b={f['bar'] for f in populations[b] if f['outcome'].reason=='TARGET'}
        assert wins_a<=wins_b
    summary=[];daily=[];retention=[];uncertainty={}
    for part,period in parts.items():
        subsets={w:[f for f in sig if f['session'] in period] for w,sig in populations.items()}
        uncertainty[part]=bootstrap_curve(subsets,period,args.bootstrap)
        base=score(subsets[12],period)
        for width,sig in subsets.items():
            s=score(sig,period);ci=uncertainty[part][width]
            summary.append(dict(period=part,failure_ticks=width,failure_points=width*.25,
                reduction_percent=100*(12-width)/12,**s,
                percentage_points_lost=100*(base['success_rate']-s['success_rate']),
                retained_baseline_successes_percent=100*s['successes']/base['successes'],
                baseline_successes_lost=base['successes']-s['successes'],
                rate_low_percent=ci['success_percentage_95'][0],rate_high_percent=ci['success_percentage_95'][1],
                difference_low_pp=ci['difference_from_12ticks_pp_95'][0],difference_high_pp=ci['difference_from_12ticks_pp_95'][1]))
        for tolerance in (1,2,3,5,10):
            acceptable=[w for w,sig in subsets.items()
                        if 100*(base['success_rate']-score(sig,period)['success_rate'])<=tolerance+1e-9]
            width=min(acceptable);s=score(subsets[width],period)
            retention.append(dict(period=part,maximum_percentage_points_lost=tolerance,
                tightest_failure_ticks=width,reduction_percent=100*(12-width)/12,
                success_percentage=100*s['success_rate']))
        print('Scored',part,flush=True)
    for width,sig in populations.items():
        for day in days:daily.append(dict(failure_ticks=width,session=day,
            **score([f for f in sig if f['session']==day],[day])))
    manifest=dict(dataset=str(data),dataset_sha256=parent['sha256'],indicator_sha256=verification['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        entry_definition='Current loosened EMA8: no fixed preceding pattern, no minimum tail, unchanged other conditions.',
        entry_window='06:30 <= chart/Pacific local time < 14:00',same_entries_each_distance=1531,
        fixed_target_ticks=6,failure_ticks_tested=list(range(3,13)),tick_size=.25,
        classification_end='14:00 session close, no earlier horizon; unresolved separately in denominator.',
        partitions=parts,bootstrap_repetitions=args.bootstrap,uncertainty=uncertainty,
        objective='Show failure-distance versus entry-success-percentage tradeoff; no net-profit ranking.',
        tolerance_policy='Report tightest distance within 1/2/3/5/10 percentage points of baseline; no universal optimum claimed.',
        notes=['These are classification barriers, not a model of the user actual profit-taking strategy.',
               'All signal entries are independent, including overlapping signals.',
               'Narrower failure distances cannot create new successes with fixed entries and target; monotonicity checked.',
               'Opening barriers evaluated before bar extremes; ambiguous dual touches stop-first and flagged.',
               'All source dates previously examined; same incomplete/corrupt-day exclusions; no fresh holdout.',
               'Intervals resample whole days and are descriptive, not adjusted for all previous research.',
               'No indicator or trading-strategy source changes.'])
    engine.write_csv(out/'summary.csv',summary);engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'signals.csv',ledger);engine.write_csv(out/'rate_retention.csv',retention)
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    report=['# EMA8 failure-distance tradeoff','',
        '**Same current entries; fixed +6-tick success level; only failure distance varies. No P&L ranking.**','',
        '- Current broadened RangeEMA8Bounce, no minimum-tail restriction.',
        '- Same 1,531 independent entries over 27 clean days, 06:30–14:00 Pacific/chart time.',
        '- Six ticks are 1.5 MES price points; twelve ticks are three points.',
        '- Classify until session close. These barriers do not specify actual exits for the user profit-taking strategy.',
        '- A narrower failure level can only retain or reduce success percentage on these fixed entries.','',
        '| Failure ticks | Price points | Reduction from 12 | Successes | Failures | Unresolved | Success % | Change from baseline | Later six-day % |',
        '|---|---:|---:|---:|---:|---:|---:|---:|---:|']
    for width in range(12,2,-1):
        s=next(x for x in summary if x['period']=='all_clean' and x['failure_ticks']==width)
        later=next(x for x in summary if x['period']=='test' and x['failure_ticks']==width)
        report.append(f"| {width} | {s['failure_points']:.2f} | {s['reduction_percent']:.1f}% | {s['successes']} | {s['failures']} | {s['unresolved']} | {100*s['success_rate']:.2f} | {-s['percentage_points_lost']:+.2f} pp | {100*later['success_rate']:.2f} |")
    report+=['','## Explicit percentage-retention choices','',
        'These are descriptive tradeoffs, not automatically chosen strategy settings.','',
        '| Maximum success-rate deterioration | Tightest failure distance | Distance reduction | Observed success % |',
        '|---|---:|---:|---:|']
    for r in retention:
        if r['period']=='all_clean':
            report.append(f"| {r['maximum_percentage_points_lost']} pp | {r['tightest_failure_ticks']} ticks | {r['reduction_percent']:.1f}% | {r['success_percentage']:.2f} |")
    report+=['','The CSV includes all chronological segments, daily outcomes, paired day-bootstrap intervals '+
        'and exact signal classifications at every width. Rate-retention choices may differ across periods; '+
        'these dates have all been examined before. Fresh data is needed before treating any tradeoff as robust.',
        'No position-occupancy, capped-profit strategy, commissions, or slippage model ranks these choices. '+
        'Reducing a classification failure distance does not guarantee the same realized loss under another exit strategy.',
        'No indicator or strategy code was changed.','', '## Reproduce','', '```bash',
        f'python3 tools/compare_ema8_failure_distances.py --output {out}', '```']
    (out/'report.md').write_text('\n'.join(report)+'\n')
    print((out/'report.md').read_text())


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--verification',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_failure_distances_2026_11_11'))
    p.add_argument('--bootstrap',type=int,default=10000)
    run(p.parse_args())
