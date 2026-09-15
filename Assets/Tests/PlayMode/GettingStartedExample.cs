// Compiled usage guide fixture. Update with scripts/codex/check-usage-example.py --update.
namespace NSM.Tests.Documentation
{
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
}
namespace NSM.Tests.Documentation
{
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
}
