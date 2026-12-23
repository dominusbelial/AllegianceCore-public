import importlib.util
import json
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from pathlib import Path

SPEC = importlib.util.spec_from_file_location("hit_location_table", Path(__file__).parents[1] / "hit-location-table.py")
TABLE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(TABLE)


def hit(place, damage=10.0, hull=5.0, **more):
    return {"hull": "Bomber", "hullId": 124, "model": "bom400", "parts": 3, "source": "gun", "place": place,
            "damage": damage, "hullDamage": hull, **more}


class HitLocationTableTests(unittest.TestCase):
    def run_table(self, lines, *options):
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder) / "hits.jsonl"
            log.write_text("\n".join(lines) + "\n", encoding="utf-8")
            out, err = StringIO(), StringIO()
            with redirect_stdout(out), redirect_stderr(err):
                code = TABLE.main([str(log), *options])
            return code, out.getvalue(), err.getvalue()

    def rows(self, text):
        return {line[2:22].strip(): line[22:].split() for line in text.splitlines()[2:] if line.startswith("  ")}

    def test_hits_share_and_average_per_part(self):
        lines = [json.dumps(h) for h in [
            hit("part", 10, 5, part=0, at=[0, 0, -9]), hit("part", 20, 15, part=0, at=[0, 0, -9]),
            hit("part", 30, 30, part=0, at=[5, 0, 0]), hit("part", 8, 8, part=2, at=[0, 0, 9], killed=True),
            hit("shield", 6, 0), hit("shield", 50, 20), hit("blast", 40, 40), hit("none", 1, 1)]]
        code, text, _ = self.run_table(lines, "--zones")
        self.assertEqual(code, 0)
        self.assertIn("8 hits, 4 on a part, 1 kills", text)
        rows = self.rows(text)
        self.assertEqual(rows["0"], ["3", "75.0%", "20.0", "16.7"])
        self.assertEqual(rows["1"], ["0", "0.0%", "0.0", "0.0"])        # nobody hit it: still shown
        self.assertEqual(rows["2"], ["1", "25.0%", "8.0", "8.0"])
        self.assertEqual(rows["shield"], ["2", "28.0", "10.0"])          # no share: not a place on the hull
        self.assertEqual(rows["broke through"], ["1", "50.0", "20.0"])
        self.assertEqual(rows["blast"], ["1", "40.0", "40.0"])
        self.assertIn("front 50%", text)

    def test_filters_and_broken_lines(self):
        lines = [json.dumps(hit("part", part=1)), json.dumps(hit("part", part=1, hull=1) | {"hull": "Scout", "hullId": 7}),
                 json.dumps(hit("part", part=0) | {"source": "collision"}), '{"tick":1,"hull":"Bom', '{"hull":"x"}']
        code, text, err = self.run_table(lines, "--hull", "bomb", "--source", "gun")
        self.assertEqual(code, 0)
        self.assertNotIn("Scout", text)
        self.assertIn("1 hits, 1 on a part", text)
        self.assertIn("2 unreadable", err)
        self.assertEqual(self.run_table(lines, "--hull", "nothing")[0], 1)


if __name__ == "__main__":
    unittest.main()
