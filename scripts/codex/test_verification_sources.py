from pathlib import Path
import tempfile
import unittest
from verification_sources import fingerprints


class FingerprintScenarios(unittest.TestCase):
    def test_given_a_source_set_when_files_are_added_or_removed_then_evidence_changes(self):
        with tempfile.TemporaryDirectory() as folder:
            source = Path(folder) / "Assets/Runtime/Example.cs"
            source.parent.mkdir(parents=True)
            source.write_text("original")
            baseline = fingerprints(folder)
            source.with_name("New.cs").write_text("new")
            self.assertNotEqual(baseline, fingerprints(folder))
            source.unlink()
            self.assertNotIn("Assets/Runtime/Example.cs", fingerprints(folder))

    def test_given_configuration_and_generated_caches_when_they_change_then_only_configuration_invalidates_evidence(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            manifest = root / "Packages/manifest.json"
            manifest.parent.mkdir()
            manifest.write_text("v1")
            baseline = fingerprints(root)
            cache = root / "Library/cache.cs"
            cache.parent.mkdir()
            cache.write_text("generated")
            self.assertEqual(baseline, fingerprints(root))
            manifest.write_text("v2")
            self.assertNotEqual(baseline, fingerprints(root))
