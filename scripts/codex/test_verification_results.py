from pathlib import Path
import tempfile
import unittest
from verification_results import nunit_summary


class NativeReceiptScenarios(unittest.TestCase):
    def validate(self, attributes, leaves):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "results.xml"
            path.write_text(f'<test-run {attributes}><test-suite>{leaves}</test-suite></test-run>')
            return nunit_summary(path)

    def test_given_complete_native_results_when_validated_then_actual_counts_are_returned(self):
        result = self.validate('result="Passed" total="1" passed="1" failed="0" skipped="0"',
                               '<test-case fullname="Behavior" result="Passed"/>')
        self.assertEqual({"total": 1, "passed": 1, "failed": 0, "skipped": 0}, result)

    def test_given_empty_discovery_when_validated_then_passed_status_is_insufficient(self):
        with self.assertRaises(ValueError):
            self.validate('result="Passed" total="0" passed="0"', '')

    def test_given_a_skipped_test_when_validated_then_the_suite_fails(self):
        with self.assertRaises(ValueError):
            self.validate('result="Passed" total="1" passed="0" skipped="1"',
                          '<test-case fullname="Behavior" result="Skipped"/>')

    def test_given_conflicting_or_duplicate_leaves_when_validated_then_summary_counts_cannot_hide_them(self):
        for leaves in ('<test-case fullname="Behavior" result="Failed"/>',
                       '<test-case fullname="Behavior" result="Passed"/><test-case fullname="Behavior" result="Passed"/>'):
            with self.subTest(leaves=leaves), self.assertRaises(ValueError):
                self.validate('result="Passed" total="1" passed="1"', leaves)
