using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;

namespace NSM.Tests
{
    /// <summary>Executable Given/When/Then contracts for consumer configuration and wire data.</summary>
    [TestFixture, Category("BDD")]
    public class BehaviorScenarios
    {
        [SetUp]
        public void GivenTheConsumerSchema()
        {
            TypeStore.Instance.GameStateType = typeof(TestGameStateDTO);
            TypeStore.Instance.PlayerInputType = typeof(TestPlayerInputDTO);
            TypeStore.Instance.GameEventType = typeof(TestGameEventDTO);
        }

        [TearDown]
        public void ReleaseTheConsumerSchema() => TypeStore.Instance.ResetTypeStore();

        [TestCase("", 0)]
        [TestCase("123456789", 244)]
        public void GivenAKnownCrc8Vector_WhenTheWireChecksumIsComputed_ThenItMatchesTheProtocol(string text, int expected)
        {
            Assert.That(Crc8.Compute(System.Text.Encoding.ASCII.GetBytes(text)), Is.EqualTo((byte)expected));
        }

        [TestCase("historyTicks", 1)]
        [TestCase("historyTicks", 4097)]
        [TestCase("futureInputTicks", -1)]
        [TestCase("futureInputTicks", 257)]
        [TestCase("maxInputsPerMessage", 0)]
        [TestCase("maxInputsPerMessage", 257)]
        [TestCase("maxQueuedMessages", 0)]
        [TestCase("maxQueuedMessages", 4097)]
        [TestCase("maxQueuedMessagesPerClient", 0)]
        [TestCase("maxQueuedMessagesPerClient", 4097)]
        [TestCase("maxMessagesPerUpdate", 0)]
        [TestCase("maxMessagesPerUpdate", 129)]
        [TestCase("maxMessagesPerClientPerUpdate", 0)]
        [TestCase("maxMessagesPerClientPerUpdate", 17)]
        [TestCase("maxReplayTicksPerUpdate", 1023)]
        [TestCase("maxReplayTicksPerUpdate", 65537)]
        [TestCase("maxFutureEventTicks", 0)]
        [TestCase("maxFutureEventTicks", 65537)]
        [TestCase("maxEventsPerTick", 0)]
        [TestCase("maxEventsPerTick", 4097)]
        [TestCase("maxBufferedEvents", 255)]
        [TestCase("maxBufferedEvents", 65537)]
        public void GivenAnOutOfRangeBudget_WhenStartingAPolicy_ThenTheOffendingSettingIsReported(string setting, int value)
        {
            // Given a single invalid setting in an otherwise valid configuration.
            var limits = new SimulationLimits();
            typeof(SimulationLimits).GetField(setting).SetValue(limits, value);

            // When the configuration is accepted for a new session, then identify its error.
            var error = Assert.Throws<ArgumentOutOfRangeException>(() => new InputAdmission(limits));
            Assert.That(error.ParamName, Is.EqualTo(setting));
        }

        [Test]
        public void GivenCopiedLimits_WhenTheInspectorChanges_ThenAnActivePolicyRetainsItsBudget()
        {
            var limits = new SimulationLimits { futureInputTicks = 0 };
            var policy = new InputAdmission(limits);
            policy.AssignPlayer(1, 7);
            policy.ValidateValue = (_, _) => true;
            policy.BeginUpdate(10);
            limits.futureInputTicks = 8;

            Assert.That(Admit(policy, 11), Is.EqualTo(InputRejection.InvalidTick));
            Assert.That(Admit(policy, 10), Is.EqualTo(InputRejection.None));
        }

        [Test]
        public void GivenNoUpdate_WhenInputArrives_ThenItIsRejectedWithoutReservingTheSeat()
        {
            var policy = Policy();
            Assert.That(Admit(policy), Is.EqualTo(InputRejection.NotReady));
            policy.BeginUpdate(10);
            Assert.That(Admit(policy), Is.EqualTo(InputRejection.None));
        }

        [Test]
        public void GivenARevokedSeat_WhenItsFormerOwnerSubmits_ThenOnlyThatSeatIsRejected()
        {
            var policy = Policy();
            policy.AssignPlayer(2, 7);
            policy.BeginUpdate(10);
            policy.RemovePlayer(1);
            Assert.That(Admit(policy), Is.EqualTo(InputRejection.UnknownPlayer));
            Assert.That(Admit(policy, player: 2), Is.EqualTo(InputRejection.None));
        }

        [Test]
        public void GivenAReusedPolicy_WhenTheSessionResets_ThenReadinessAndDuplicateHistoryReset()
        {
            var policy = Policy();
            policy.BeginUpdate(10);
            Assert.That(Admit(policy), Is.EqualTo(InputRejection.None));
            policy.ResetSession();
            Assert.That(Admit(policy), Is.EqualTo(InputRejection.NotReady));
            policy.BeginUpdate(10);
            Assert.That(Admit(policy), Is.EqualTo(InputRejection.None));
        }

        [Test]
        public void GivenRemoteAuthority_WhenALocalSeatCollectsInput_ThenForwardedInputCannotOverwriteIt()
        {
            var buffer = new InputsBuffer();
            buffer.SetLocalInputs(Inputs(true), 3);
            buffer.SetPlayerInputsAtTick(new PlayerInputsDTO { PlayerInputs = Inputs(false) }, 3);
            Assert.That(((TestPlayerInputDTO)buffer.GetInputsForTick(3)[1]).buttonWasPressed, Is.True);
        }

        [Test]
        public void GivenLocalInputStops_WhenTheNextDiffIsBuilt_ThenAReleaseIsSentOnce()
        {
            var buffer = new InputsBuffer();
            buffer.SetLocalInputs(Inputs(true), 3);
            var released = buffer.GetMinimalInputsDiff(4);
            Assert.That(released.Keys, Is.EquivalentTo(new byte[] { 1 }));
            Assert.That(((TestPlayerInputDTO)released[1]).buttonWasPressed, Is.False);
            Assert.That(buffer.GetMinimalInputsDiff(5), Is.Empty);
        }

        [Test]
        public void GivenOnlyRemoteChanges_WhenTheLocalDiffIsBuilt_ThenNoRemoteInputsAreSent()
        {
            var buffer = new InputsBuffer();
            buffer.SetPlayerInputsAtTick(new PlayerInputsDTO { PlayerInputs = Inputs(true) }, 3);
            Assert.That(buffer.GetMinimalInputsDiff(3), Is.Empty);
            Assert.That(buffer.GetMinimalInputsDiff(4), Is.Empty);
        }

        [Test]
        public void GivenAPrunedPredictionBaseline_WhenHistoryResets_ThenOldInputsCannotLeakIntoTheNewSession()
        {
            var buffer = new InputsBuffer();
            buffer.SetLocalInputs(Inputs(true), 3);
            buffer.RemoveBefore(4);
            buffer.RemoveBefore(2);
            Assert.That(((TestPlayerInputDTO)buffer.PredictInput(1, 4)).buttonWasPressed, Is.True);
            Assert.That(((TestPlayerInputDTO)buffer.PredictInput(1, 2)).buttonWasPressed, Is.False);
            buffer.Reset();
            Assert.That(buffer.Count, Is.Zero);
            Assert.That(((TestPlayerInputDTO)buffer.PredictInput(1, 4)).buttonWasPressed, Is.False);
        }

        [Test]
        public void GivenEventsAtSeveralTicks_WhenTheyCrossTheWire_ThenValuesRoundTripAndOldReceiverDataIsReplaced()
        {
            var events = new GameEventsBuffer();
            events[3].Add(new TestGameEventDTO { EventValue = 17 });
            events[3].Add(new TestGameEventDTO { EventValue = -9 });
            events[7].Add(new TestGameEventDTO { EventValue = 42 });
            _ = events[4]; // Reading an empty tick must not put an empty bucket on the wire.
            using var writer = new FastBufferWriter(1024, Allocator.Temp);
            writer.WriteNetworkSerializable(events);
            var receiver = new GameEventsBuffer();
            receiver[99].Add(new TestGameEventDTO { EventValue = 99 });
            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializableInPlace(ref receiver);

            Assert.That(receiver.Count, Is.EqualTo(2));
            Assert.That(receiver.EventCount, Is.EqualTo(3));
            Assert.That(receiver[3].Cast<TestGameEventDTO>().Select(e => e.EventValue), Is.EquivalentTo(new[] { 17, -9 }));
            Assert.That(receiver[7].Single(), Is.EqualTo(new TestGameEventDTO { EventValue = 42 }));
            Assert.That(events.Count, Is.EqualTo(2));
        }

        [TestCase(-1, 0)]
        [TestCase(1, -1)]
        [TestCase(1, 4097)]
        public void GivenInvalidEventTickOrCount_WhenDecoded_ThenThePacketIsRejected(int tick, int count)
        {
            using var writer = new FastBufferWriter(16, Allocator.Temp);
            writer.WriteValueSafe(1);
            writer.WriteValueSafe(tick);
            writer.WriteValueSafe(count);
            var bytes = writer.ToArray();
            Assert.Throws<InvalidOperationException>(() => ReadEvents(bytes));
        }

        [Test]
        public void GivenDuplicateEventTicks_WhenDecoded_ThenThePacketIsRejected()
        {
            using var writer = new FastBufferWriter(32, Allocator.Temp);
            writer.WriteValueSafe(2);
            writer.WriteValueSafe(3);
            writer.WriteValueSafe(0);
            writer.WriteValueSafe(3);
            writer.WriteValueSafe(0);
            var bytes = writer.ToArray();
            Assert.Throws<InvalidOperationException>(() => ReadEvents(bytes));
        }

        private static void ReadEvents(byte[] bytes)
        {
            using var reader = new FastBufferReader(bytes, Allocator.Temp);
            reader.ReadNetworkSerializable(out GameEventsBuffer _);
        }

        private static InputAdmission Policy()
        {
            var policy = new InputAdmission(new SimulationLimits());
            policy.AssignPlayer(1, 7);
            policy.ValidateValue = (_, _) => true;
            return policy;
        }

        private static Dictionary<byte, IPlayerInput> Inputs(bool pressed, byte player = 1) =>
            new() { [player] = new TestPlayerInputDTO { buttonWasPressed = pressed } };

        private static InputRejection Admit(InputAdmission policy, int tick = 10, byte player = 1) =>
            policy.TryAccept(7, Inputs(true, player), tick, 10, 0, typeof(TestPlayerInputDTO));
    }
}
