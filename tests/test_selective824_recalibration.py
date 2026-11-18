"""Coverage, weighting, causal indicators and holdout isolation for selective824."""
import sys
import unittest
from datetime import datetime
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
import recalibrate_selective824 as study
import optimize_ema8_bounce as engine
import study_ema8_rsi as rsi


class SelectiveRecalibrationTests(unittest.TestCase):
    def sample(self):
        days=[f'2026-10-{i:02}' for i in range(1,11)]
        events=[];a=b=0
        for k,day in enumerate(days):
            for family in (0,1):
                for z in range(4):
                    bit=1<<len(events)
                    if family==0:a|=bit
                    else:b|=bit
                    wins=(4 if k<5 else 2) if family==0 else (2 if k<5 else 3)
                    events.append(dict(session=day,win=z<wins))
        legs=[study.Leg(1,fast=0),study.Leg(1,fast=40)]
        return days,events,legs,[a,b]

    def test_today_session_excludes_previous_evening_too(self):
        rows=[dict(time=datetime.fromisoformat(t)) for t in
            ('2026-11-11 13:59:59','2026-11-11 15:00:00','2026-11-12 06:45:00')]
        self.assertEqual(study.calibration_rows(rows,'2026-11-12'),rows[:1])

    def test_recent_weight_changes_choice(self):
        days,events,legs,masks=self.sample()
        self.assertEqual(study.select_pair(events,days,legs,[study.Leg(2)],masks,[0],1)[0],0)
        self.assertEqual(study.select_pair(events,days,legs,[study.Leg(2)],masks,[0],3)[0],1)

    def test_future_outcomes_cannot_change_prior_selection(self):
        days,events,legs,masks=self.sample()
        expected=study.select_pair(events,days[:8],legs,[study.Leg(2)],masks,[0],3)
        for e in events:
            if e['session'] not in days[:8]:e['win']=not e['win']
        self.assertEqual(study.select_pair(events,days[:8],legs,[study.Leg(2)],masks,[0],3),expected)

    def test_high_rate_candidate_cannot_skip_a_day(self):
        days,events,legs,masks=self.sample()
        full=(1<<len(events))-1
        skip=sum(1<<i for i,e in enumerate(events) if e['session']!=days[0] and e['win'])
        i,_,_=study.select_pair(events,days,legs,[study.Leg(2)],[skip,full],[0])
        self.assertEqual(i,1)

    def test_no_feasible_coverage_is_an_error(self):
        days,events,legs,masks=self.sample()
        skip=sum(1<<i for i,e in enumerate(events) if e['session']!=days[0])
        with self.assertRaisesRegex(ValueError,'at-least-one'):
            study.select_pair(events,days,legs,[study.Leg(2)],[skip,skip],[0])

    def test_sources_union_counts_bar_once(self):
        days,events,legs,masks=self.sample()
        full=(1<<len(events))-1
        i,j,_=study.select_pair(events,days,legs,[study.Leg(2)],[full,0],[full])
        self.assertEqual(i,0)
        self.assertEqual((full|full).bit_count(),len(events))

    def test_rsi_uses_only_current_and_previous_closes(self):
        closes=[100+(i%7)-i*.01 for i in range(100)]
        full=rsi.wilder_rsi(closes,28)
        prefix=rsi.wilder_rsi(closes[:70],28)
        self.assertEqual(full[:70],prefix)

    def test_long_short_rsi_confirmation_is_symmetric(self):
        closes=[100+i*.2+(i%5) for i in range(100)]
        long=rsi.wilder_rsi(closes,28);short=rsi.wilder_rsi([-v for v in closes],28)
        for a,b in zip(long[28:],short[28:]):self.assertAlmostEqual(a,100-b,places=12)

    def test_selected_rsi_threshold_is_inclusive(self):
        self.assertTrue(study.confirms({'r28':60},'r28_60_level'))
        self.assertFalse(study.confirms({'r28':59.99},'r28_60_level'))

    def test_selected_current_slope_gate_retains_baseline_source(self):
        p=study.Leg(1,fast=40,confirmation='r28_60_level')
        e=dict(sources=1,gap=11,slow=10,fast=40,tail=0,body=6,r28=60)
        self.assertTrue(study.accepts(e,p))
        self.assertFalse(study.accepts(dict(e,fast=39.99),p))
        self.assertFalse(study.accepts(dict(e,sources=2),p))
        self.assertFalse(study.accepts(dict(e,gap=10.99),p))

    def test_entry_extrema_are_not_success_labels(self):
        rows=[dict(o=100,h=110,l=90,c=100),dict(o=100,h=101,l=99,c=100.5)]
        self.assertEqual(engine.evaluate_outcome(rows,0,1,1).reason,'SESSION_CLOSE')

    def test_success_can_happen_after_more_than_twelve_bars(self):
        rows=[dict(o=100,h=101,l=99,c=100) for _ in range(20)]
        rows[-1]=dict(o=100,h=101.5,l=99,c=101.5)
        self.assertEqual(engine.evaluate_outcome(rows,0,1,19).reason,'TARGET')

    def test_remaining_position_is_reported_at_close(self):
        rows=[dict(o=100,h=101,l=99,c=100),dict(o=100,h=101,l=99,c=100.5)]
        o=engine.evaluate_outcome(rows,0,1,1)
        self.assertEqual((o.reason,o.ticks),('SESSION_CLOSE',2))


if __name__=='__main__':unittest.main()
