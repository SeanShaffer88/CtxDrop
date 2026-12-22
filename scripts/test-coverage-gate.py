#!/usr/bin/env python3
"""Synthetic coverage-gate regression tests; no installed app or network required."""
import importlib.util
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("coverage_gate", Path(__file__).with_name("coverage-gate.py"))
gate = importlib.util.module_from_spec(spec)
spec.loader.exec_module(gate)


class GateTests(unittest.TestCase):
    FILE = "src/Test/Foo.cs"

    def test_project_delta_limit_is_one_percentage_point_exactly(self):
        old = {(self.FILE, i): i <= 70 for i in range(1, 101)}
        at_limit = {(self.FILE, i): i <= 69 for i in range(1, 101)}
        self.assertTrue(gate.compare(old, at_limit, {})["passed"])
        at_limit[(self.FILE, 69)] = False
        self.assertFalse(gate.compare(old, at_limit, {})["project_pass"])

    def test_patch_checks_executable_added_lines_not_comments_or_old_lines(self):
        old = {(self.FILE, i): True for i in range(1, 10)}
        head = old | {(self.FILE, i): i in (10, 12, 14) for i in range(10, 15)}
        at_limit = gate.compare(old, head, {self.FILE: [(10, 18)]})
        self.assertEqual({"covered": 3, "measured": 5, "applicable": True}, at_limit["patch"])
        self.assertTrue(at_limit["patch_pass"])
        head[self.FILE, 14] = False
        self.assertFalse(gate.compare(old, head, {self.FILE: [(10, 18)]})["patch_pass"])
        self.assertFalse(gate.compare(old, old, {self.FILE: [(70, 73)]})["patch"]["applicable"])

    def test_wholly_unmeasured_changed_source_is_refused(self):
        rows = {(self.FILE, 1): True}
        with self.assertRaisesRegex(ValueError, "missing from coverage"):
            gate.compare(rows, rows, {"src/Test/Other.cs": [(1, 2)]})

    def test_source_path_mapping_and_class_line_union(self):
        with tempfile.TemporaryDirectory() as tmp:
            checkout = Path(tmp)
            reports = []
            for i in range(4):
                report = checkout / f"{i}.xml"
                seen = i % 2
                report.write_text(f'''<?xml version="1.0" encoding="utf-8"?>
                <coverage timestamp="{i}" lines-valid="2" lines-covered="1">
                <sources><source>{checkout / "src" / "Test"}</source></sources>
                <packages><package><classes><class filename="Foo.cs"><methods>
                <method><lines><line number="990" hits="1"/></lines></method>
                </methods><lines><line number="1" hits="{seen}"/><line number="2" hits="{1-seen}"/></lines>
                </class></classes></package></packages></coverage>''', encoding="utf-8")
                reports.append(report)
            inventory = {self.FILE.casefold(): self.FILE}
            self.assertEqual({(self.FILE, 1): True, (self.FILE, 2): True},
                             gate.load_reports(reports, checkout, inventory))
            self.assertEqual(self.FILE, gate.source_name("Foo.cs", ["/_/src/Test"], checkout, inventory))
            with self.assertRaisesRegex(ValueError, "Exactly four"):
                gate.load_reports(reports[:3], checkout, inventory)
            with self.assertRaisesRegex(ValueError, "Duplicate"):
                gate.load_reports([reports[0], reports[0], reports[1], reports[2]], checkout, inventory)
            native = checkout / "native.xml"
            native.write_text(reports[1].read_text(encoding="utf-8").replace('timestamp="1"', 'timestamp="native"'), encoding="utf-8")
            self.assertEqual({(self.FILE, 1): True, (self.FILE, 2): True},
                             gate.load_reports([*reports, native], checkout, inventory, expected_count=5))
            with self.assertRaisesRegex(ValueError, "Duplicate"):
                gate.load_reports([*reports, reports[0]], checkout, inventory, expected_count=5)
            reports[0].write_text("<!DOCTYPE coverage><coverage />", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "five"):
                gate.load_reports(reports, checkout, inventory, expected_count=5)
            with self.assertRaisesRegex(ValueError, "DTD"):
                gate.load_reports(reports, checkout, inventory)
            reports[0].write_text('<coverage lines-valid="1" lines-covered="1" />', encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "totals"):
                gate.load_reports(reports, checkout, inventory)

    def test_renamed_production_name_and_ambiguous_source_refusal(self):
        other = "src/Else/Foo.cs"
        inventory = {self.FILE.casefold(): self.FILE, other.casefold(): other}
        with self.assertRaisesRegex(ValueError, "Ambiguous"):
            gate.source_name("Foo.cs", ["/_/src/Test", "/_/src/Else"], Path.cwd(), inventory)
        with self.assertRaisesRegex(ValueError, "non-versioned"):
            gate.source_name("/_/src/Test/Deleted.cs", [], Path.cwd(), inventory)


if __name__ == "__main__":
    unittest.main()
