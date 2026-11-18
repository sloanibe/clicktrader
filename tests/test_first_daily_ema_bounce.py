"""First-event causality, one-trade limits, deduplication and day coverage."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from compare_ema8_failure_distances import BarrierResult
from study_first_daily_ema_bounce import (Filter,Policy,filter_matches,first_choices,
    combine_first,support_stats,choose_policy,choose_before_day,daily_score,qualified_sources)


class FirstDailyTests(unittest.TestCase):
    def test_first_qualifying_event_instead_of_best_later_event(self):
        events = [dict(event_id=i,session='d',minute=390+i,quality=i,
                       outcome=BarrierResult(i,'STOP' if i == 0 else 'TARGET')) for i in range(3)]
        self.assertEqual(first_choices(events,{0,1,2},390,840,['d']),(0,))
        self.assertEqual(first_choices(events,{1,2},390,840,['d']),(1,))

    def test_window_boundaries_skip_days_and_equal_timestamp_order(self):
        events = [dict(event_id=0,session='a',minute=390,time='06:30:00'),
                  dict(event_id=1,session='a',minute=390,time='06:30:00'),
                  dict(event_id=2,session='b',minute=840,time='14:00:00')]
        self.assertEqual(first_choices(events,{0,1,2},390,840,['a','b']),(0,-1))
        self.assertEqual(first_choices(events,{0,1,2},391,840,['a','b']),(-1,-1))

    def test_combining_sources_deduplicates_same_event(self):
        self.assertEqual(combine_first((2,4,-1,-1),(2,3,5,-1)),(2,3,5,-1))

    def test_each_leg_retains_its_own_window_in_composite(self):
        p = Policy('a','b',405,840,'either',420,840)
        e = dict(event_id=0,minute=410)
        self.assertEqual(qualified_sources(e,p,dict(a={0}),dict(b={0})),'8')
        e['minute'] = 425
        self.assertEqual(qualified_sources(e,p,dict(a={0}),dict(b={0})),'8+24')

    def test_confirmations_gap_and_source_membership(self):
        e = dict(event_id=0,sources=['8'],f8=dict(gap=6),f24=None)
        passes = dict(a=[True],b=[False],c=[True])
        p = Filter('two',('a','b','c'),gap8=6,required=2)
        self.assertTrue(filter_matches(e,'8',p,passes))
        self.assertFalse(filter_matches(e,'24',p,passes))
        self.assertFalse(filter_matches(e,'8',Filter('all',('a','b','c')),passes))
        self.assertFalse(filter_matches(e,'8',Filter('off',disabled=True),passes))

    def test_skipped_days_and_unresolved_are_distinct_denominators(self):
        sig = [dict(session='a',minute=400,qualified_sources='8+24',outcome=BarrierResult(0,'TARGET')),
               dict(session='b',minute=500,qualified_sources='24',outcome=BarrierResult(1,'SESSION_CLOSE'))]
        s = daily_score(sig,['a','b','c'])
        self.assertEqual(s['signals'],2)
        self.assertEqual(s['success_rate'],.5)
        self.assertEqual(s['unresolved'],1)
        self.assertEqual(s['skipped_days'],1)
        self.assertEqual(s['first_from_both']+s['first_from8']+s['first_from24'],2)

    def test_validation_selection_ignores_later_outcomes(self):
        events = [dict(outcome=BarrierResult(i,'TARGET' if i%2 else 'STOP')) for i in range(8)]
        policies = [Policy('base','base'),Policy('quality','base')]
        fa = dict(base=Filter('base'),quality=Filter('quality',('confirmation',)))
        fb = dict(base=Filter('base'))
        schedules = [(0,2,4,6),(1,3,5,7)]
        a,locka = choose_policy([0,1],policies,schedules,events,[0,1],[2],1,1,0,fa,fb)
        events[7]['outcome'] = BarrierResult(0,'STOP')
        b,lockb = choose_policy([0,1],policies,schedules,events,[0,1],[2],1,1,0,fa,fb)
        self.assertEqual(a,1)
        self.assertEqual((a,locka),(b,lockb))

    def test_walkforward_choice_cannot_read_current_day_result(self):
        events = [dict(outcome=BarrierResult(i,'TARGET' if i%2 else 'STOP')) for i in range(24)]
        policies = [Policy('base','base'),Policy('quality','base')]
        fa = dict(base=Filter('base'),quality=Filter('quality',('confirmation',)))
        fb = dict(base=Filter('base'))
        schedules = [tuple(2*i for i in range(12)),tuple(2*i+1 for i in range(12))]
        before = choose_before_day([0,1],policies,schedules,events,10,.7,fa,fb)
        for e in events[20:]:
            e['outcome'] = BarrierResult(0,'STOP')
        after = choose_before_day([0,1],policies,schedules,events,10,.7,fa,fb)
        self.assertEqual(before,(1,7))
        self.assertEqual(before,after)

    def test_support_counts_only_one_non_skipped_entry_per_schedule_day(self):
        events = [dict(outcome=BarrierResult(0,'TARGET')),dict(outcome=BarrierResult(1,'STOP'))]
        s = support_stats((-1,0,1,-1),range(4),events)
        self.assertEqual((s['trades'],s['wins'],s['rate']),(2,1,.5))


if __name__ == '__main__':
    unittest.main()
