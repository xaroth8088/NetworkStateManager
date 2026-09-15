# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed
- Remove the standalone demo, unused template scene/input assets, questionnaire, and obsolete test prefab; preserve documentation and stop tracking personal Unity settings.
- Replace MemoryPack 1.10.0's legacy Git package with MemoryPack 1.21.4 and its generator restored through NuGetForUnity. Upgrade the mocking stack to upstream NSubstitute 6.2.0; pin the current Unity MCP release and formatter. See [dependency migration](docs/dependencies.md).
- Require the development baseline's NGO 2.13.2 and Collections 6.6.0 in the runtime package manifest.
- Remove the global custom MonoBehaviour/NetworkBehaviour Inspector and its `SerializeProperty` attribute. NSM no longer overrides Inspectors for consumers' unrelated components.
- Replace the unused general-purpose public CRC catalog with the internal CRC-8 operation used by NSM's existing delta format; remove the unused hierarchy-path helper.

### Added
- Executable Given/When/Then scenarios for configuration, admission, input prediction and event wire data, plus client/server loopback reconciliation scenarios.
- Fresh coverage runner with isolated output, runtime-only measurement, source hashes, and explicit unavailable-branch reporting.
- A 100% gate for measured runtime sequence points and methods, complete test receipts, configuration/dependency fingerprints, and temporary coverage-preference restoration.
- Installation, getting-started, dependency and testing guides for standalone consumers.
- Compiled and exercised usage examples, packaged license/notices, and a public verification receipt documenting 266 EditMode, 10 PlayMode and 33 tooling passes.

### Fixed
- Snapshot serialization now rejects null state or null serialized bytes explicitly and preserves the previously captured state on failure.
- The physics integration fixture now writes its captured struct back through the callback's `ref` argument and verifies the resulting saved score.
- Removed an ignored Unity serialization attribute from the runtime session owner. Retained the native automatic-transform-sync disable required by manual physics, with a narrowly scoped Unity 6000.6 deprecation suppression; explicit synchronization behavior is unchanged.
- Already-open Editor verification waits for Test Framework cleanup, refreshes PlayMode assembly caches through an observed reload, restores temporary play-mode options and checks complete unique results. Independent Python regressions cover these failure modes; no runtime API or simulation budget changes.

## [0.1.0-preview.1] - 2026-09-07

### Breaking changes
- Unity development baseline is 6000.6.0f1; runtime requires NGO 2.13+ for explicit server invocation permissions.
- Input packets use a ushort count and bounded length-prefixed payloads. Old peers are incompatible.
- Remote input admission fails closed until the consumer supplies a server-owned roster and value validator.
- Rollback callbacks observe the exact post-frame state. Replay context covers restoration and forward resimulation.
- History is bounded. Expired input is rejected; clients pause prediction at the authority window. Handle OnHistoryReset for world reconstruction or reconnect after a history-exhaustion fault.

### Added and fixed
- Validated input, queue, replay, future-event and retention budgets; duplicate and malformed packet rejection.
- Once-per-frame confirmation for irreversible effects; terminal simulation-fault reporting.
- Coherent pruning with input prediction baselines and independent authoritative delta bases.
- Correct changed-event bookkeeping, no input reapplication during snapshot restoration, scene-scoped initial object IDs, and fixed-timestep lag conversion.
- Standalone EditMode and PlayMode test assemblies, behavioral regression coverage and loopback NGO validation.
- Supported PowerShell runner for both closed Editors and existing Unity MCP Editors, with nonempty result checks and source fingerprints.

See [README](README.md) for migration, limits and consumer responsibilities; [HARDENING](HARDENING.md) records actual verification.

## [0.0.5] - 2023-06-22

### Breaking Changes
- Package installation now happens via OpenUPM, not installing a .unitypackage
- The package name has been updated, to allow compatibility with OpenUPM.  If you were using a previous version of this library, you'll need to remove it before installing the new version.

### Changed
- Substantial refactoring of how game state is stored and transmitted.  This includes using [MemoryPack](https://github.com/Cysharp/MemoryPack) to do binary serialization of all NSM-related game state.
- Network traffic is reduced by ~84% in my testing, courtesy of more efficient serialization, binary diffing, and compression
- Inputs are now managed outside the gamestate frames, because it was proving more trouble than it's worth to manage those things together
- Moved NetworkID-related logging to use NSM's verbose logger
- Moved NetworkID initialization into `NetworkIdManager`
- Take full control over random number generation, as external sources kept interfering with Unity's Random
  - This means that you MUST use NSM for synchronization on anything random
  - If it's not important for synchronization (e.g. "randomly shake the camera"), then you should probably still use Unity's RNG
- When state inconsistency is detected, the client will request a full state frame from the server, which greatly improves network reliability on spotty connections
- The `RollbackEvents` event now also passes the `IGameState` object for the frame _after_ the rolled back state, in case it's needed to properly roll back an event
- Internal simulation functions are named more descriptively, hopefully making it easier to understand what the library actually does.
- Verbose logging now includes some stack trace info, to make it easier to understand what's happening from only the log messages

### Added
- Interface requirements for IGameState have changed to now require `GetBinaryRepresentation()` and `RestoreFromBinaryRepresentation()` functions.
  - On the upside, you no longer have to implement `INetworkSerializable`, so there's that.
- Optionally send full state frames periodically
- `RemoveEventAtTick()`, for de-scheduling an event.  Usually this only really comes up when rolling back an event that itself schedules a future event.
- `PredictInputForPlayer()` function, which will predict an `IPlayerInput` for a given player id.
  - This is needed right now to handle the case where not all inputs are present for a frame.  In the future, the plan is to change things to make this unnecessary.

### Removed
- Debug rollback options.  These were really only intended to be used when debugging NSM itself, and are no longer needed.

## [0.0.4] - 2023-03-24
### Changed
- Major refactoring of how game events work internally.  They should be substantially more reliable and predictable now.
- NetworkID management moved to `NetworkIdManager` class, accessible through `networkStateManager.networkIdManager`
- Refactored allocation of network id's, so that they can be more easily reused (and play nicer with rollback scenarios)
- Fixed some bugs in state DTOs where `get` accessors could return an object that wasn't actually used internally
- Rigidbody sleep/wake state are now sync'd (note: this may be removed later, as it's unclear if it's strictly required)
- When StateBuffer is asked for a non-existent frame, it returns the last known state before that frame instead of a blank frame
- Some event delgates have changed their signatures
- Lifecycle events asking NSM for `gameTick` will get the tick associated with the frame in progress, which may be different from the "real" game tick
- Misc code cleanup and organization improvements

### Added
- `Hello, NetworkStateManager` demo project added.
- `OnRollbackEvents` lifecycle event
- Unity's Random number generator is now determistically synchronized
- Various toggles for debugging more complex rollback scenarios
- `networkStateManager.isReplaying` can be used to determine whether a lifecycle event is happening during normal playback or a replay scenario
- Truly verbose verbose logging.  Truly.

## [0.0.3] - 2022-12-10
### Changed
- Fixed problem where `IGameEvent` was used in an RPC, which could cause compilation errors under some circumstances

## [0.0.2] - 2022-10-19
### Added
- Unity package manager support
- `IGameState`, `IGameEvent`, and `IPlayerInput` interfaces, for use in your custom game state objects.

### Changed
- When starting `NetworkStateManager`, you now pass in the `Type`s for your custom game state objects.

### Removed
- Hacky `partial struct` implementation, replaced with somewhat _less_ hacky reflection-based approach.

## [0.0.1] - 2022-07-07
### Added
- Initial version.
