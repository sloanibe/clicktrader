#!/usr/bin/env python3
"""Optimize EMA8 entry classification percentage; never rank by profit or count.

Independent signals: +1 range before -2 ranges is a success label, not an exit.
Uses the prior study's fixed data/sessions/splits; all dates are already examined.
"""
import argparse
import csv
import hashlib
import itertools
import json
import math
import random
from collections import Counter, defaultdict
from dataclasses import asdict, dataclass, replace
from pathlib import Path

import optimize_ema8_bounce as engine


@dataclass(frozen=True)
class QualityRule:
    entry: engine.Rule
    current24: float = -999
    body_max: float = 1


def wilson(successes, n, z=1.96):
    if not n:
        return (0, 1)
    p = successes / n
    den = 1 + z*z/n
    mid = (p + z*z/(2*n))/den
    half = z*math.sqrt(p*(1-p)/n + z*z/(4*n*n))/den
    return mid-half, mid+half


def quality_matches(f, p):
    return (engine.matches(f, p.entry) and f['current24'] >= p.current24
            and f['body'] <= p.body_max + 1e-8)


def score(signals, days):
    n = len(signals)
    wins = sum(f['outcome'].reason == 'TARGET' for f in signals)
    failed = sum(f['outcome'].reason in ('STOP','STOP_GAP','AMBIGUOUS_STOP_FIRST') for f in signals)
    lo, hi = wilson(wins, n)
    return dict(signals=n, successes=wins, failures=failed, unresolved=n-wins-failed,
                success_rate=wins/n if n else 0,
                resolved_rate=wins/(wins+failed) if wins+failed else 0,
                signals_per_day=n/len(days) if days else 0,
                successes_per_day=wins/len(days) if days else 0,
                active_days=len({f['session'] for f in signals}), days=len(days),
                wilson_low=lo, wilson_high=hi,
                ambiguous=sum(f['outcome'].ambiguous for f in signals))


def eligible(p, s, minimum):
    return s['signals'] >= minimum and s['active_days'] >= 8


def simple_key(p):
    # Tie-breaking favors simpler descriptions; never uses future results.
    e = p.entry
    return -(int(e.tail>0)+int(e.current8>-999)+int(e.efficiency>0)+
             int(p.current24>-999)+int(p.body_max<1)+int(e.near>0))


def ranked(items, minimum, evidence=False):
    valid = [(p,s) for p,s in items if eligible(p,s,minimum)]
    return sorted(valid, key=lambda x:((x[1]['wilson_low'] if evidence else x[1]['success_rate']),
                                      x[1]['wilson_low'], simple_key(x[0])), reverse=True)


def core_grid():
    for gap, s8, s24, pen, pattern, disp, near in itertools.product(
            (1.5,3,4,6,9), (0,20,39,50), (0,20,39,50), (2,3,4.5,6),
            ('strict','oneplus','mixed3','any'), (-999,0,1), (0,1)):
        yield QualityRule(engine.Rule(gap,s8,s24,pen,pattern,disp,near))


def scan(features, days, rules):
    result = []
    for p in rules:
        signals = [f for f in features if quality_matches(f,p)]
        result.append((p,score(signals,days)))
    return result


def rate_bootstrap(a, b, days, seed=824, repeats=4000):
    counts = []
    for signals in (a,b):
        n=Counter(f['session'] for f in signals)
        w=Counter(f['session'] for f in signals if f['outcome'].reason=='TARGET')
        counts.append((n,w))
    rng=random.Random(seed);deltas=[]
    for _ in range(repeats):
        sample=[rng.choice(days) for _ in days]
        rates=[]
        for n,w in counts:
            total=sum(n[d] for d in sample)
            rates.append(sum(w[d] for d in sample)/total if total else None)
        if None not in rates:deltas.append(100*(rates[1]-rates[0]))
    deltas.sort()
    return [deltas[int(.025*len(deltas))],deltas[min(len(deltas)-1,int(.975*len(deltas)))]]


def export_rule(p):
    return dict(entry=asdict(p.entry),current24=p.current24,body_max=p.body_max)


def run(args):
    end_minute={'09:00':540,'14:00':840}[args.entry_end]
    if args.output is None:
        suffix='_full_day' if end_minute==840 else ''
        args.output=Path('analysis_output/ema8_signal_quality'+suffix+'_2026_11_11')
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    old=json.loads((args.experiment/'manifest.json').read_text())
    data=Path(old['dataset'])
    assert hashlib.sha256(data.read_bytes()).hexdigest()==old['sha256']
    assert hashlib.sha256(Path(engine.__file__).read_bytes()).hexdigest()==old['script_sha256']
    rows=engine.read_data(data)
    groups,audit=engine.classify_sessions(rows,14,15)
    days=old['eligible_sessions']
    assert days==[r['session'] for r in audit if r['eligible']]
    parts=old['partitions']
    features=engine.make_features(rows,groups,set(days))
    features=[f for f in features if f['minute']<end_minute]
    for f in features:f['current24']=f['d']*rows[f['i']]['s24']
    dev=parts['development'];validation=parts['validation'];later=parts['test']
    train=[f for f in features if f['session'] in dev]
    baseline=QualityRule(engine.Rule(**old['shortlist']['baseline']))
    grid=list(core_grid())
    print('Entry window 06:30–'+args.entry_end,'independent candidates:',len(features),'core rules:',len(grid),flush=True)
    coarse=scan(train,dev,grid)
    # Rules and thresholds are learned on earlier days only. Minimum sample
    # sizes prevent selecting tiny 100% subsets; they are not volume targets.
    seeds=[]
    for minimum,evidence in ((60,False),(120,False),(240,False),(60,True)):
        seen=set()
        for p,s in ranked(coarse,minimum,evidence):
            signature=(p.entry.pattern,p.entry.gap,p.entry.penetration_max)
            if signature in seen:continue
            seen.add(signature)
            if p not in seeds:seeds.append(p)
            if len(seen)==2:break
    refinements=set()
    for p in seeds:
        for tail,current8,current24,body,efficiency in itertools.product(
                (0,1/6,1/3,.5,2/3),(-999,0,20,39),(-999,0,20),(1,2/3,1/3),(0,.2,.4)):
            refinements.add(QualityRule(replace(p.entry,tail=tail,current8=current8,
                                               efficiency=efficiency),current24,body))
    refinements=sorted(refinements,key=lambda p:json.dumps(export_rule(p),sort_keys=True))
    print('Candle/context refinements:',len(refinements),'development only',flush=True)
    fine=scan(train,dev,refinements)
    combined=coarse+fine
    names={'baseline':baseline}
    for name,minimum,evidence in (('selective',60,False),('moderate',120,False),
                                  ('broad',240,False),('evidence_weighted',60,True)):
        candidates=ranked(combined,minimum,evidence)
        if candidates:names[name]=candidates[0][0]
    val=[f for f in features if f['session'] in validation]
    val_scores={n:score([f for f in val if quality_matches(f,p)],validation) for n,p in names.items()}
    val_eligible=[n for n in names if val_scores[n]['signals']>=20 and val_scores[n]['active_days']>=3]
    # Percentage first, with uncertainty and simplicity as tie breakers.
    selected=max(val_eligible,key=lambda n:(val_scores[n]['success_rate'],
                 val_scores[n]['wilson_low'],simple_key(names[n]))) if val_eligible else 'baseline'
    names['selected_candidate']=names[selected]
    print('Locked validation choice:',selected,export_rule(names[selected]),flush=True)
    (out/'selection_lock.json').write_text(json.dumps(dict(selected=selected,
        rules={n:export_rule(p) for n,p in names.items()},
        validation_scores=val_scores,
        minimum_dev_signals=[60,120,240],minimum_dev_active_days=8,
        minimum_validation_signals=20,minimum_validation_active_days=3,
        ranking='Signal success percentage; never P&L, cost or number of successes.'),indent=2)+'\n')
    summary=[];ledger=[];daily=[]
    selections={n:[f for f in features if quality_matches(f,p)] for n,p in names.items()}
    for name,signals in selections.items():
        for part,period in parts.items():
            subset=[f for f in signals if f['session'] in period]
            summary.append(dict(rule=name,period=part,**score(subset,period)))
        for day in days:
            daily.append(dict(rule=name,session=day,**score([f for f in signals if f['session']==day],[day])))
        for f in signals:
            o=f['outcome']
            ledger.append(dict(rule=name,session=f['session'],time=f['time'],bar=f['bar'],
                direction=f['d'],reference_entry=f['entry'],classification=o.reason,
                classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                gap_ticks=f['gap'],best8=f['s8'],best24=f['s24'],current24=f['current24'],
                penetration_ticks=f['pen'],tail_ticks=f['tail']*6,body_ticks=f['body']*6))
    # Predeclared direct filters on the unchanged baseline, for attribution.
    ablations={'gap_6':replace(baseline,entry=replace(baseline.entry,gap=6)),
               'gap_9':replace(baseline,entry=replace(baseline.entry,gap=9)),
               'tail_1tick':replace(baseline,entry=replace(baseline.entry,tail=1/6)),
               'tail_2ticks':replace(baseline,entry=replace(baseline.entry,tail=1/3)),
               'slopes_50':replace(baseline,entry=replace(baseline.entry,slope8=50,slope24=50)),
               'penetration_2ticks':replace(baseline,entry=replace(baseline.entry,baseline=False,penetration_max=2))}
    attribution=[];attribution_uncertainty={}
    for name,p in ablations.items():
        signals=[f for f in features if quality_matches(f,p)]
        attribution_uncertainty[name]={}
        for part,period in parts.items():
            subset=[f for f in signals if f['session'] in period]
            attribution.append(dict(filter=name,period=part,**score(subset,period)))
            base_subset=[f for f in selections['baseline'] if f['session'] in period]
            attribution_uncertainty[name][part]=rate_bootstrap(base_subset,subset,period)
        if name=='gap_9':
            for f in signals:
                o=f['outcome']
                ledger.append(dict(rule='baseline_gap_9',session=f['session'],time=f['time'],bar=f['bar'],
                    direction=f['d'],reference_entry=f['entry'],classification=o.reason,
                    classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                    gap_ticks=f['gap'],best8=f['s8'],best24=f['s24'],current24=f['current24'],
                    penetration_ticks=f['pen'],tail_ticks=f['tail']*6,body_ticks=f['body']*6))
    uncertainty={}
    for part,period in parts.items():
        a=[f for f in selections['baseline'] if f['session'] in period]
        b=[f for f in selections['selected_candidate'] if f['session'] in period]
        uncertainty[part]=rate_bootstrap(a,b,period)
    # Independently reproduce the original comparator for the selected window.
    base=score(selections['baseline'],days)
    assert (base['signals'],base['successes'])==((240,179) if end_minute==540 else (469,342))
    assert all(390<=f['minute']<end_minute for f in features)
    base_later=score([f for f in selections['baseline'] if f['session'] in later],later)
    best_later=score([f for f in selections['selected_candidate'] if f['session'] in later],later)
    decision=('promising_research_candidate' if best_later['signals']>=20 and
              best_later['success_rate']>base_later['success_rate'] else 'no_later_period_improvement')
    record=dict(dataset=str(data),experiment=str(args.experiment),dataset_sha256=old['sha256'],engine_sha256=old['script_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        objective='Maximize percentage of independent entries reaching +6 ticks before -12 ticks.',
        entry_window='06:30 inclusive to '+args.entry_end+' exclusive in chart timestamps assumed Pacific local time',
        entry_end=args.entry_end,
        evaluation_end='14:00 session close; no bar/time horizon before then',
        outcomes='Success, failure or unresolved at session close. Levels classify entry quality, not actual exits.',
        mode='Independent signals; no position lock tied to classification barriers.',
        no_profit_ranking=True,no_cost_ranking=True,no_ema50=True,
        primary_denominator='All evaluated signals; unresolved reported separately and do not inflate success rate.',
        partitions=parts,coarse_rules=len(coarse),refined_rules=len(fine),
        selected_profile=selected,selected_rule=export_rule(names['selected_candidate']),
        decision=decision,bootstrap_rate_difference_percentage_points=uncertainty,
        baseline_filter_bootstrap_percentage_points=attribution_uncertainty,
        data_reuse='All dates were examined in earlier experiments. Later chronological checks are not a fresh holdout.',
        minimums='60/120/240 development signals and 8 active days; validation at least 20 signals and 3 active days.',
        assumptions=old['assumptions'])
    # Remove inherited P&L and position-lock descriptions from the new record.
    record['assumptions']=[a for a in record['assumptions'] if not a.startswith(('One position','Costs'))]
    engine.write_csv(out/'summary.csv',summary)
    engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'signals.csv',ledger)
    engine.write_csv(out/'baseline_filters.csv',attribution)
    engine.write_csv(out/'development_scan.csv',[
        dict(phase=phase,**asdict(p.entry),current24=p.current24,body_max=p.body_max,**s)
        for phase,items in [('coarse',coarse),('refined',fine)] for p,s in items])
    (out/'manifest.json').write_text(json.dumps(record,indent=2)+'\n')
    make_report(out,record,summary,attribution)
    print((out/'report.md').read_text())


def make_report(out,m,summary,attribution):
    get=lambda rule,period:next(s for s in summary if s['rule']==rule and s['period']==period)
    base=get('baseline','all_clean')
    gap=next(s for s in attribution if s['filter']=='gap_9' and s['period']=='all_clean')
    gap_later=next(s for s in attribution if s['filter']=='gap_9' and s['period']=='test')
    gap_dev=next(s for s in attribution if s['filter']=='gap_9' and s['period']=='development')
    gap_val=next(s for s in attribution if s['filter']=='gap_9' and s['period']=='validation')
    base_later=get('baseline','test')
    lines=['# EMA8 signal success-percentage study','',
        '**Entry quality only. No profit, trading-cost or winning-trade-count ranking.**','',
        'Each signal is evaluated independently, including overlapping opportunities. Reaching +1 range before -2 '+
        'ranges is a success label, not an assumed exit under the actual trading strategy.','',
        '- Six-tick MESZ26 bars: +6-tick success level, -12-tick failure level.',
        f"- Entries 06:30–{m['entry_end']} in chart timestamps assumed Pacific local time. Classification can continue until 14:00.",
        '- 8 and 24 EMAs only; close-reference entries; same 27 clean sessions and exclusions as previous studies.',
        '- Success percentage uses all signals as denominator; unresolved-at-close cases are shown separately.',
        '- Earlier results using a classification-based one-position lock differ slightly from independent signals. '+
        f"Independent signal baseline for this window is **{base['successes']}/{base['signals']} = {100*base['success_rate']:.2f}%**.",'',
        '## Selection procedure','',
        f"Tested {m['coarse_rules']:,} core rules and {m['refined_rules']:,} candle/context refinements on the 16 earlier development days.",
        'Core rules vary 8/24 spacing, both recent slopes, penetration, prior candle pattern, '+
        'new-extreme requirement, and one-tick near touches. Refinements vary rejection tails, body size, '+
        'current 8/24 slopes, and recent directional efficiency.',
        'Development profiles require 60, 120, or 240 signals across at least eight days. These are evidence '+
        'minimums, not count objectives. Within each tier rank by success percentage; a fourth profile ranks '+
        'by the Wilson lower confidence bound. Ties favor more evidence and simpler rules.',
        'Lock one candidate per profile, then choose the highest validation percentage with at least 20 signals '+
        'across three validation days. No thresholds are adjusted using the later check.',
        f"Validation selected **{m['selected_profile']}**. Later-period decision: **{m['decision']}**.",
        '**All dates have been examined previously. These are reused chronological checks, not a fresh holdout.**','',
        '| Period | Rule | Signals | Successes | Failures | Unresolved | Success % | Signals/day | Active days |',
        '|---|---|---:|---:|---:|---:|---:|---:|---:|']
    for part in ('development','validation','test','all_clean'):
        for s in summary:
            if s['period']!=part:continue
            lines.append(f"| {part} | {s['rule']} | {s['signals']} | {s['successes']} | {s['failures']} | {s['unresolved']} | {100*s['success_rate']:.2f} | {s['signals_per_day']:.2f} | {s['active_days']} |")
    lines+=['','## Simple changes to the existing baseline','',
        'These direct-filter comparisons were specified before scoring later days. They were not '+
        'eligible for automatic selection if they missed the predeclared evidence minimums. '+
        'Their percentages are descriptive hypotheses, not a second set of validated winners.','',
        '| Single change | All-days successes/signals | All-days % | Later successes/signals | Later % |',
        '|---|---:|---:|---:|---:|']
    for name in ('gap_6','gap_9','tail_1tick','tail_2ticks','slopes_50','penetration_2ticks'):
        a=next(s for s in attribution if s['filter']==name and s['period']=='all_clean')
        t=next(s for s in attribution if s['filter']==name and s['period']=='test')
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {100*a['success_rate']:.2f} | {t['successes']}/{t['signals']} | {100*t['success_rate']:.2f} |")
    gap_ci=m['baseline_filter_bootstrap_percentage_points']['gap_9']['all_clean']
    lines+=['',
        '**Nine-tick gap hypothesis:** keep the existing candle/slope/contact rules and test '+
        'increasing minimum 8/24 separation from four to nine ticks (2.25 price points). '+
        f"This filter produced {gap['successes']}/{gap['signals']} = {100*gap['success_rate']:.2f}% overall and "+
        f"{gap_later['successes']}/{gap_later['signals']} = {100*gap_later['success_rate']:.2f}% on later days, "+
        f"versus {100*base['success_rate']:.2f}% and {100*base_later['success_rate']:.2f}% for baseline. "+
        f"Frequency was {gap['signals_per_day']:.2f} signals/day overall.",
        f"Its development result was {gap_dev['successes']}/{gap_dev['signals']} = {100*gap_dev['success_rate']:.2f}%; "+
        f"validation was {gap_val['successes']}/{gap_val['signals']} = {100*gap_val['success_rate']:.2f}%. "+
        'This direct comparison is descriptive and does not establish a validated winning rule.',
        f"Paired all-day bootstrap interval for its percentage improvement: {gap_ci[0]:+.2f} to {gap_ci[1]:+.2f} points. "+
        'Compare this interval with zero before claiming a reliable improvement. No indicator changes were made.',
        '', '## Automatically selected candidate criteria','', '```json',json.dumps(m['selected_rule'],indent=2),'```','',
        'Long/short symmetric. `gap`, `penetration_max`, `near`, and `displacement` are ticks. '+
        '`tail` and `body_max` are fractions of the six-tick bar. `-999` disables a threshold. '+
        '`baseline=true` preserves the original half-tick penetration comparison.',
        'All candidates require trend-side close and a trend-colored or zero-body signal candle. '+
        '`strict` requires two countertrend candles preceded by two trend candles; `oneplus` requires '+
        '1–4 countertrend candles preceded by a trend candle; `mixed3` requires at least one countertrend '+
        'candle in the preceding three; `any` disables the prior-color filter.',
        'Slopes use the same best directional three-bar slope in the recent 0–6-bar window. '+
        '`current24` and `current8` refer to the current three-bar slopes. Efficiency is signed '+
        'eight-bar close displacement divided by total absolute close movement; zero disables that filter.','',
        '## Uncertainty and next step','']
    for part in ('all_clean','test'):
        ci=m['bootstrap_rate_difference_percentage_points'][part]
        lines.append(f"- {part}: paired day-bootstrap 95% interval for candidate-minus-baseline success percentage: {ci[0]:+.2f} to {ci[1]:+.2f} percentage points.")
    lines+=['','Overlapping labels are correlated; bootstrap resamples days. Wilson bounds in the CSV assume '+
        'independent Bernoulli observations and are only descriptive. Neither interval corrects for the full '+
        'multiple-testing/repeated-data-use process. Small high-percentage subsets can be unstable.',
        'No new untouched days are available in this export. A candidate that improves the later period is '+
        'a hypothesis for fresh data, not proof of the highest achievable success percentage.',
        'No indicator entry rules were changed. No inference is made about actual exit-strategy profitability.','',
        '## Reproduce','', '```bash',f"python3 tools/optimize_ema8_signal_quality.py --experiment {m['experiment']} --entry-end {m['entry_end']} --output {out}",
        '```','', 'Artifacts contain the rule lock, complete development scan, percentages/counts, daily '+
        'results, exact signal classifications, and one-filter baseline comparisons.']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    parser.add_argument('--entry-end',choices=('09:00','14:00'),default='09:00')
    parser.add_argument('--output',type=Path)
    run(parser.parse_args())
