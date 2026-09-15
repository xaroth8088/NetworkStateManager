# Start a session

Install the dependencies using the [README](../README.md#requirements-and-installation). NSM builds on Netcode for GameObjects (NGO): first create and connect an NGO host/server and its clients, then start the NSM simulation on each peer.

## Scene and network setup

1. Add an NGO `NetworkManager` and configure its transport and connection approval for your game.
2. Create a prefab with `NetworkObject` and `NSM.NetworkStateManager`. Register it in NGO's network prefab list. Spawn one server-owned instance; NGO creates the corresponding instance on each client. A correctly configured NGO scene object is also supported.
3. Add `NetworkId` to each synchronized rigidbody root. Initial identities are scoped to the NSM object's scene, including inactive objects. Dynamically created objects must be registered with `nsm.NetworkIdManager.RegisterGameObject` and reconstructed with the same identity during restoration.
4. Once the NSM object reports `IsSpawned`, wire your callbacks, configure the server roster and limits, and await `StartNetworkStateManager` on every peer. Wait for `IsRunning` before treating the client simulation as initialized.

NGO object ownership and NSM player IDs are separate. A connection may control several player IDs. The server supplies the actual NGO client ID for each assigned player; never derive authority from a client-provided player ID.

## Define your data

All three types must be structs. This small counter model illustrates the interfaces; replace its fields with your game's complete reversible state. The [loopback test](../Assets/Tests/PlayMode/TransportScenarios.cs) compiles and exercises these DTOs with actual NGO delivery.

```csharp
using System;
using NSM;
using Unity.Netcode;

public struct CounterState : IGameState
{
    public int Value;
    public byte[] GetBinaryRepresentation() => BitConverter.GetBytes(Value);
    public void RestoreFromBinaryRepresentation(byte[] bytes) =>
        Value = BitConverter.ToInt32(bytes, 0);
}

public struct ButtonInput : IPlayerInput
{
    public bool Pressed;
    public bool Equals(IPlayerInput other) =>
        other is ButtonInput input && input.Pressed == Pressed;
    public void NetworkSerialize<T>(BufferSerializer<T> serializer)
        where T : IReaderWriter => serializer.SerializeValue(ref Pressed);
}

public struct CounterEvent : IGameEvent
{
    public int Amount;
    public void NetworkSerialize<T>(BufferSerializer<T> serializer)
        where T : IReaderWriter => serializer.SerializeValue(ref Amount);
}
```

Use matching schemas and builds on all peers. This compact state encoding uses the peer's native integer byte order; choose an explicit shared encoding for cross-endian systems. Real state readers must validate lengths and embedded counts. NSM's input byte limits do not validate application-specific nested data. Keep submitted values immutable, including reference fields nested in structs.

## Wire the callbacks

Create one `CounterSession` for a newly spawned NSM instance on each peer, then await its `Start`. `readCachedButton` reads a value your input code already sampled in `Update` or the Input System's update; `collectLocalInput` is true only on the peer that controls this player. A dedicated server normally sets it to false. The sample owns one NGO session object; its `Stop` despawns that object on the server or disconnects this client.

```csharp
using System;
using System.Collections.Generic;
using System.Threading;
using NSM;
using UnityEngine;

public sealed class CounterSession
{
    private readonly NetworkStateManager nsm;
    private readonly byte playerId;
    private readonly bool collectLocalInput;
    private readonly Func<bool> readCachedButton;
    private int counter;
    private bool stopped;
    public Exception Failure { get; private set; }

    public CounterSession(NetworkStateManager nsm, byte playerId,
        bool collectLocalInput, Func<bool> readCachedButton)
    {
        this.nsm = nsm;
        this.playerId = playerId;
        this.collectLocalInput = collectLocalInput;
        this.readCachedButton = readCachedButton;
        nsm.OnGetGameState += Capture;
        nsm.OnApplyState += Restore;
        nsm.OnGetInputs += Collect;
        nsm.OnApplyInputs += ApplyInputs;
        nsm.OnApplyEvents += ApplyEvents;
        nsm.OnHistoryReset += ResetHistory;
        nsm.OnSimulationFault += RecordFault;
    }

    // Replace the boxed struct through the ref argument after changing fields.
    private void Capture(ref IGameState state) =>
        state = new CounterState { Value = counter };
    private void Restore(IGameState state) => counter = ((CounterState)state).Value;
    private void ResetHistory(int previousTick, StateFrameDTO frame) => Restore(frame.GameState);
    private void RecordFault(Exception error) => Failure = error;
    private void Collect(ref Dictionary<byte, IPlayerInput> inputs)
    {
        if (collectLocalInput)
            inputs[playerId] = new ButtonInput { Pressed = readCachedButton() };
    }
    private void ApplyInputs(Dictionary<byte, IPlayerInput> inputs)
    {
        IPlayerInput raw = inputs.TryGetValue(playerId, out var value)
            ? value : nsm.PredictInputForPlayer(playerId);
        if (((ButtonInput)raw).Pressed) counter++;
    }
    private void ApplyEvents(HashSet<IGameEvent> events)
    {
        foreach (CounterEvent item in events) counter += item.Amount;
    }

    public async Awaitable Start(ulong owningNgoClientId, CancellationToken cancellationToken)
    {
        try
        {
            if (nsm.IsServer)
                nsm.ConfigureInputPolicy(policy =>
                {
                    policy.AssignPlayer(playerId, owningNgoClientId);
                    policy.ValidateValue = (_, value) => value is ButtonInput;
                });
            await nsm.StartNetworkStateManager(
                typeof(CounterState), typeof(ButtonInput), typeof(CounterEvent));
            // Client startup creates its managers; readiness also needs the server baseline.
            while (!nsm.IsRunning)
            {
                if (Failure != null) throw new InvalidOperationException("Session failed", Failure);
                if (!nsm.IsSpawned) throw new InvalidOperationException("Session despawned");
                await Awaitable.NextFrameAsync(cancellationToken);
            }
        }
        catch { Stop(); throw; }
    }

    public void Stop()
    {
        if (stopped) return;
        stopped = true;
        if (nsm == null) return;
        // Stop simulation before detaching the callbacks needed to capture/restore it.
        nsm.enabled = false;
        if (nsm.IsSpawned)
        {
            if (nsm.IsServer) nsm.NetworkObject.Despawn();
            else nsm.NetworkManager.Shutdown();
        }
        nsm.OnGetGameState -= Capture;
        nsm.OnApplyState -= Restore;
        nsm.OnGetInputs -= Collect;
        nsm.OnApplyInputs -= ApplyInputs;
        nsm.OnApplyEvents -= ApplyEvents;
        nsm.OnHistoryReset -= ResetHistory;
        nsm.OnSimulationFault -= RecordFault;
    }
}
```

The owner should catch `Start` exceptions, show the connection failure, and call `Stop` when leaving the session or being destroyed. Pass a cancellation token tied to the owner's lifetime and a connection timeout. After startup, inspect `Failure` in the owner's `Update`; if set, call `Stop` and offer reconnection. The fault handler only records the exception so teardown happens after NSM finishes reporting it. A reconnect creates a new NGO object and a new `CounterSession` on every peer. Do not start the same session twice or attach handlers every frame. Prediction before the first input produces a newly constructed `ButtonInput`, whose `Pressed` is false.

This counter's event effects are entirely captured in its state, so restoring that state reverses them. If an event also creates objects or triggers reversible effects outside your state, implement `OnRollbackEvents` and restore their lifecycle. In `OnApplyState` and `OnHistoryReset`, reconstruct objects and register their IDs **before returning**; NSM restores the physics snapshot immediately afterward.

## Restore dynamic objects

Include every object's assigned byte ID, creation data, and reversible game state in your `IGameState` encoding. Register an object when simulation creates it, then capture its assigned ID:

```csharp
nsm.NetworkIdManager.RegisterGameObject(createdObject);
byte savedId = createdObject.GetComponent<NetworkId>().networkId;
// Store savedId and creation data in the next captured game state.
```

When removing an object, release its ID and disable it immediately so deferred Unity destruction cannot leave it participating in physics:

```csharp
nsm.NetworkIdManager.ReleaseNetworkId(savedId);
removedObject.SetActive(false);
UnityEngine.Object.Destroy(removedObject);
```

During state restoration, first remove objects absent from the saved state using that same sequence. For each saved object, look up `GetGameObjectByNetworkId(savedId)` and compare its creation identity and type with the saved creation data. Released byte IDs can be reused: a present mapping may belong to a different, later-created object. Remove mismatched objects, then recreate missing objects from the saved creation data and call `RegisterGameObject(restoredObject, savedId)` with the explicit original ID. Restore each object's reversible state before returning from the callback. Do not call `SetupInitialNetworkIds` during rollback: it resets the mapping. Automatic IDs are 1–254; register/release in matching simulation order on all peers and treat exhaustion as a session error. NGO-spawned objects also need your application's server-authoritative NGO lifecycle handling; this identity registry alone does not spawn network objects.

## Simulation and effects

- Put simulation logic in `OnApplyInputs`, `OnApplyEvents`, `OnPrePhysicsFrameUpdate`, or `OnPostPhysicsFrameUpdate`. Ordinary Unity `FixedUpdate` code is not replayed.
- Use `nsm.Random` for simulation randomness after startup. Rollback restores the tick's RNG context.
- Schedule events on the server with `nsm.ScheduleGameEvent(new CounterEvent { Amount = 50 })`. The default schedules the next simulation tick. Explicit ticks must be in the allowed future window.
- Use `OnFrameConfirmed` for irreversible effects, reading its captured `frame` rather than the current world. Supply your own external idempotency/persistence key; confirmation is session-local.
- Set `simulationLimits` before policy setup/startup. Limits are copied into the session. Live Inspector edits do not reconfigure it.

## Common mistakes

| Symptom | Check |
|---|---|
| MemoryPack types or generated methods are missing | Restore NuGet packages before opening Unity; remove the old Git MemoryPack package and duplicate Unsafe DLL. The generator must carry the `RoslynAnalyzer` label. |
| Startup says to spawn first | Wait for this peer's NSM `NetworkObject.IsSpawned`; starting only the NGO `NetworkManager` is not sufficient. |
| Client never runs | Start NSM on both peers, register the prefab, and check the server startup exception and NGO connection logs. |
| Remote input is rejected | Assign the player on the server to the correct NGO client ID and supply `ValidateValue`. Inspect `OnInputRejected`. |
| Captured struct never changes | Assign the modified struct back through the `ref IGameState` callback argument. Changing a local unboxed copy alone loses the update. |
| Missing players stop moving | `OnApplyInputs` supplies changes. Predict omitted players with `PredictInputForPlayer`. |
| Physics or effects diverge after replay | Reconstruct object lifecycle/IDs, capture all reversible state, and put simulation work in NSM's callbacks. |
| Recovery reports missing history | Handle `OnHistoryReset` with complete reconstruction or reconnect. Do not treat skipped speculative frames as confirmed. |

The [README contracts](../README.md#frame-and-rollback-callbacks) describe rollback ordering, retention, wire limits, and current global-state constraints in detail. [HARDENING](../HARDENING.md) records actual verification and its limits.
