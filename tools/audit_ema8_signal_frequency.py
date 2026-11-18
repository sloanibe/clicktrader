#!/usr/bin/env python3
"""Explain EMA8/EMA24 frequency differences; fixed-rule attribution, no fitting."""
import argparse
import csv
import hashlib
import json
from dataclasses import replace
from pathlib import Path

import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score


def run(args):
    old=json.loads((args.experiment/'manifest.json').read_text())
    path=Path(old['dataset'])
    assert hashlib.sha256(path.read_bytes()).hexdigest()==old['sha256']
    rows=engine.read_data(path);groups,audit=engine.classify_sessions(rows)
    days=old['eligible_sessions'];parts=old['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    fs=engine.make_features(rows,groups,set(days))
    base=engine.Rule(baseline=True)
    rules={'current':base,
           'one_to_four_countertrend':replace(base,pattern='oneplus'),
           'at_least_one_countertrend_in_prior_three':replace(base,pattern='mixed3'),
           'no_prior_candle_pattern':replace(base,pattern='any')}
    result=[];daily=[]
    for name,p in rules.items():
        sig=[f for f in fs if engine.matches(f,p)]
        for part,period in parts.items():
            result.append(dict(pattern=name,period=part,**score([f for f in sig if f['session'] in period],period)))
        for day in days:daily.append(dict(pattern=name,session=day,**score([f for f in sig if f['session']==day],[day])))
    # Neutral comparison: same-direction strict body, actual EMA contact,
    # strict trend-side close, same 8/24 order; no other signal filters.
    actual8=[f for f in fs if f['pen']>=0 and f['body']>0 and
             f['d']*(f['entry']-rows[f['i']]['e8'])>0]
    with (args.ema24/'features.csv').open() as f:raw24=list(csv.DictReader(f))
    m24=json.loads((args.ema24/'manifest.json').read_text())
    assert m24['dataset_sha256']==old['sha256'] and m24['eligible_sessions']==days
    actual24=[f for f in raw24 if float(f['pen'])>=0 and float(f['body'])>0]
    neutral={'actual_ema8_contact_and_recovery':len(actual8),
             'actual_ema24_contact_and_recovery':len(actual24),
             'conditions':'Current 8/24 direction; strictly matching body; actual contact; strict trend-side close. No slope/gap/prior-pattern/depth filter.'}
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    engine.write_csv(out/'pattern_comparison.csv',result);engine.write_csv(out/'daily.csv',daily)
    manifest=dict(dataset=str(path),dataset_sha256=old['sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        partitions=parts,entry_window='06:30–14:00 chart/Pacific local time',
        objective='Percentage of independent entries reaching +6 ticks before -12 ticks; no P&L ranking.',
        rules={n:vars(p) for n,p in rules.items()},neutral_contact_comparison=neutral,
        note='Fixed pattern comparisons; no threshold optimization. Same reused 27-day dataset; no fresh holdout.')
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    report=['# Why EMA8 prints fewer bounce signals','',
        'Fixed-rule diagnostic comparison on the same 27 clean MESZ26 days, 06:30–14:00. '+
        'Only the preceding candle pattern changes; all other EMA8 conditions remain.','',
        '| Prior-candle requirement | Period | Signals | Signals/day | Success % |',
        '|---|---|---:|---:|---:|']
    for part in ('all_clean','test'):
        for s in result:
            if s['period']==part:
                report.append(f"| {s['pattern']} | {part} | {s['signals']} | {s['signals_per_day']:.2f} | {100*s['success_rate']:.2f} |")
    report+=['',f"Neutral contact/recovery counts before other filters: EMA8 **{len(actual8)}**, EMA24 **{len(actual24)}**.",
        'This neutral comparison uses strict trend-colored bodies for both, actual contact, strict '+
        'trend-side close and current 8/24 order. Slope, spacing, exact preceding patterns and depth '+
        'limits are not applied. These are candidate events, not accepted strategy signals.',
        'The current EMA8 pattern is two trend-colored candles followed by two countertrend candles '+
        'before the signal. `one_to_four_countertrend` permits 1–4 consecutive countertrend candles '+
        'preceded by a trend candle. `at_least_one_countertrend_in_prior_three` permits a mixed pullback.',
        'Current EMA24 does not require preceding candle colors. Its slope/gap/contact requirements '+
        'also differ, so current signal counts do not isolate EMA speed.',
        'Independent success means +1 range before −2 ranges after the close. No actual exit or '+
        'position-occupancy assumptions are made. No indicator code changed. Previously examined '+
        'data; fixed-rule comparisons are descriptive rather than new out-of-sample evidence.','',
        '## Reproduce','', '```bash',
        f'python3 tools/audit_ema8_signal_frequency.py --output {out}','```']
    (out/'report.md').write_text('\n'.join(report)+'\n')
    print((out/'report.md').read_text())


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--ema24',type=Path,default=Path('analysis_output/ema24_signal_quality_full_day_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_frequency_audit_2026_11_11'))
    run(p.parse_args())
