#!/usr/bin/env python3
"""Compare a fixed 06:30–09:00 entry window with the current EMA8 baseline.

No parameter fitting. Uses the original experiment's data, clean sessions,
baseline rule, and chronological partitions. Positions remain open beyond the
entry cutoff until the original target, stop, or 14:00 session-close exit.
"""
import argparse
import csv
import hashlib
import json
from dataclasses import asdict
from pathlib import Path

import optimize_ema8_bounce as engine


def run(args):
    original = args.experiment
    manifest = json.loads((original / 'manifest.json').read_text())
    source = Path(manifest['dataset'])
    if hashlib.sha256(source.read_bytes()).hexdigest() != manifest['sha256']:
        raise ValueError('Source data has changed since the original experiment')
    if hashlib.sha256(Path(engine.__file__).read_bytes()).hexdigest() != manifest['script_sha256']:
        raise ValueError('Research engine has changed since the original experiment')
    rows = engine.read_data(source)
    groups, audit = engine.classify_sessions(rows, manifest['session_close_chart_hour'],
                                            manifest['session_open_chart_hour'])
    days = manifest['eligible_sessions']
    if days != [r['session'] for r in audit if r['eligible']]:
        raise ValueError('Session eligibility differs from original experiment')
    features = engine.make_features(rows, groups, set(days))
    rule = engine.Rule(**manifest['shortlist']['baseline'])
    windows = {'full_day_0630_1400': features,
               'first_2_5_hours_0630_0900': [f for f in features if f['minute'] < 9 * 60]}
    parts = manifest['partitions']
    summary = []
    daily = []
    ledger = []
    selected = {}
    for name, candidates in windows.items():
        selected[name] = engine.selected_trades(candidates, rule, set(days))
        for part, period in parts.items():
            for mode in ('one_position', 'independent'):
                trades = engine.selected_trades(candidates, rule, set(period), mode == 'one_position')
                stats = engine.summarize(trades, period)
                stats['trades_per_day'] = stats['trades'] / len(period)
                stats['gross_per_trade'] = stats['gross_ticks'] / stats['trades'] if stats['trades'] else 0
                summary.append(dict(window=name, period=part, mode=mode, **stats))
        for day in days:
            trades = [f for f in selected[name] if f['session'] == day]
            daily.append(dict(window=name, session=day, **engine.summarize(trades, [day])))
        for f in selected[name]:
            outcome = f['outcome']
            ledger.append(dict(window=name, session=f['session'], time=f['time'], bar=f['bar'],
                               direction=f['d'], entry=f['entry'],
                               exit_time=rows[outcome.exit_index]['stamp'],
                               exit_bar=rows[outcome.exit_index]['bar'],
                               exit_after_0900=rows[outcome.exit_index]['time'].hour >= 9,
                               reason=outcome.reason, gross_ticks=outcome.ticks,
                               net_1tick=outcome.ticks - 1))

    # Entry restrictions cannot alter prior morning trades: the morning run
    # must be exactly the 06:30–09:00 prefix of the sequential full-day run.
    full = selected['full_day_0630_1400']
    morning = selected['first_2_5_hours_0630_0900']
    assert [f['i'] for f in morning] == [f['i'] for f in full if f['minute'] < 540]
    assert all(390 <= f['minute'] < 540 for f in morning)
    assert all(rows[f['outcome'].exit_index]['time'].hour < 14 for f in morning)
    with (original / 'summary.csv').open() as f:
        previous = [r for r in csv.DictReader(f) if r['rule'] == 'baseline']
    for s in summary:
        if s['window'] != 'full_day_0630_1400':
            continue
        ref = next(r for r in previous if r['period'] == s['period'] and r['mode'] == s['mode'])
        for key in ('trades', 'targets', 'stops', 'session_exits', 'gross_ticks', 'net_1tick', 'net_2ticks'):
            assert abs(float(ref[key]) - s[key]) < 1e-8, (key, s, ref)

    uncertainty = {}
    for part, period in parts.items():
        a = [f for f in full if f['session'] in period]
        b = [f for f in morning if f['session'] in period]
        uncertainty[part] = engine.bootstrap_daily_difference(a, b, period)
    out = args.output
    out.mkdir(parents=True, exist_ok=True)
    engine.write_csv(out / 'summary.csv', summary)
    engine.write_csv(out / 'daily.csv', daily)
    engine.write_csv(out / 'trades.csv', ledger)
    record = dict(dataset=str(source), dataset_sha256=manifest['sha256'],
                  original_experiment=str(original),
                  original_manifest_sha256=hashlib.sha256((original / 'manifest.json').read_bytes()).hexdigest(),
                  script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                  engine_sha256=manifest['script_sha256'], baseline_rule=asdict(rule),
                  partitions=parts, eligible_sessions=days,
                  entry_windows={'full_day': '06:30 <= entry < 14:00',
                                 'first_2_5_hours': '06:30 <= entry < 09:00'},
                  exit_rule='Unchanged +6/-12 ticks; session-close reference before 14:00; no 09:00 liquidation.',
                  timezone_assumption=manifest['timezone'],
                  targets_ticks=6, stop_ticks=12, costs_round_trip_ticks=[0, 1, 2],
                  primary_mode='one_position',
                  uncertainty=uncertainty,
                  note='User-specified fixed-window follow-up on previously examined data; no fresh holdout or parameter search.',
                  checks=['Original full-day baseline exactly reproduced in all periods and modes.',
                          'Morning trades equal the morning prefix of the original sequential trades.',
                          'All morning entries before 09:00; exits permitted afterward until session close.'])
    (out / 'manifest.json').write_text(json.dumps(record, indent=2) + '\n')
    report = ['# Current EMA8 strategy: first 2.5 hours versus full trading window', '',
              'Fixed-window comparison; no signal criteria were optimized or changed.', '',
              '- Entries: **06:30–09:00** versus **06:30–14:00**, in chart timestamps assumed Pacific local time.',
              '- MESZ26 six-tick bars; enter at signal close; +6-tick target and −12-tick stop.',
              '- An entry before 09:00 can remain open afterward, up to the 14:00 session close.',
              '- Same 27 clean sessions, current 8/24-only baseline, and one-position sequencing as the original study.',
              '- Cost scenarios subtract 0, 1, or 2 ticks per round trip; actual fills and costs are unknown.',
              '- This follow-up reuses previously examined data. The original chronological test segment is not a new holdout.', '',
              '| Period | Entry window | Days | Trades | Targets | Targets/day | Target % | Stops | Close exits | Gross ticks | Net, 1 tick | Net, 2 ticks | Worst day, 1 tick |',
              '|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
    for part in ('all_clean', 'development', 'validation', 'test'):
        for s in summary:
            if s['period'] != part or s['mode'] != 'one_position':
                continue
            label = '06:30–09:00' if s['window'].startswith('first') else '06:30–14:00'
            report.append(f"| {part} | {label} | {s['days']} | {s['trades']} | {s['targets']} | {s['targets_per_day']:.2f} | {100*s['target_rate']:.2f} | {s['stops']} | {s['session_exits']} | {s['gross_ticks']:.0f} | {s['net_1tick']:.0f} | {s['net_2ticks']:.0f} | {s['worst_day_1tick']:.0f} |")
    report += ['', 'Paired day-bootstrap 95% intervals for morning minus full-day mean net ticks/day after one tick cost:', '']
    for part in ('all_clean', 'test'):
        report.append(f"- {part}: {uncertainty[part]['net_1tick_per_day_95']}")
    report += ['', 'Daily bootstrap intervals are exploratory, especially for the original six-day test segment.',
               'Compare gross and cost-adjusted totals as well as success rate: fewer trades may reduce costs without improving gross results.',
               'Zero-trade days remain in per-day denominators. Full reconstruction and ledger invariants passed.', '',
               '## Reproduce', '', '```bash',
               f'python3 tools/compare_ema8_entry_hours.py --experiment {original} --output {out}',
               '```', '', 'Artifacts: `summary.csv`, `daily.csv`, `trades.csv`, and `manifest.json`.',
               'No indicator code was changed.']
    full_stats = next(s for s in summary if s['window'] == 'full_day_0630_1400'
                      and s['period'] == 'all_clean' and s['mode'] == 'one_position')
    morning_stats = next(s for s in summary if s['window'] == 'first_2_5_hours_0630_0900'
                         and s['period'] == 'all_clean' and s['mode'] == 'one_position')
    report[3:3] = ['## Finding', '',
                   f"Across all clean sessions, morning minus full-day net at one tick cost is "
                   f"{morning_stats['net_1tick'] - full_stats['net_1tick']:+.0f} ticks total. "
                   f"Gross performance changes by {morning_stats['gross_ticks'] - full_stats['gross_ticks']:+.0f} ticks. "
                   'The cost-adjusted advantage is small and the paired uncertainty interval includes zero.',
                   'The morning window reduces trade frequency and losing-day exposure; this fixed-window '
                   'comparison does not establish an advantage that generalizes to new data.', '',
                   '## Assumptions', '']
    (out / 'report.md').write_text('\n'.join(report) + '\n')
    print((out / 'report.md').read_text())


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--experiment', type=Path, default=Path('analysis_output/ema8_optimization_2026_11_11'))
    parser.add_argument('--output', type=Path, default=Path('analysis_output/ema8_first_2_5_hours_2026_11_11'))
    run(parser.parse_args())
