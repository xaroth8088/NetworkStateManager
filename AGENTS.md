# NetworkStateManager

NSM is a standalone prerelease open-source Unity library. Breaking API and architecture changes are allowed. Keep game rules, roster policy and world reconstruction in consumer callbacks. Public guidance, migration notes and tests must work from this checkout alone.

## Find the implementation

Start with the relevant [README contract](README.md) and the matching row below. The distributable package is [Assets/Runtime](Assets/Runtime/package.json) (assembly `NetworkStateManager`, namespace `NSM`). Fixtures live in [Assets/Tests](Assets/Tests) and [PlayMode](Assets/Tests/PlayMode). Check [HARDENING.md](HARDENING.md) for implemented safeguards, dated results and evidence limits.

| Concern | Entry points in `Assets/Runtime` | [EditMode](Assets/Tests/NetworkStateManager.Tests.asmdef) | [PlayMode](Assets/Tests/PlayMode/NetworkStateManager.PlayModeTests.asmdef) |
|---|---|---|---|
| [Startup and callbacks](README.md#starting-a-consumer) | `INetworkStateManager.cs` declares public callbacks and `IInternalNetworkStateManager`. `NetworkStateManager.StartNetworkStateManager` connects Netcode for GameObjects (NGO), `TypeStore` and the simulation. | `NetworkStateManagerTests`, `TypeStoreTests` | `TransportScenarios` |
| [Remote inputs](README.md#input-trust-and-wire-contract) | `PlayerInputsDTO` handles the packet. `InputAdmission.TryAccept` checks the sender and batch. `InputsBuffer` stores input history for prediction. | `PlayerInputsDTOTests`, `BehaviorScenarios`, `BoundaryScenarios` | `IntegrationTests` |
| [RPC queues and budgets](README.md#retention-budgets-and-recovery) | `RPCQueueJob.cs` holds job data. In `NetworkStateManager`, compare `TryEnqueue` capacity with `ProcessRPCQueue` work per update. `SimulationLimits` defines both. | `HardeningTests` | `TransportScenarios` |
| [Frame execution and rollback](README.md#frame-and-rollback-callbacks) | `GameStateManager.RunSingleGameFrame` and `UndoLastFrame` reset `RandomManager` by tick. `TrimHistory` confirms frames and prunes `GameEventsBuffer`, `InputsBuffer` and `StateBuffer`. | `GameStateManagerTests`, `GameStateManagerClientServerTests`, `RandomManagerTests` | `TransportScenarios` |
| [Snapshots, deltas and recovery](README.md#retention-budgets-and-recovery) | `StateFrameDTO` and `StateFrameDeltaDTO` encode data. Follow `GameStateManager.ProcessStateDeltaReceived`, `SyncToServerState` and `RestoreFreshBaseline` for reconciliation. | `BinaryPatchScenarios`, `RecoveryScenarios`, `HardeningTests` | `TransportScenarios` |
| [Object identity and physics](README.md#object-identity-and-current-constraints) | `NetworkIdManager` registers objects. `PhysicsManager` steps physics. `PhysicsStateDTO` and `RigidBodyStateDTO` capture body state. | `NetworkIdManagerTests`, `PhysicsManagerTests` | `IntegrationTests` |

Follow an RPC through the queue to its `RunJob…` handler, then into `GameStateManager`. This search traces an input batch across the runtime and tests.

```powershell
rg -n -g '*.cs' 'SetPlayerInputsServerRpc|RunJobSetPlayerInputsServer|TryAccept|PlayerInputsReceived' Assets/Runtime Assets/Tests
```

Search `*Scenarios.cs` by behavior for Given/When/Then tests in the `BDD` category. `SimulationHarness` lives in [HardeningTests.cs](Assets/Tests/HardeningTests.cs). Use [TransportScenarios](Assets/Tests/PlayMode/TransportScenarios.cs) for actual NGO loopback delivery.

## Change and verify

- Use the development Editor in [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt). See [dependencies](docs/dependencies.md#restore-and-installation) for package restore. Preserve Unity `.meta` files and GUIDs. Leave generated `Library/`, `Logs/`, `obj/`, `*.sln` and `*.csproj` files alone.
- For public changes, update [API contracts](README.md), [migration notes](CHANGELOG.md) and the [package README](Assets/Runtime/README.md) as applicable.
- The first two C# examples in [getting started](docs/getting-started.md) generate [GettingStartedExample.cs](Assets/Tests/PlayMode/GettingStartedExample.cs). After editing them, run `python scripts/codex/check-usage-example.py --update`, check without `--update` and rerun PlayMode.
- Run the [supported tests](docs/testing.md#run-tests) from this checkout. Start with EditMode for logic. Use PlayMode for real physics, NGO transport and lifecycle. For an open MCP Editor append `-McpPort <port>` for this project.

```powershell
./scripts/codex/unity-test.ps1 editmode -AssemblyNames NetworkStateManager.Tests
./scripts/codex/unity-test.ps1 playmode -AssemblyNames NetworkStateManager.PlayModeTests
```

Narrow EditMode with `-TestFilter NSM.Tests.RecoveryScenarios` or either mode with `-Categories BDD`. Tooling tests use `python -m unittest discover -s scripts/codex -p 'test_*.py'`. For [fresh coverage](docs/testing.md#fresh-coverage) use `./scripts/codex/unity-coverage.ps1`.

Report discovery counts and results from `Logs/codex-tests/`, including failures. Explain any unavailable checks. Empty discovery fails. Keep dated receipts intact and distinguish handler tests, loopback delivery and cross-machine evidence.
