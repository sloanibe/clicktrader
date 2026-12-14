"""Generate an independent V2 reference and a blind review of V2 and excluded V1 pins."""
import json
from collections import Counter
from pathlib import Path

from study import DATA, HERE, load, collect, matches, annotate, replay, write

OUT = HERE.parents[1] / 'analysis_output/mesz26_pinbar_v2'


def reference(bars):
    candidates, _ = collect(bars)
    prior = [p for p in candidates if matches(p)]
    annotate(bars, prior)
    kept = []
    for n, p in enumerate(prior, 1):
        reason = []
        if p['air'] < 4:
            reason.append('wick clearance below 4 ticks')
        if p['slow'] < 55:
            reason.append('24 EMA slope below 55°')
        p.update(v1=n, reason=' and '.join(reason))
        if not reason:
            kept.append(p)
    annotate(bars, kept)
    until = -1
    blocker = ''
    for n, p in enumerate(kept, 1):
        i = p['index'] - bars[0].idx
        end, status, ticks = replay(bars, i, exit_cost=2)
        p.update(pin=n, accepted=p['index'] >= until, end=end, status=status, ticks=ticks,
                 exit_time=bars[end-bars[0].idx].time if ticks is not None else '',
                 blocked_by=blocker if p['index'] < until else '')
        if p['accepted']:
            until = end
            blocker = 'P'+str(n)
    return prior, kept


def main():
    bars = load(DATA/'MESZ26_7tick_displacement_bars.csv')
    prior, kept = reference(bars)
    OUT.mkdir(parents=True, exist_ok=True)
    write(OUT/'reference.csv', kept)
    mapping = []
    for p in prior:
        i = p['index'] - bars[0].idx
        mapping.append(dict(V1='P'+str(p['v1']), V2='P'+str(p['pin']) if 'pin' in p else '',
                            time=p['time'], side=p['side'], air=p['air'], slope24=p['slow'],
                            excluded=p['reason'], blocked_by=p.get('blocked_by','')))
        if p['reason']:
            end, status, ticks = replay(bars, i, exit_cost=2)
            p.update(status=status, ticks=ticks, exit_time=bars[end-bars[0].idx].time if ticks is not None else '')
        p['bars'] = [[b.time[11:], b.o, b.h, b.l, b.c, round(b.fast,3), round(b.slow,3)]
                     for b in bars[i-21:i+1]]
    write(OUT/'v1_to_v2.csv', mapping)
    html = (HERE/'review.html').read_text().replace('__PINS__',json.dumps(prior,separators=(',',':')))
    (OUT/'review.html').write_text(html)
    print(len(kept), 'pins,', sum(p['accepted'] for p in kept), 'visible,',
          Counter(p['reason'] for p in prior))


if __name__ == '__main__':
    main()
