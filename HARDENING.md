# Hardening scope and verification

Reviewed: 2026-09-14

NetworkStateManager is a standalone prerelease library. The public behavior and migration requirements are in [README.md](README.md). This record describes implemented safeguards and actual standalone checks; a passing suite is not a claim that every game, network or hardware combination is verified.

## Implemented safeguards

- Server-owned player admission, value validation, bounded input packets and atomic rejection of malformed, duplicate, expired or excessive-future input batches.
- Validated history, message, event and replay budgets; coherent pruning and retained prediction/delta baselines.
- Exact post-frame rollback state, reproducible callback tick/RNG context, replayed event bookkeeping and frame confirmation for external effects.
- Explicit history-reset reconstruction and terminal simulation faults when bounded recovery cannot proceed.
- Scene-scoped initial object IDs, dynamic identity registration and captured physics state.
- Supported Unity runners that check project/version, compilation, nonempty discovery and unique results, with cleanup and PlayMode reload verification. The combined coverage runner checks unchanged source, configuration, dependencies, fixtures and tooling, including additions/removals.

Manual physics still disables the native automatic-transform-sync flag before explicit stepping. Unity 6000.6 deprecates that flag but retains its native setter; calling `SyncTransforms()` once would not turn automatic synchronization off. The one-statement warning suppression in [PhysicsManager.cs](Assets/Runtime/PhysicsManager.cs) preserves this requirement. `InitPhysics_SetsCorrectPhysicsSettings` enables the flag before asserting that initialization disables it.

## Current standalone verification

The [September 14 library receipt](docs/verification-2026-09-14-library.json) records **266 EditMode, 10 PlayMode and 33 tooling tests passed**, with zero failures/skips in the final runs. Both Unity suites used the supported open-Editor runner in Unity **6000.6.0f1** on Windows. Its **86 matching verification fingerprints include 61 C# sources**. The receipt preserves test names, source/configuration hashes, result hashes, coverage-report hashes and resolved failures encountered during development.

Measured runtime coverage is **2,216/2,216 sequence points and 262/262 methods (100%)**, restricted to executable source in the `NetworkStateManager` assembly under `Assets/Runtime`. Generated serializer/RPC code, test assemblies and external dependencies are outside this scope. **Branch coverage is unavailable** because Unity emitted no branch instrumentation. The coverage command now fails below 100% of measured runtime sequence points or methods and requires valid, nonempty, passing receipts from both test modes.

The new BDD fixtures cover configuration boundaries, identity allocation/restoration, input admission and retention, malformed serialization, deterministic binary-patch round trips, replay, confirmation, recovery and faults. Actual NGO loopback tests exercise startup, forwarded input, events, full snapshots, deltas and baseline recovery. The complete getting-started example is compiled and exercised by a host/client test. A separate fixture still verifies real rigidbody stepping. Handler fault injection and independent guard-layer tests establish their specific logic, not wire-delivery behavior.

The project now contains the library and standalone test harness, with current stable dependency versions and pinned tool releases documented in [dependencies](docs/dependencies.md). Unused demo content, input assets, IDE setup, tracked user settings, the global Inspector override and the generic CRC catalog were removed. The demo's XML documentation was retained under `docs/third-party`; retained asset GUIDs are unchanged. The distributable package includes its license and third-party notices. Package restore, usage-example synchronization and local Markdown links were checked.

The receipt does not establish closed-project batch execution, external CI, independent physics worlds or cross-machine determinism. The native NUnit result validator has standalone failure tests; executing that runner profile requires a separate receipt. Historical receipts below remain unchanged.

## September 13 verification

The [September 13 receipt](docs/verification-2026-09-13.json) preserves **164 EditMode and 3 PlayMode passes**, with zero failures/skips, **56 matching C# fingerprints** in each suite and **20 passing standalone tooling tests**. These results use the supported runners in Unity 6000.6.0f1 on Windows. The public receipt includes unique test names, source hashes and original result hashes without private consumer paths. This is local standalone evidence; it does not establish other hardware, native platform services or every consumer's physics behavior.

## Previous standalone verification

[September 8 receipt](docs/verification-2026-09-08.json) records Unity **6000.6.0f1**, **161 EditMode** and **3 PlayMode** tests passed, with zero failures/skips and **56 unchanged C# source fingerprints** per suite. The tests ran through the supported MCP runner in an already-open Editor. The receipt includes the repository revision, exact working-file hashes, test names and result-file hashes. It deliberately omits raw logs and any private consumer paths.

Reproduce from this repository, using the pinned Editor:

```powershell
./scripts/codex/unity-test.ps1 editmode -AssemblyNames NetworkStateManager.Tests
./scripts/codex/unity-test.ps1 playmode -AssemblyNames NetworkStateManager.PlayModeTests
python -m unittest discover -s scripts/codex -p 'test_*.py'
```

For an already-open Unity MCP Editor, append its `-McpPort` to the same Unity commands. Results and source fingerprints are written under `Logs/codex-tests`. Closed-project batch execution and external CI require their own successful receipts; they are not established by the open-Editor results above.

## Queue capacity follow-up

Per-peer pending capacity is now configured independently (`maxQueuedMessagesPerClient`, default 32). The total queue remains 128; per-peer processing stays four requests per FixedUpdate, with the same global/replay budgets. Requests beyond a peer's current processing quota remain queued during a bounded scan rather than being discarded by admission. A regression demonstrates the former four-message burst rejection; the [current standalone receipt](docs/verification-2026-09-08-queue-capacity.json) records 164 EditMode and 3 PlayMode passes, zero failures/skips, and 56 unchanged C# fingerprints. The previous 161/3 receipt above remains historical evidence. These C# suites preceded the later strengthened runner gates, which have 14 passing tooling tests. Real conditioned transport and external CI remain pending for the new queue behavior.

## Runner cleanup follow-up

The supported MCP runner restores only its two owned Editor settings fields through an atomic file replacement, with fresh reads and at most five contention retries. Already-correct settings are not written; persistent failures remain fatal. The [standalone tooling receipt](docs/verification-2026-09-08-runner-cleanup.json) records 17 passing runner cases, including unrelated-field preservation and permanent failure. Runtime C# is unchanged; full candidate/CI evidence remains separate.

## September 8 standalone suites

The [current supported-runner receipt](docs/verification-2026-09-08-current-suites.json) records 164 EditMode and 3 PlayMode passes, zero failures/skips, 56 matching C# source fingerprints, and 17 tooling passes. These runs use the observed reload, positive compiler and atomic settings-restoration gates. Earlier receipts remain historical evidence; native transports, physical peers and external CI remain separate.

## Asset import and reload reconnection, September 12

The runner now refreshes newly added assets synchronously before requesting compilation; compilation alone could leave a new test script undiscovered. It still requires an observed assembly reload and a positive compiler/readiness result. Cleanup polling tolerates connection, timeout and operating-system errors during an additional Editor reload, retains its original 60-second deadline, and requires an explicit idle response. Contract/compiler errors and persistent unavailability remain failures.

The [current standalone receipt](docs/verification-2026-09-12-reload-preparation.json) records **164 EditMode, 3 PlayMode and 20 tooling tests passed**, with zero Unity failures/skips and **56 identical current C# fingerprints** across both modes. Three additional tooling cases cover transient reconnection, bounded unavailability and unsuppressed contract errors. Runtime C# is unchanged. The earlier dated receipts remain valid historical evidence; this does not establish closed-project or external CI execution.

## Remaining limits

- One active simulation/type schema per process; physics mode, RNG and DTO registry are not isolated per world.
- Automatic network IDs span 1–254. Consumers must keep timestep, schema, content and object ordering compatible.
- Unity physics is not guaranteed bitwise deterministic across different machines. Local NGO tests do not prove physical-peer or service-dependent behavior.
- Consumers must supply authority rules, safe nested deserializers, reversible world reconstruction and idempotent external effects. Trusted-server snapshot/event parsing is not a sandbox for arbitrary consumer code.
- Native platform transports, real service delays/outages, cross-machine sessions and representative game performance need application-specific validation. No private consumer is required to build or run this library's standalone tests.

Keep dated receipts immutable. Add a new result when source changes, preserve earlier evidence, and report failures and unavailable environments explicitly.
