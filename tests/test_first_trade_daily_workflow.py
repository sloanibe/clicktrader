"""Daily workflow completeness, idempotence, revisions and frozen cohorts."""
import json
import sys
import tempfile
import unittest
from datetime import datetime
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from run_first_trade_daily import select_days,merge_history,summarize,phase_for,load_protocol,first_entry


def record(day='2026-11-12',profile='combined_waiting_v1',classification='TARGET'):
    return dict(protocol_id='v1',protocol_sha256='p',contract='MESZ26',session=day,profile=profile,
        phase='forward_frozen_rules',traded='no' if classification == 'NO_TRADE' else 'yes',
        entry_time=day+' 07:00:00' if classification != 'NO_TRADE' else '',entry_bar='1',direction='1',
        entry_price='100',sources='8',classification=classification,outcome_time=day+' 07:01:00',
        outcome_bar='2',session_close_ticks='',source_export='one.csv',source_sha256='a',
        first_recorded_utc='first',last_recorded_utc='first')


class DailyWorkflowTests(unittest.TestCase):
    def test_invalid_latest_day_does_not_fall_back_to_yesterday(self):
        rows = [dict(session=d,time=datetime.fromisoformat(d+' 07:00')) for d in ('2026-11-11','2026-11-12')]
        audit = [dict(session='2026-11-11',eligible=True,reasons=''),dict(session='2026-11-12',eligible=False,reasons='partial_end')]
        with self.assertRaisesRegex(ValueError,'incomplete'):
            select_days(rows,audit)

    def test_overnight_only_next_session_is_not_a_completed_trade_date(self):
        rows = [dict(session='2026-11-11',time=datetime.fromisoformat('2026-11-11 13:59')),
                dict(session='2026-11-12',time=datetime.fromisoformat('2026-11-11 17:00'))]
        audit = [dict(session='2026-11-11',eligible=True,reasons=''),dict(session='2026-11-12',eligible=False,reasons='partial_end')]
        self.assertEqual(select_days(rows,audit),['2026-11-11'])
        with self.assertRaisesRegex(ValueError,'absent'):
            select_days(rows,audit,'2026-11-12')

    def test_same_export_rerun_is_idempotent(self):
        rows,_,_ = merge_history([],[record()])
        duplicate = record()
        duplicate['last_recorded_utc'] = 'later'
        updated,revisions,counts = merge_history(rows,[duplicate])
        self.assertEqual(updated,rows)
        self.assertEqual(revisions,[])
        self.assertEqual(counts['unchanged'],1)

    def test_overlapping_export_and_bar_renumbering_do_not_add_a_trade(self):
        old = record()
        new = dict(old,source_sha256='b',source_export='two.csv',entry_bar='100',outcome_bar='101',last_recorded_utc='later')
        rows,revisions,counts = merge_history([old],[new])
        self.assertEqual(len(rows),1)
        self.assertEqual(revisions,[])
        self.assertEqual(counts['provenance_updated'],1)
        self.assertEqual(rows[0]['first_recorded_utc'],'first')

    def test_changed_result_is_versioned_in_revision_log(self):
        old,new = record(),record(classification='STOP')
        new['source_sha256'] = 'b'
        rows,revisions,counts = merge_history([old],[new])
        self.assertEqual(rows[0]['classification'],'STOP')
        self.assertEqual(counts['revised'],1)
        self.assertEqual(json.loads(revisions[0]['old_record'])['classification'],'TARGET')

    def test_duplicate_prior_ledger_keys_are_rejected(self):
        with self.assertRaisesRegex(ValueError,'Duplicate'):
            merge_history([record(),record()],[])

    def test_unresolved_and_no_trade_denominators(self):
        rs = [record('2026-11-12'),record('2026-11-13',classification='SESSION_CLOSE'),
              record('2026-11-16',classification='NO_TRADE')]
        s = summarize(rs)[0]
        self.assertEqual((s['traded_days'],s['wins'],s['unresolved'],s['skipped_days']),(2,1,1,1))
        self.assertEqual(s['success_percent'],50)

    def test_historical_and_forward_cohorts_remain_separate(self):
        p = dict(research_history_end='2026-11-11',created_utc='2026-11-12T07:00:00+00:00',timezone='America/Los_Angeles')
        self.assertEqual(phase_for('2026-11-11',p),'historical_replay')
        self.assertEqual(phase_for('2026-11-12',p),'forward_frozen_rules')
        p['created_utc'] = '2026-11-13T07:00:00+00:00'
        self.assertEqual(phase_for('2026-11-12',p),'post_research_replay')

    def test_frozen_protocol_rejects_unplanned_target_change(self):
        p = dict(schema_version=1,tick_size=.25,range_ticks=6,target_ticks=8,failure_ticks=12)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory)/'protocol.json'
            path.write_text(json.dumps(p))
            with self.assertRaisesRegex(ValueError,'frozen'):
                load_protocol(path)

    def test_no_qualifying_event_is_not_an_invalid_session(self):
        self.assertEqual(first_entry([],{},{}),(None,''))


if __name__ == '__main__':
    unittest.main()
