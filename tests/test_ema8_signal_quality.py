"""The quality objective must use barrier labels, never simulated P&L."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from optimize_ema8_bounce import Outcome, Rule
from optimize_ema8_signal_quality import QualityRule, ranked, score, wilson


def signal(reason, ticks, session='day'):
    return dict(session=session,outcome=Outcome(100,reason,ticks))


class SignalQualityTests(unittest.TestCase):
    def test_profitable_unresolved_signal_is_not_target_success(self):
        stats=score([signal('TARGET',6),signal('SESSION_CLOSE',5)],['day'])
        self.assertEqual(stats['success_rate'],.5)
        self.assertEqual(stats['resolved_rate'],1)
        self.assertEqual(stats['unresolved'],1)

    def test_price_payoff_does_not_change_quality_score(self):
        a=[signal('TARGET',6),signal('STOP',-12),signal('SESSION_CLOSE',2)]
        b=[signal('TARGET',600),signal('STOP',-1),signal('SESSION_CLOSE',2000)]
        self.assertEqual(score(a,['day']),score(b,['day']))

    def test_independent_overlapping_labels_are_all_counted(self):
        stats=score([signal('TARGET',6),signal('STOP',-12)],['day'])
        self.assertEqual(stats['signals'],2)
        self.assertEqual(stats['success_rate'],.5)

    def test_percent_ranking_does_not_prefer_more_wins(self):
        a,b=QualityRule(Rule()),QualityRule(Rule(gap=6))
        def stats(n,w):return dict(signals=n,success_rate=w/n,active_days=8,wilson_low=wilson(w,n)[0])
        result=ranked([(a,stats(100,90)),(b,stats(1000,850))],60)
        self.assertEqual(result[0][0],a)

    def test_tiny_perfect_subset_fails_evidence_minimum(self):
        p=QualityRule(Rule())
        stats=dict(signals=10,success_rate=1,active_days=8,wilson_low=wilson(10,10)[0])
        self.assertEqual(ranked([(p,stats)],60),[])

    def test_concentrated_day_fails_evidence_minimum(self):
        p=QualityRule(Rule())
        stats=dict(signals=100,success_rate=.9,active_days=1,wilson_low=wilson(90,100)[0])
        self.assertEqual(ranked([(p,stats)],60),[])


if __name__=='__main__':unittest.main()
