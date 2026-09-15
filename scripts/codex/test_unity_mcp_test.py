import copy
import importlib.util
import pathlib
import unittest
import tempfile
from unittest.mock import patch, Mock

spec = importlib.util.spec_from_file_location("runner", pathlib.Path(__file__).with_name("unity-mcp-test.py"))
runner = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runner)


class ResultValidationTests(unittest.TestCase):
    def test_coverage_preferences_capture_all_owned_settings_before_live_updates(self):
        previous = {"IncludeAssemblies": "old", "PathsToInclude": "source", "Path": "root", "HistoryPath": "history"}
        replacement = dict(previous, Path='C:/path/with "quotes"')
        with patch.object(runner, "call", return_value={"result": previous}) as call:
            self.assertEqual(previous, runner.coverage_preferences(6400, replacement))
        code = call.call_args.args[2]["code"]
        self.assertLess(code.rfind("getter.Invoke"), code.find("setter.Invoke"))
        self.assertNotIn("EnableCodeCoverage", code)
        self.assertIn('C:/path/with \\"quotes\\"', code)

    def test_coverage_preferences_reject_incomplete_backups_before_writing(self):
        with patch.object(runner, "call") as call, self.assertRaises(ValueError):
            runner.coverage_preferences(6400, {"Path": "missing other settings"})
        call.assert_not_called()

    def test_coverage_preferences_require_a_complete_read_receipt(self):
        with patch.object(runner, "call", return_value={"result": {"Path": "partial"}}), self.assertRaises(RuntimeError):
            runner.coverage_preferences(6400)

    def test_cleanup_wait_recovers_transport_interruptions_but_requires_explicit_idle(self):
        replies = [ConnectionError("reload"), TimeoutError("reload"), {"result": True}, {"result": False}]
        with patch.object(runner, "call", side_effect=replies) as call, patch.object(runner.time, "sleep"):
            runner.wait_for_editor_test_cleanup(6401)
            self.assertEqual(4, call.call_count)

    def test_cleanup_transport_unavailability_has_a_bounded_deadline(self):
        with patch.object(runner, "call", side_effect=ConnectionError("reload")) as call, \
                patch.object(runner.time, "sleep"), patch.object(runner.time, "monotonic", side_effect=[0, 1, 61]), \
                self.assertRaisesRegex(RuntimeError, "still active or unavailable"):
            runner.wait_for_editor_test_cleanup(6401)
        self.assertEqual(1, call.call_count)

    def test_cleanup_does_not_hide_editor_contract_errors(self):
        with patch.object(runner, "call", side_effect=RuntimeError("lifecycle unavailable")) as call, \
                patch.object(runner.time, "sleep"), self.assertRaisesRegex(RuntimeError, "lifecycle unavailable"):
            runner.wait_for_editor_test_cleanup(6401)
        self.assertEqual(1, call.call_count)

    def test_atomic_settings_restore_retries_contention_and_preserves_fresh_unrelated_fields(self):
        original = b"  m_EnterPlayModeOptionsEnabled: 1\n  m_EnterPlayModeOptions: 0\n  unrelated: old\n"
        current = original.replace(b"Options: 0", b"Options: 1")
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder) / "EditorSettings.asset"
            path.write_bytes(current)
            replace = pathlib.Path.replace
            attempts = []
            def replace_with_contention(staged, target):
                attempts.append(staged)
                if len(attempts) == 1:
                    path.write_bytes(current.replace(b"unrelated: old", b"unrelated: new"))
                    raise OSError(22, "Transient Windows contention")
                return replace(staged, target)
            with patch.object(pathlib.Path, "replace", autospec=True, side_effect=replace_with_contention), \
                    patch.object(runner.time, "sleep"):
                runner.restore_settings_file(path, original)
            self.assertEqual(2, len(attempts))
            self.assertEqual(original.replace(b"unrelated: old", b"unrelated: new"), path.read_bytes())
            self.assertEqual([], list(path.parent.glob("*.tmp")))

    def test_permanent_settings_failure_leaves_original_file_intact_and_fails(self):
        original = b"  m_EnterPlayModeOptionsEnabled: 1\n  m_EnterPlayModeOptions: 0\n"
        current = original.replace(b"Options: 0", b"Options: 1")
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder) / "EditorSettings.asset"
            path.write_bytes(current)
            with patch.object(pathlib.Path, "replace", side_effect=PermissionError("busy")) as replace, \
                    patch.object(runner.time, "sleep"), self.assertRaises(PermissionError):
                runner.restore_settings_file(path, original)
            self.assertEqual(5, replace.call_count)
            self.assertEqual(current, path.read_bytes())
            self.assertEqual([], list(path.parent.glob("*.tmp")))

    def test_already_restored_settings_do_not_touch_the_file(self):
        original = b"  m_EnterPlayModeOptionsEnabled: 1\n  m_EnterPlayModeOptions: 0\n"
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder) / "EditorSettings.asset"
            path.write_bytes(original)
            with patch.object(pathlib.Path, "write_bytes") as write, patch.object(pathlib.Path, "replace") as replace:
                runner.restore_settings_file(path, original)
                write.assert_not_called()
                replace.assert_not_called()

    def test_playmode_preparation_requires_this_reload_event_and_readiness(self):
        replies = [{"result": True}, {"result": {"token": "old", "ready": True}},
                   {"result": {"token": "new", "ready": False}}, {"result": {"token": "new", "ready": True}}]
        with patch.object(runner, "call", side_effect=replies) as call, patch.object(runner.time, "sleep"), \
                patch.object(runner.uuid, "uuid4", return_value=Mock(hex="new")), patch.object(runner, "wait_for_editor_test_cleanup") as cleanup:
            runner.refresh_test_domain(6401)
            self.assertEqual(call.call_count, 4)
            cleanup.assert_called_once_with(6401)

    def test_playmode_preparation_rejects_compilation_failure(self):
        with patch.object(runner, "call", side_effect=[{"result": True}, {"result": {"ready": True, "failed": True}}]), \
                patch.object(runner.time, "sleep"), self.assertRaisesRegex(RuntimeError, "Compiler errors"):
            runner.refresh_test_domain(6401)

    def test_compilation_gate_rejects_ilpp_failure_busy_or_missing_state(self):
        for state in ({"ready": True, "failed": True}, {"ready": False, "failed": False},
                      {"ready": True}, {}, {"ready": True, "failed": 0}):
            with self.subTest(state=state), patch.object(runner, "call", return_value={"result": state}), \
                    self.assertRaisesRegex(RuntimeError, "stale assemblies"):
                runner.ensure_editor_compiled(6401)

    def test_compilation_gate_accepts_only_positive_editor_readiness(self):
        with patch.object(runner, "call", return_value={"result": {"ready": True, "failed": False}}) as call:
            runner.ensure_editor_compiled(6401)
            self.assertIn("scriptCompilationFailed", call.call_args.args[2]["code"])

    def test_editmode_rejects_failed_compilation_before_test_dispatch(self):
        root = pathlib.Path.cwd()
        replies = [{"projectRoot": str(root)}, {"result": {"ready": True, "failed": True}}]
        with patch("sys.argv", ["runner", "editmode", str(root), "--port", "6401"]), \
                patch.object(runner, "call", side_effect=replies) as call, \
                patch.object(runner, "wait_for_editor_test_cleanup"), \
                self.assertRaisesRegex(RuntimeError, "stale assemblies"):
            runner.main()
        self.assertEqual([item.args[1] for item in call.call_args_list], ["get_project_info", "execute_code"])

    def test_options_restore_preserves_unrelated_editor_changes(self):
        original = b"  m_EnterPlayModeOptionsEnabled: 1\r\n  m_EnterPlayModeOptions: 0\r\n  unrelated: old\r\n"
        current = original.replace(b"Options: 0", b"Options: 1").replace(b"unrelated: old", b"unrelated: new")
        self.assertEqual(runner.restore_playmode_options(current, original), original.replace(b"unrelated: old", b"unrelated: new"))

    def test_options_restore_rejects_missing_fields(self):
        with self.assertRaises(RuntimeError):
            runner.restore_playmode_options(b"unrelated: 1", b"unrelated: 2")

    def result(self):
        return {"status": "succeeded", "progress": {"completed": 1}, "result": {
            "summary": {"total": 1, "passed": 1, "failed": 0, "skipped": 0},
            "results": [{"fullName": "Fixture.Test", "state": "Passed", "durationSeconds": 0.1}]}}

    def test_complete_pass(self):
        self.assertTrue(runner.validate_result(self.result()))

    def test_identical_callbacks_are_counted_once(self):
        result = self.result()
        result["result"]["results"] *= 2
        result["progress"]["completed"] = 2
        self.assertTrue(runner.validate_result(result))

    def test_conflicting_duplicate_rejected(self):
        result = self.result()
        duplicate = copy.deepcopy(result["result"]["results"][0])
        duplicate["durationSeconds"] = 0.2
        result["result"]["results"].append(duplicate)
        result["progress"]["completed"] = 2
        self.assertFalse(runner.validate_result(result))

    def test_missing_leaves_rejected(self):
        result = self.result()
        result["result"]["results"] = []
        self.assertFalse(runner.validate_result(result))

    def test_empty_discovery_rejected(self):
        result = self.result()
        result["result"]["summary"]["total"] = 0
        self.assertFalse(runner.validate_result(result))

    def test_any_failure_or_skip_rejected(self):
        for field in ("failed", "skipped"):
            result = self.result()
            result["result"]["summary"][field] = 1
            self.assertFalse(runner.validate_result(result))
        result = self.result()
        result["result"]["results"][0]["state"] = "Failed"
        self.assertFalse(runner.validate_result(result))

    def test_inconsistent_progress_rejected(self):
        result = self.result()
        result["progress"]["completed"] = 2
        self.assertFalse(runner.validate_result(result))


if __name__ == "__main__":
    unittest.main()
