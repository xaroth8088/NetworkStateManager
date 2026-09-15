using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace NSM.Tests
{
    [Category("BDD")]
    public class RecoveryScenarios
    {
        private SimulationMode previousMode;
        private bool previousSync;
        [SetUp] public void PrepareSimulation()
        {
            previousMode = Physics.simulationMode;
            previousSync = Physics.autoSyncTransforms;
            PhysicsManager.InitPhysics();
        }
        [TearDown] public void RestoreEnvironment()
        {
            Physics.simulationMode = previousMode;
            Physics.autoSyncTransforms = previousSync;
            TypeStore.Instance.ResetTypeStore();
        }

        [Test]
        public void GivenAnOutOfOrderDelta_WhenApplied_ThenAuthorityAndCurrentStateStayUnchanged()
        {
            var sim = new SimulationHarness(8, false);
            sim.Advance(3);
            Assert.Throws<InvalidOperationException>(() => sim.Manager.ProcessStateDeltaReceived(
                default, new GameEventsBuffer(), 9, 0, 2));
            Assert.That(sim.Value, Is.EqualTo(3));
            Assert.That(sim.Manager.LastAuthoritativeTick, Is.Zero);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void GivenEventsBeforeConfirmedHistory_WhenTheyArrive_ThenRetainedEventsAndStateArePreserved(int tick)
        {
            var sim = new SimulationHarness(8);
            sim.Advance(12);
            var events = sim.Manager.GameEventsBuffer;
            sim.Manager.ReplayDueToEvents(tick, new GameEventsBuffer(), 0);
            Assert.That(sim.Manager.GameEventsBuffer, Is.SameAs(events));
            Assert.That(sim.Value, Is.EqualTo(12));
        }

        [Test]
        public void GivenInputBeyondTheFutureWindow_WhenItArrives_ThenHistoryIsNotCreated()
        {
            var sim = new SimulationHarness(8);
            sim.Manager.ReplayDueToInputs(SimulationHarness.Press(), 9, 0, 0);
            Assert.That(sim.Inputs.Count, Is.Zero);
            Assert.That(sim.Value, Is.Zero);
        }

        [Test]
        public void GivenValidFutureInput_WhenItArrives_ThenItWaitsForItsTickBeforeAffectingState()
        {
            var sim = new SimulationHarness(8);
            sim.Advance(4);
            sim.Manager.ReplayDueToInputs(SimulationHarness.Press(), 6, 4, 0);
            Assert.That(sim.Value, Is.EqualTo(4));
            Assert.That(sim.Manager.RealGameTick, Is.EqualTo(4));
            Assert.That(sim.Inputs.GetInputsForTick(6).Count, Is.EqualTo(1));
            sim.Advance(2);
            Assert.That(sim.Value, Is.EqualTo(8));
        }

        [Test]
        public void GivenTheInitialFrame_WhenUndoIsRequested_ThenItRemainsTheInitialFrame()
        {
            var sim = new SimulationHarness();
            sim.Manager.UndoLastFrame();
            Assert.That(sim.Manager.GameTick, Is.Zero);
            Assert.That(sim.Value, Is.Zero);
            Assert.That(sim.UndoneEvents, Is.Empty);
        }

        [Test]
        public void GivenAnUnknownFrameMode_WhenRequested_ThenItCannotSilentlyProduceAFrame()
        {
            var sim = new SimulationHarness();
            Assert.Throws<InvalidOperationException>(() => sim.Manager.RunSingleGameFrame(0, (FrameRunMode)99));
            Assert.That(sim.States.Count, Is.EqualTo(1));
        }

        [Test]
        public void GivenInvalidEvents_WhenScheduled_ThenNeitherHistoryNorBudgetsAreConsumed()
        {
            var sim = new SimulationHarness();
            Assert.Throws<ArgumentNullException>(() => sim.Manager.ScheduleGameEvent(null, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => sim.Manager.ScheduleGameEvent(new TestGameEventDTO(), 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => sim.Manager.ScheduleGameEvent(new TestGameEventDTO(), 4097));
            Assert.That(sim.Manager.GameEventsBuffer.EventCount, Is.Zero);
            for (int i = 0; i < 256; i++) sim.Manager.ScheduleGameEvent(new TestGameEventDTO { EventValue = i }, 1);
            Assert.Throws<InvalidOperationException>(() => sim.Manager.ScheduleGameEvent(new TestGameEventDTO { EventValue = 257 }, 1));
            Assert.That(sim.Manager.GameEventsBuffer.EventCount, Is.EqualTo(256));
        }

        [TestCase(1, 0, 0)]
        [TestCase(1, 1, -1)]
        [TestCase(1, 1, 9)]
        [TestCase(1, int.MaxValue, 1)]
        public void GivenAnInvalidSnapshotClock_WhenReceived_ThenItFailsWithoutMovingTime(int frame, int now, int lag)
        {
            var sim = new SimulationHarness();
            Assert.Throws<InvalidOperationException>(() => sim.Manager.SyncToServerState(sim.States[0], new GameEventsBuffer(), frame, now, lag));
            Assert.That(sim.Manager.RealGameTick, Is.Zero);
            Assert.That(sim.Manager.IsReplaying, Is.False);
        }

        [Test]
        public void GivenReplayWorkBeyondTheBudget_WhenRequested_ThenNoPartialReplayOccurs()
        {
            var sim = new SimulationHarness();
            sim.Advance(2);
            Assert.Throws<InvalidOperationException>(() => sim.Manager.ReplayDueToEvents(2000, new GameEventsBuffer(), 0));
            Assert.That(sim.Value, Is.EqualTo(2));
            Assert.That(sim.Manager.RealGameTick, Is.EqualTo(2));
            Assert.That(sim.Manager.IsReplaying, Is.False);
        }

        [TestCase(0)]
        [TestCase(2)]
        [TestCase(-1)]
        public void GivenAnInvalidInputBatchSize_WhenAdmitted_ThenNoInputIsAccepted(int count)
        {
            var policy = new InputAdmission(new SimulationLimits { maxInputsPerMessage = 1 });
            policy.BeginUpdate(1);
            IReadOnlyDictionary<byte, IPlayerInput> inputs = count == -1 ? null :
                Enumerable.Range(0, count).ToDictionary(i => (byte)i, _ => (IPlayerInput)new TestPlayerInputDTO());
            Assert.That(policy.TryAccept(7, inputs, 1, 1, 0, typeof(TestPlayerInputDTO)), Is.EqualTo(InputRejection.InvalidCount));
        }

        [Test]
        public void GivenInputsStraddlingThePruneBoundary_WhenPruned_ThenTheBoundaryFrameRemains()
        {
            var buffer = new InputsBuffer();
            buffer.SetLocalInputs(SimulationHarness.Press().PlayerInputs, 1);
            buffer.SetLocalInputs(SimulationHarness.Press().PlayerInputs, 3);
            buffer.RemoveBefore(3);
            Assert.That(buffer.Keys, Is.EqualTo(new[] { 3 }));
        }

        [Test]
        public void GivenAMissingRigidbody_WhenRestored_ThenItWarnsWithoutThrowing()
        {
            LogAssert.Expect(LogType.Warning, "ApplyState was given a null rigidbody to restore to");
            Assert.DoesNotThrow(() => new RigidBodyStateDTO().ApplyState(null));
        }

        [UnityTest]
        public IEnumerator GivenAnEmptyEditorIdentity_WhenValidated_ThenDeferredGenerationCreatesAPersistentGuid()
        {
            var obj = new GameObject("identity validation");
            try
            {
                var id = obj.AddComponent<NetworkId>();
                typeof(NetworkId).GetField("uniqueID", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(id, "");
                typeof(NetworkId).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(id, null);
                yield return null;
                yield return null;
                Assert.That(Guid.TryParse(id.GUID, out _), Is.True);
            }
            finally { Object.DestroyImmediate(obj); }
        }

        [Test]
        public void GivenTheLibraryCallbackBridge_WhenFramesConfirmAndHistoryResets_ThenConsumersReceiveIndependentSnapshots()
        {
            _ = new SimulationHarness(); // Register the schema.
            var obj = new GameObject("callback bridge");
            try
            {
                var nsm = obj.AddComponent<NetworkStateManager>();
                var bridge = (IInternalNetworkStateManager)nsm;
                Assert.That(nsm.ConfirmedTick, Is.Zero);
                var frame = new StateFrameDTO { GameState = new TestGameStateDTO { testValue = 42 },
                    PhysicsState = new PhysicsStateDTO { RigidBodyStates = new() }, AppliedEvents = new() { new TestGameEventDTO() } };
                Assert.That(bridge.RestoreBaseline(0, frame), Is.False);
                int resetTick = -1, confirmedTick = -1;
                nsm.OnHistoryReset += (tick, snapshot) => { resetTick = tick; Assert.That(((TestGameStateDTO)snapshot.GameState).testValue, Is.EqualTo(42)); };
                nsm.OnFrameConfirmed += (tick, snapshot) => { confirmedTick = tick; snapshot.AppliedEvents.Clear(); };
                Assert.That(bridge.RestoreBaseline(7, frame), Is.True);
                bridge.ConfirmFrame(8, frame);
                Assert.That(resetTick, Is.EqualTo(7));
                Assert.That(confirmedTick, Is.EqualTo(8));
                Assert.That(frame.AppliedEvents.Count, Is.EqualTo(1));
                bool applied = false;
                nsm.OnApplyState += _ => applied = true;
                nsm.ApplyState(null);
                Assert.That(applied, Is.False);
            }
            finally { Object.DestroyImmediate(obj); }
        }

        [UnityTest]
        public IEnumerator GivenIdentityWorkOnABackgroundThread_WhenDeferred_ThenUnityObjectsAreUpdatedOnTheMainThread()
        {
            var obj = new GameObject("background identity work");
            try
            {
                var id = obj.AddComponent<NetworkId>();
                string previous = id.GUID;
                var deferred = typeof(NetworkId).GetMethod("DeferredSet", BindingFlags.Instance | BindingFlags.NonPublic);
                var operation = System.Threading.Tasks.Task.Run(async () => await (Awaitable)deferred.Invoke(id, null));
                for (int i = 0; i < 100 && !operation.IsCompleted; i++) yield return null;
                Assert.That(operation.IsCompleted, Is.True);
                operation.GetAwaiter().GetResult();
                Assert.That(Guid.TryParse(id.GUID, out _), Is.True);
                Assert.That(id.GUID, Is.Not.EqualTo(previous));
            }
            finally { Object.DestroyImmediate(obj); }
        }

        [Test]
        public void GivenAStricterSimulationWindowThanAdmission_WhenFutureInputPassesAdmission_ThenTheSimulationGuardStillRejectsIt()
        {
            // Deliberately isolate the two guard layers with different limits.
            // Normal startup gives both the same validated configuration.
            _ = new SimulationHarness();
            var obj = new GameObject("independent input guards");
            try
            {
                var nsm = obj.AddComponent<NetworkStateManager>();
                nsm.ConfigureInputPolicy(policy => { policy.AssignPlayer(1, 7); policy.ValidateValue = (_, _) => true; });
                var inputs = new InputsBuffer();
                var manager = new GameStateManager(nsm, new GameEventsBuffer(), inputs, new StateBuffer(), new NetworkIdManager(nsm),
                    default, new SimulationLimits { futureInputTicks = 0 });
                typeof(NetworkStateManager).GetField("gameStateManager", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(nsm, manager);
                nsm.InputPolicy.BeginUpdate(0);
                var rpc = new Unity.Netcode.RpcParams { Receive = new Unity.Netcode.RpcReceiveParams { SenderClientId = 7 } };
                typeof(NetworkStateManager).GetMethod("RunJobSetPlayerInputsServer", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(nsm, new object[] { SimulationHarness.Press(), 1, rpc });
                Assert.That(inputs.Count, Is.Zero);
                Assert.That(manager.RealGameTick, Is.Zero);
            }
            finally { Object.DestroyImmediate(obj); }
        }

        [Test]
        public void GivenVerboseReplayLogging_WhenHistoryRewinds_ThenMessagesIdentifyBothTicksAndReplayContext()
        {
            _ = new SimulationHarness();
            var obj = new GameObject("replay logging");
            var messages = new List<string>();
            void Observe(string message, string trace, LogType type) { if (type == LogType.Log) messages.Add(message); }
            Application.logMessageReceived += Observe;
            try
            {
                var nsm = obj.AddComponent<NetworkStateManager>();
                var manager = new GameStateManager(nsm, new GameEventsBuffer(), new InputsBuffer(), new StateBuffer(), new NetworkIdManager(nsm), default);
                typeof(NetworkStateManager).GetField("gameStateManager", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(nsm, manager);
                manager.SetRandomBase(42);
                nsm.OnGetGameState += (ref IGameState state) => state = new TestGameStateDTO();
                manager.CaptureInitialFrame();
                for (int i = 0; i < 4; i++) manager.RunFixedUpdate();
                nsm.verboseLogging = true;
                manager.ReplayDueToInputs(SimulationHarness.Press(), 2, 4, 0);
                Assert.That(messages.Any(m => m.Contains("**REPLAY**")), Is.True);
                Assert.That(messages.Any(m => m.StartsWith("** 4 (") && m.Contains("**REPLAY**")), Is.True);
                Assert.That(nsm.isReplaying, Is.False);
            }
            finally { Application.logMessageReceived -= Observe; Object.DestroyImmediate(obj); }
        }
    }
}
