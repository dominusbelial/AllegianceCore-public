import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('conquest_baseline', ROOT / 'conquest-baseline.py')
baseline = importlib.util.module_from_spec(spec)
spec.loader.exec_module(baseline)
MATCH = {'id': 'm', 'map': 'm2xspiderw.igc', 'seed': 1, 'size': 'Small', 'races': [25, 3]}


def commit(t, side, station, finale=False):
    line = (f'[strike] side={side} finale commit required=2 target=station#{station} sector=3' if finale
            else f'[strike] side={side} wave=1 commit members=3 target=station#{station} sector=3')
    return {'kind': 'bot', 't': t, 'line': line}


def lost(t, station, side, by, how='destroyed'):
    return {'kind': 'station-lost', 'how': how, 't': t, 'station': station, 'side': side, 'bySide': by}


def end(t, how='time limit', rule='runner cap', game_over=None):
    return {'kind': 'end', 't': t, 'wall': t, 'botCpuSeconds': 10.0, 'decisionCpuMs': 500.0, 'how': how, 'rule': rule, 'gameOver': game_over}


CONFIG = {'kind': 'config', 'bots': [5, 5]}


def row(match, ended='time limit', strikes=0, **more):
    base = dict.fromkeys(baseline.COLUMNS, 0)
    base.update(match=match, ended=ended, length_s=100, strikes=strikes, first_strike_s='')
    base.update(more)
    return base


class ConquestBaselineTests(unittest.TestCase):
    def test_a_strike_succeeds_only_when_its_side_takes_its_target_in_time(self):
        events = [commit(100, 0, 7), lost(200, 7, 1, 0),           # taken by the striking side
                  commit(1000, 0, 8), lost(1400, 8, 1, 0),         # 400 s later: not this strike
                  commit(2000, 1, 9, finale=True), lost(2050, 9, 0, 0),   # someone else took it
                  {'kind': 'bot', 't': 2100, 'line': '[strike] side=1 wave=2 abort target=station#9 sector=3'}]
        launched, failed, still_open, aborted = baseline.strikes(events, 2400, True)
        self.assertEqual(([100, 1000, 2000], 2, 0, 1), (launched, failed, still_open, aborted))

    def test_the_next_wave_of_the_same_side_closes_a_strike(self):
        events = [commit(100, 0, 7), commit(150, 1, 3), commit(200, 0, 7), lost(250, 7, 1, 0)]
        self.assertEqual(2, baseline.strikes(events, 2400, True)[1])   # waves 1 (side 0) and 1 (side 1)

    def test_a_strike_cut_off_by_the_cap_is_neither_won_nor_failed(self):
        events = [commit(2300, 0, 7)]
        self.assertEqual((0, 1), baseline.strikes(events, 2400, True)[1:3])
        self.assertEqual((1, 0), baseline.strikes(events, 2400, False)[1:3])   # the game itself ended: failed

    def test_row_counts_bases_ships_and_drones_apart(self):
        ship = {'kind': 'ship-lost', 't': 50, 'side': 0, 'pod': False, 'drone': False}
        hit = {'kind': 'station-hit', 't': 90.4, 'station': 7, 'side': 1, 'attackerSide': 0}
        events = [CONFIG, ship, dict(ship, side=1), dict(ship, pod=True), dict(ship, drone=True), hit, dict(hit, t=95),
                  commit(80, 0, 7), lost(100, 7, 1, 0), end(110, 'conquest', 'last restart base', '... iSideWinner=0, 10 peer(s)'),
                  dict(ship, t=500)]                               # the next match on the same host
        r = baseline.summarize(MATCH, 'Fast', events)
        self.assertEqual(('conquest', '0', 110, 80, 1, 0, 90, 1, 1, 2, 1, 1, 1),
                         tuple(r[k] for k in ('ended', 'winner', 'length_s', 'first_strike_s', 'strikes', 'strikes_failed',
                                              'first_station_hit_s', 'stations_attacked', 'stations_lost', 'ships_lost',
                                              'ships_lost_side0', 'ships_lost_side1', 'drones_lost')))
        self.assertEqual(9.09, r['bot_cpu_ms_per_pilot_s'])

    def test_a_match_without_a_result_is_reported_and_not_averaged(self):
        r = baseline.summarize(MATCH, 'Fast', [CONFIG, {'kind': 'failed', 'error': 'Bots stopped'}])
        self.assertEqual(('failed', 'Bots stopped'), (r['ended'], r['error']))
        self.assertEqual([], baseline.paired([row('m')], [r], 'strikes', 100))

    def test_statistics_match_known_values(self):
        self.assertAlmostEqual(2.262, baseline.t_quantile(.975, 9), 3)
        self.assertAlmostEqual(12.706, baseline.t_quantile(.975, 1), 2)
        self.assertAlmostEqual(.0286, baseline.fisher_p(0, 4, 4, 4), 4)
        self.assertEqual(3, baseline.conquests_needed(0, 16, 8))   # 3 of 8 against 0 of 16: p = 0.028
        self.assertIsNone(baseline.conquests_needed(16, 16, 8))

    def test_compare_flags_only_changes_larger_than_the_spread(self):
        base = [row(str(i), strikes=i % 3) for i in range(8)]
        better = [row(str(i), 'conquest', strikes=i % 3 + 5 + i % 2) for i in range(8)]
        text = baseline.compare(base, better, 100)
        self.assertIn('| Matches ended by conquest | 0 of 8 | 8 of 8 | +100 points | yes', text)
        self.assertIn('| Matches with a strike | 5 of 8 | 8 of 8 | +38 points | no', text)
        self.assertRegex(text, r'Strikes launched .*\+5\.5 \| yes')
        self.assertRegex(baseline.compare(base, base, 100), r'Strikes launched .*\+0\.0 \| no')

    def test_a_shift_of_a_whole_pass_is_not_taken_for_an_effect(self):
        first = [row(str(i), bot_cpu_ms_per_pilot_s=10 + i) for i in range(8)]
        second = [{**r, 'pass': 2, 'bot_cpu_ms_per_pilot_s': r['bot_cpu_ms_per_pilot_s'] + 2} for r in first]
        self.assertRegex(baseline.spread(first, second, 100), r'Bot processor time.*\| 2\.0 \(')
        self.assertRegex(baseline.spread(first, second, 100), r'Match length.*\| never varied \|')
        new = [{**r, 'bot_cpu_ms_per_pilot_s': r['bot_cpu_ms_per_pilot_s'] + 1.5} for r in second]
        self.assertRegex(baseline.compare(first + second, second, 100), r'Bot processor time.*\| no \(needs 2\.0\)')
        self.assertRegex(baseline.compare(first + second, new, 100), r'Bot processor time.*\| yes \(needs 2\.0\)')

    def test_the_committed_set_loads_and_has_both_sizes(self):
        plan = baseline.load_set(baseline.DEFAULT_SET)
        self.assertLessEqual({'Small', 'Medium'}, {m['size'] for m in plan['matches']})

    def test_report_rebuilds_the_csv_from_saved_events(self):
        with tempfile.TemporaryDirectory() as directory:
            for number in (1, 2):
                for match in ('a', 'b', 'c'):
                    path = Path(directory) / f'pass{number}' / match
                    path.mkdir(parents=True)
                    events = [CONFIG, commit(50 * number, 0, 7), end(400)]
                    (path / 'events.jsonl').write_text('\n'.join(map(json.dumps, events)))
                (path.parent / 'set.json').write_text(json.dumps({'capSeconds': 400, 'speed': 'Fast', 'matches': [dict(MATCH, id=i) for i in 'abc']}))
            text = baseline.report([Path(directory) / 'pass1', Path(directory) / 'pass2'])
            self.assertEqual(3, len(baseline.read_csv(Path(directory) / 'pass1/matches.csv')))
        self.assertIn('| First strike, s (none = the cap) | 50.0 | 100.0 | +50.0 |', text)

    def test_run_refuses_duplicate_match_ids(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'set.json'
            path.write_text(json.dumps({'capSeconds': 1, 'speed': 'Fast', 'parallel': 1, 'matches': [MATCH, MATCH]}))
            with self.assertRaises(ValueError):
                baseline.load_set(path)


if __name__ == '__main__':
    unittest.main()
