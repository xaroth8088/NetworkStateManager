import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("coverage_report", Path(__file__).with_name("coverage-report.py"))
coverage = importlib.util.module_from_spec(spec)
spec.loader.exec_module(coverage)


class CoverageEvidenceTests(unittest.TestCase):
    def report(self, folder, name, hits, assembly="NetworkStateManager", source="Assets/Runtime/Example.cs"):
        path = Path(folder) / name
        path.write_text(f'''<CoverageSession><Modules><Module><ModuleName>{assembly}</ModuleName>
            <Files><File uid="1" fullPath="{Path(folder) / source}"/></Files>
            <Classes><Class><Methods><Method><Name>Example.Run</Name><SequencePoints>
            <SequencePoint fileid="1" sl="4" sc="1" el="4" ec="9" offset="0" vc="{hits}"/>
            <SequencePoint fileid="1" sl="6" sc="1" el="6" ec="9" offset="5" vc="0"/>
            </SequencePoints></Method></Methods></Class></Classes></Module></Modules></CoverageSession>''')
        return path

    def test_given_repeated_reports_when_merged_then_points_are_counted_once(self):
        with tempfile.TemporaryDirectory() as folder:
            empty = self.report(folder, "empty.xml", 0)
            empty.write_text(empty.read_text().replace('sc="1"', 'sc="0"').replace('ec="9"', 'ec="0"'))
            visited = self.report(folder, "visited.xml", 3)
            result = coverage.summarize([empty, visited, visited], folder)
            self.assertEqual({"covered": 1, "total": 2, "percent": 50}, result["sequence_points"])
            self.assertEqual([6], result["files"]["Assets/Runtime/Example.cs"]["uncovered_lines"])
            self.assertIsNone(result["branches"])

    def test_given_only_test_code_when_measured_then_runtime_coverage_is_rejected(self):
        with tempfile.TemporaryDirectory() as folder:
            report = self.report(folder, "tests.xml", 1, assembly="NetworkStateManager.Tests")
            with self.assertRaisesRegex(ValueError, "No visited"):
                coverage.summarize([report], folder)

    def test_given_no_visits_when_measured_then_empty_discovery_is_not_success(self):
        with tempfile.TemporaryDirectory() as folder:
            report = self.report(folder, "empty.xml", 0)
            with self.assertRaisesRegex(ValueError, "No visited"):
                coverage.summarize([report], folder)

    def test_given_an_unexpected_source_when_measured_then_scope_mismatch_is_reported(self):
        with tempfile.TemporaryDirectory() as folder:
            report = self.report(folder, "wrong.xml", 1, source="Assets/Tests/Example.cs")
            with self.assertRaisesRegex(ValueError, "Unexpected instrumented"):
                coverage.summarize([report], folder)


if __name__ == "__main__":
    unittest.main()
