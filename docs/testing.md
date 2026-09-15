# Testing and coverage

Use the pinned Editor and restore packages as described in [dependencies](dependencies.md). Tests run without a private game project. `Assets/Runtime` is the distributable library; `Assets/Tests` contains fixtures and the registered NGO integration prefab.

## Run tests

From the repository root in PowerShell:

```powershell
./scripts/codex/unity-test.ps1 editmode -AssemblyNames NetworkStateManager.Tests
./scripts/codex/unity-test.ps1 playmode -AssemblyNames NetworkStateManager.PlayModeTests
python -m unittest discover -s scripts/codex -p 'test_*.py'
python scripts/codex/check-usage-example.py
```

Close the project in Unity for batch execution. For an already-open Editor with the MCP bridge running, append `-McpPort <port>`. Use the port shown by that **project's** MCP window; restarting Unity can change it. The MCP runner checks project identity and compilation before tests and rejects changed verification inputs. Both paths reject empty discovery, failed/skipped tests and inconsistent results. Results are under `Logs/codex-tests`.

## Given / When / Then

BDD scenarios describe a consumer-visible contract: **Given** a relevant state, **When** an action occurs, **Then** assert the observable result. The `BehaviorScenarios`, `BoundaryScenarios`, `BinaryPatchScenarios`, `RecoveryScenarios` and PlayMode `TransportScenarios` fixtures use these names and the `BDD` category. They cover configuration, admission, identity, serialization, replay, faults, readiness, confirmation and actual NGO delivery. Existing regression fixtures remain as complementary coverage in the full suite.

Run only BDD scenarios during development:

```powershell
./scripts/codex/unity-test.ps1 editmode -AssemblyNames NetworkStateManager.Tests -Categories BDD
```

Use PlayMode for actual rigidbody stepping and NGO transport/lifecycle behavior. A test that calls a private handler through reflection can check that handler's logic, but it cannot establish wire delivery or networking integration. Test fixes against the failing behavior before asserting a regression is covered.

The first two complete C# examples in the getting-started guide are compiled in the PlayMode assembly. After editing them, run `python scripts/codex/check-usage-example.py --update` and rerun PlayMode; its loopback scenario starts and stops both peers using that exact example. The check without `--update` fails if the guide and fixture differ.

## Fresh coverage

```powershell
./scripts/codex/unity-coverage.ps1
# Or, for an already-open project:
./scripts/codex/unity-coverage.ps1 -McpPort <port>
```

For the open-Editor path, enable **Code Coverage** and select Editor **Debug** code optimization first. The runner fails if instrumentation is unavailable. Each invocation creates a unique directory under `CodeCoverage/runs`, runs both suites, preserves their receipts, and verifies unchanged source, assembly definitions, prefabs, dependency manifests, simulation settings and verification scripts. Added or removed files also invalidate the fingerprint set. Historical reports and manual recording sessions cannot contribute. The report includes only the `NetworkStateManager` assembly and files under `Assets/Runtime`; test code and generated serializer/RPC code are outside that source scope.

The coverage command fails below **100% of measured runtime sequence points or methods**. It still writes `coverage.json` so missing scenarios can be investigated. Missing or invalid test receipts fail the report too. The open-Editor runner restores its four temporary coverage preferences after an observed idle test framework, preserving unrelated settings. If interrupted, resume the reported job with `python scripts/codex/unity-mcp-test.py <mode> . --port <port> --job <job-id>`; pending preference backups remain under `Logs/codex-tests` until cleanup succeeds. Do not start another run over an unfinished job.

`coverage.json` reports visited sequence points, methods, and the exact unvisited source lines to investigate. Sequence points measure executable statements; these counts need not equal a report generator's line counts. Unity's HTML report provides its own line metric. When Unity emits no branch points, branch coverage is **unavailable**, never 100%. Cover both outcomes of important decisions with behavioral scenarios even when instrumentation cannot measure branches.

Full coverage is an evidence target, not a synonym for passing tests. Do not lower thresholds, exclude difficult runtime code, or replace assertions with method calls to claim completion. Record discovered test counts and failures alongside coverage and review uncovered behavior. Hardware-dependent determinism, physical-peer sessions, native services, and game-specific performance still need their own integration evidence.
