using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace NSM.Tests
{
    /// <summary>Actual NGO loopback delivery with one shared DTO schema and no physics world.</summary>
    [Category("BDD")]
    public class TransportScenarios
    {
        private NetworkManager host, client;
        private NetworkStateManager server, peer;
        private SimulationMode previousPhysics;
        private bool previousAutoSync;
        private readonly List<GameObject> owned = new();

        [UnitySetUp]
        public IEnumerator GivenAConnectedHostAndClient()
        {
            previousPhysics = Physics.simulationMode;
            previousAutoSync = Physics.autoSyncTransforms;
            var prefab = Resources.Load<GameObject>("NSMIntegrationFixture");
            Assert.That(prefab, Is.Not.Null);
            var instance = Object.Instantiate(prefab);
            owned.Add(instance);
            server = instance.GetComponent<NetworkStateManager>();
            ushort port;
            using (var socket = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
                port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
            host = CreateManager("BDD host", prefab, port);
            Assert.That(host.StartHost(), Is.True);
            instance.SetActive(true);
            Assert.That(server.IsSpawned, Is.True);
            client = CreateManager("BDD client", prefab, port);
            Assert.That(client.StartClient(), Is.True);
            yield return Until(() => client.IsConnectedClient && client.SpawnManager.SpawnedObjects.Count > 0);
            peer = client.SpawnManager.SpawnedObjects.Values.Select(obj => obj.GetComponent<NetworkStateManager>()).Single(obj => obj != null);
            owned.Add(peer.gameObject);
            foreach (var nsm in new[] { server, peer })
            {
                nsm.sendStateDeltaEveryNFrames = 2;
                nsm.sendFullStateEveryNFrames = 6;
                nsm.simulationLimits = new SimulationLimits { historyTicks = 32 };
                nsm.verboseLogging = false;
            }
        }

        [UnityTest]
        public IEnumerator GivenAReadyPeer_WhenSnapshotsInputsAndEventsCrossTheWire_ThenTheClientReconcilesToServerHistory()
        {
            // Independent scalar state avoids claiming multi-world physics support.
            int hostValue = 7, peerValue = -1;
            bool pressed = false;
            server.OnGetGameState += (ref IGameState state) => state = new CounterState { Value = hostValue };
            server.OnApplyState += state => hostValue = ((CounterState)state).Value;
            server.OnPrePhysicsFrameUpdate += () => hostValue++;
            server.OnApplyEvents += events => hostValue += events.Cast<CounterEvent>().Sum(e => e.Amount);
            server.OnGetInputs += (ref Dictionary<byte, IPlayerInput> inputs) => inputs[1] = new ButtonInput { Pressed = pressed };
            peer.OnGetGameState += (ref IGameState state) => state = new CounterState { Value = peerValue };
            peer.OnApplyState += state => peerValue = ((CounterState)state).Value;
            peer.OnPrePhysicsFrameUpdate += () => peerValue++;
            peer.OnApplyEvents += events => peerValue += events.Cast<CounterEvent>().Sum(e => e.Amount);
            peer.OnGetInputs += (ref Dictionary<byte, IPlayerInput> inputs) => inputs[2] = new ButtonInput { Pressed = pressed };
            server.ConfigureInputPolicy(policy =>
            {
                policy.AssignPlayer(2, client.LocalClientId);
                policy.ValidateValue = (_, input) => input is ButtonInput;
            });

            yield return Start(peer);
            yield return Start(server);
            yield return Until(() => peer.IsRunning);
            int eventTick = server.GameTick + 8;
            server.ScheduleGameEvent(new CounterEvent { Amount = 50 }, eventTick);
            // Removal travels over the event RPC too, and must preserve the other event.
            server.ScheduleGameEvent(new CounterEvent { Amount = 999 }, eventTick);
            server.RemoveEventAtTick(eventTick, e => ((CounterEvent)e).Amount == 999);
            pressed = true;
            yield return Until(() => Manager(peer).LastAuthoritativeTick >= eventTick + 8);

            int authoritativeTick = Manager(peer).LastAuthoritativeTick;
            Assert.That(((CounterState)Manager(peer).GetStateFrame(authoritativeTick).GameState).Value,
                Is.EqualTo(((CounterState)Manager(server).GetStateFrame(authoritativeTick).GameState).Value));
            Assert.That(peerValue, Is.EqualTo(7 + peer.GameTick + 50));
            Assert.That(hostValue, Is.EqualTo(7 + server.GameTick + 50));
            Assert.That(((ButtonInput)server.PredictInputForPlayer(2)).Pressed, Is.True);
            Assert.That(((ButtonInput)peer.PredictInputForPlayer(1)).Pressed, Is.True);
            Assert.That(peer.IsRunning && server.IsRunning, Is.True);

            // Explicit full-baseline requests use NGO sender identity and the server's retained delta base.
            var request = typeof(NetworkStateManager).GetMethod("RequestFullStateUpdateServerRpc", BindingFlags.Instance | BindingFlags.NonPublic);
            request.Invoke(peer, new object[] { default(RpcParams) });
            yield return Until(() => Manager(peer).LastAuthoritativeTick > authoritativeTick);
            Assert.That(peer.IsRunning, Is.True);
        }

        [UnityTearDown]
        public IEnumerator ReleaseBothPeers()
        {
            if (client != null) client.Shutdown();
            if (host != null) host.Shutdown();
            yield return Until(() => (client == null || !client.IsListening) && (host == null || !host.IsListening));
            foreach (var obj in owned) if (obj != null) Object.DestroyImmediate(obj);
            owned.Clear();
            TypeStore.Instance.ResetTypeStore();
            Physics.simulationMode = previousPhysics;
            Physics.autoSyncTransforms = previousAutoSync;
        }

        [UnityTest]
        public IEnumerator GivenThePublishedUsageExample_WhenBothPeersStartAndStop_ThenReadinessStateAndTeardownWorkAsDocumented()
        {
            bool pressed = true;
            var serverSession = new Documentation.CounterSession(server, 1, true, () => pressed);
            var clientSession = new Documentation.CounterSession(peer, 1, false, () => false);
            using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                var clientStart = clientSession.Start(host.LocalClientId, timeout.Token).GetAwaiter();
                var serverStart = serverSession.Start(host.LocalClientId, timeout.Token).GetAwaiter();
                yield return Until(() => clientStart.IsCompleted && serverStart.IsCompleted);
                clientStart.GetResult();
                serverStart.GetResult();
                Assert.That(peer.IsRunning && server.IsRunning, Is.True);
                Assert.That(peer.NetworkIdManager, Is.Not.Null);
                Assert.That(peer.Random, Is.Not.Null);
                Assert.That(peer.isReplaying, Is.False);
                yield return Until(() => Manager(peer).LastAuthoritativeTick >= 8);
                int tick = Manager(peer).LastAuthoritativeTick;
                Assert.That(((Documentation.CounterState)Manager(peer).GetStateFrame(tick).GameState).Value,
                    Is.EqualTo(((Documentation.CounterState)Manager(server).GetStateFrame(tick).GameState).Value));
                Assert.That(((Documentation.CounterState)Manager(peer).GetStateFrame(tick).GameState).Value, Is.GreaterThan(0));
                Assert.That(clientSession.Failure, Is.Null);
                Assert.That(serverSession.Failure, Is.Null);
            }
            finally { clientSession.Stop(); serverSession.Stop(); }
            yield return Until(() => !client.IsListening);
            clientSession.Stop();
            serverSession.Stop();
            Assert.That(peer == null || !peer.IsRunning, Is.True);
            Assert.That(server == null || !server.IsRunning, Is.True);
        }

        [UnityTest]
        public IEnumerator GivenMissingSnapshots_WhenPredictionReachesItsWindow_ThenItPausesAndRequestsARecoverableBaseline()
        {
            server.OnGetGameState += (ref IGameState state) => state = new CounterState { Value = 17 };
            peer.OnGetGameState += (ref IGameState state) => state = new CounterState();
            yield return Start(peer);
            yield return Start(server);
            yield return Until(() => peer.IsRunning && Manager(peer).LastAuthoritativeTick >= 6);
            server.enabled = false;
            // Let already-sent snapshots arrive before observing prediction's ceiling.
            yield return new WaitForSeconds(0.1f);
            yield return Until(() => peer.GameTick == Manager(peer).LastAuthoritativeTick + 32);
            int stalledTick = peer.GameTick;
            yield return new WaitForSeconds(0.1f);
            Assert.That(peer.GameTick, Is.EqualTo(stalledTick));
            var requests = (Queue<RPCQueueJob>)typeof(NetworkStateManager)
                .GetField("rpcQueue", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(server);
            yield return Until(() => requests.Any(job => job is RPCQueueJobRequestFullStateUpdateServerRpc));
            // Process only the received request. Periodic server snapshots remain disabled.
            server.ProcessRPCQueue();
            yield return Until(() => peer.GameTick < stalledTick);
            Assert.That(peer.IsRunning, Is.True);
            server.enabled = true;
        }

        private NetworkManager CreateManager(string name, GameObject prefab, ushort port)
        {
            var obj = new GameObject(name);
            owned.Add(obj);
            var manager = obj.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { EnableSceneManagement = false };
            var transport = obj.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
            manager.NetworkConfig.NetworkTransport = transport;
            manager.AddNetworkPrefab(prefab);
            return manager;
        }

        [UnityTest]
        public IEnumerator GivenInvalidStartupAndALiveSession_WhenStartedOrReconfigured_ThenLifecycleGuardsRejectTheOperation()
        {
            var unspawnedObject = new GameObject("unspawned lifecycle");
            owned.Add(unspawnedObject);
            var unspawned = unspawnedObject.AddComponent<NetworkStateManager>();
            var missingSpawn = unspawned.StartNetworkStateManager(typeof(CounterState), typeof(ButtonInput), typeof(CounterEvent)).GetAwaiter();
            Assert.That(missingSpawn.IsCompleted, Is.True);
            Assert.Throws<InvalidOperationException>(() => missingSpawn.GetResult());
            foreach (int invalidCadence in new[] { 0, 32 })
            {
                server.sendStateDeltaEveryNFrames = invalidCadence;
                var invalid = server.StartNetworkStateManager(typeof(CounterState), typeof(ButtonInput), typeof(CounterEvent)).GetAwaiter();
                Assert.That(invalid.IsCompleted, Is.True);
                Assert.Throws<InvalidOperationException>(() => invalid.GetResult());
                Assert.That(server.IsRunning, Is.False);
            }
            server.sendStateDeltaEveryNFrames = 2;
            yield return Start(peer);
            yield return Start(server);
            yield return Until(() => peer.IsRunning);
            var repeated = server.StartNetworkStateManager(typeof(CounterState), typeof(ButtonInput), typeof(CounterEvent)).GetAwaiter();
            Assert.Throws<InvalidOperationException>(() => repeated.GetResult());
            Assert.Throws<InvalidOperationException>(() => server.ConfigureInputPolicy(_ => { }));
            var lag = Assert.Throws<TargetInvocationException>(() => Invoke(server, "GetEstimatedLag"));
            Assert.That(lag.InnerException.Message, Does.Contain("host"));
            Assert.That(server.IsRunning, Is.True);
        }

        [UnityTest]
        public IEnumerator GivenMessagesBeforeReadiness_WhenStartupArrives_ThenClientWorkWaitsAndPrematureRequestsAreIgnored()
        {
            yield return Start(peer);
            Invoke(peer, "SetPlayerInputsServerRpc", new PlayerInputsDTO(), 1, default(RpcParams));
            Invoke(peer, "RequestFullStateUpdateServerRpc", default(RpcParams));
            yield return new WaitForSeconds(0.1f);
            Assert.That(Queue(server), Is.Empty);
            Assert.That(peer.TryEnqueue(new RPCQueueJobSyncGameEventsToClientsClientRpc(0, new GameEventsBuffer())), Is.True);
            peer.ProcessRPCQueue();
            Assert.That(peer.IsRunning, Is.False);
            Assert.That(Queue(peer).Count, Is.EqualTo(1));
            yield return Start(server);
            yield return Until(() => peer.IsRunning && Queue(peer).Count == 0);
            Assert.That(peer.IsRunning, Is.True);
        }

        [UnityTest]
        public IEnumerator GivenStaleFutureAndCorruptReceivedJobs_WhenProcessed_ThenTheClientPreservesAuthorityAndRequestsRecovery()
        {
            yield return Start(peer);
            yield return Start(server);
            yield return Until(() => peer.IsRunning && Manager(peer).LastAuthoritativeTick >= 6);
            server.enabled = false;
            peer.enabled = false;
            yield return new WaitForSeconds(0.1f);
            peer.ProcessRPCQueue();
            int tick = peer.GameTick;
            int authoritative = Manager(peer).LastAuthoritativeTick;
            var inputs = new PlayerInputsDTO { PlayerInputs = new() { [2] = new ButtonInput { Pressed = true } } };
            var jobs = new RPCQueueJob[] {
                new RPCQueueJobForwardPlayerInputsClientRpc(inputs, 1, tick + 33),
                new RPCQueueJobForwardPlayerInputsClientRpc(inputs, 0, tick),
                new RPCQueueJobSyncGameEventsToClientsClientRpc(tick + 33, new GameEventsBuffer()),
                new RPCQueueJobSyncGameEventsToClientsClientRpc(authoritative - 1, new GameEventsBuffer()),
                new RPCQueueJobProcessStateDeltaUpdateClientRpc(default, new GameEventsBuffer(), authoritative),
                new RPCQueueJobProcessStateDeltaUpdateClientRpc(default, new GameEventsBuffer(), authoritative + 4),
                new RPCQueueJobProcessStateDeltaUpdateClientRpc(default, new GameEventsBuffer(), authoritative + 2)
            };
            foreach (var job in jobs) Assert.That(peer.TryEnqueue(job), Is.True);
            peer.ProcessRPCQueue();
            Assert.That(Queue(peer), Is.Empty);
            Assert.That(peer.IsRunning, Is.True);
            Assert.That(Manager(peer).LastAuthoritativeTick, Is.EqualTo(authoritative));
            Assert.That(peer.GameTick, Is.EqualTo(tick));
            yield return Until(() => Queue(server).Any(job => job is RPCQueueJobRequestFullStateUpdateServerRpc));
            Assert.That(Queue(server).Count(job => job is RPCQueueJobRequestFullStateUpdateServerRpc), Is.EqualTo(1), "Recovery requests are throttled");
            peer.maxFramesWithoutHearingFromServer = -1;
            LogAssert.Expect(LogType.Warning, $"Haven't heard from the server since {authoritative}");
            Invoke(peer, "ClientFixedUpdate");
            Assert.That(peer.GameTick, Is.EqualTo(tick + 1));
            peer.maxFramesWithoutHearingFromServer = 40;
            // Unknown jobs are reported and consumed rather than wedging the queue.
            LogAssert.Expect(LogType.Error, "Unknown RPC job type: NSM.RPCQueueJob");
            peer.TryEnqueue(new RPCQueueJob());
            peer.ProcessRPCQueue();
            Assert.That(Queue(peer), Is.Empty);
            // Queue pressure also requests recovery without exceeding the configured cap.
            for (int i = 0; i < 128; i++) Assert.That(peer.TryEnqueue(new RPCQueueJob()), Is.True);
            Assert.That(peer.TryEnqueue(new RPCQueueJob()), Is.False);
            Assert.That(Queue(peer).Count, Is.EqualTo(128));
            server.ProcessRPCQueue();
            // Internal request jobs may be enqueued without a separate pending reservation.
            var rpc = new RpcParams { Receive = new RpcReceiveParams { SenderClientId = client.LocalClientId } };
            Assert.That(server.TryEnqueue(new RPCQueueJobRequestFullStateUpdateServerRpc(rpc)), Is.True);
            Assert.DoesNotThrow(() => server.ProcessRPCQueue());
        }

        [UnityTest]
        public IEnumerator GivenAConfirmationWindowAndATerminalFault_WhenSimulationRuns_ThenFramesConfirmOnceAndFaultedWorkIsRejected()
        {
            var confirmations = new List<int>();
            int faults = 0;
            server.OnFrameConfirmed += (tick, _) => confirmations.Add(tick);
            server.OnSimulationFault += _ => faults++;
            yield return Start(peer);
            yield return Start(server);
            yield return Until(() => server.GameTick >= 36);
            Assert.That(server.ConfirmedTick, Is.GreaterThanOrEqualTo(4));
            Assert.That(confirmations, Is.EqualTo(Enumerable.Range(1, server.ConfirmedTick)));
            server.OnPrePhysicsFrameUpdate += () => throw new InvalidOperationException("BDD terminal fault");
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("InvalidOperationException: BDD terminal fault"));
            yield return Until(() => faults == 1);
            int stopped = server.GameTick;
            Assert.That(server.TryEnqueue(new RPCQueueJob()), Is.False);
            server.ProcessRPCQueue();
            yield return null;
            Assert.That(server.GameTick, Is.EqualTo(stopped));
            Assert.That(server.IsRunning, Is.False);
            Assert.That(faults, Is.EqualTo(1));
        }

        private static Queue<RPCQueueJob> Queue(NetworkStateManager nsm) =>
            (Queue<RPCQueueJob>)typeof(NetworkStateManager).GetField("rpcQueue", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(nsm);

        private static object Invoke(NetworkStateManager nsm, string method, params object[] arguments) =>
            typeof(NetworkStateManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(nsm, arguments);

        private static GameStateManager Manager(NetworkStateManager nsm) =>
            (GameStateManager)typeof(NetworkStateManager).GetField("gameStateManager", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(nsm);

        private static IEnumerator Start(NetworkStateManager nsm)
        {
            var operation = nsm.StartNetworkStateManager(typeof(CounterState), typeof(ButtonInput), typeof(CounterEvent));
            var awaiter = operation.GetAwaiter();
            yield return Until(() => awaiter.IsCompleted);
            awaiter.GetResult();
        }

        private static IEnumerator Until(Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + 10;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, "Timed out waiting for NGO loopback behavior");
        }

        public struct CounterState : IGameState
        {
            public int Value;
            public byte[] GetBinaryRepresentation() => BitConverter.GetBytes(Value);
            public void RestoreFromBinaryRepresentation(byte[] bytes) => Value = BitConverter.ToInt32(bytes, 0);
        }

        public struct ButtonInput : IPlayerInput
        {
            public bool Pressed;
            public bool Equals(IPlayerInput other) => other is ButtonInput input && input.Pressed == Pressed;
            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter => serializer.SerializeValue(ref Pressed);
        }

        public struct CounterEvent : IGameEvent
        {
            public int Amount;
            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter => serializer.SerializeValue(ref Amount);
        }
    }
}
