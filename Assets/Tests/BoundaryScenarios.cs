using System;
using System.Collections.Generic;
using System.Linq;
using NSubstitute;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace NSM.Tests
{
    [Category("BDD")]
    public class BoundaryScenarios
    {
        [SetUp]
        public void GivenTheCounterSchema()
        {
            TypeStore.Instance.GameStateType = typeof(TestGameStateDTO);
            TypeStore.Instance.PlayerInputType = typeof(TestPlayerInputDTO);
            TypeStore.Instance.GameEventType = typeof(TestGameEventDTO);
        }

        [TearDown]
        public void ResetSchema() => TypeStore.Instance.ResetTypeStore();

        [Test]
        public void GivenAnUninitializedFrame_WhenRead_ThenNoGameStateIsInvented() =>
            Assert.That(new StateFrameDTO().GameState, Is.Null);

        [Test]
        public void GivenAnExistingFrame_WhenAStateWriterReturnsNull_ThenItFailsWithoutLosingThePreviousState()
        {
            var frame = new StateFrameDTO { GameState = new TestGameStateDTO { testValue = 42 } };
            Assert.Throws<InvalidOperationException>(() => frame.GameState = new NullState());
            Assert.That(((TestGameStateDTO)frame.GameState).testValue, Is.EqualTo(42));
            Assert.Throws<ArgumentNullException>(() => frame.GameState = null);
        }

        [TestCase("state")]
        [TestCase("input")]
        [TestCase("event")]
        public void GivenAReferenceTypeSchema_WhenRegistered_ThenItIsRejectedAndThePreviousSchemaSurvives(string kind)
        {
            Assert.Throws<Exception>(() =>
            {
                if (kind == "state") TypeStore.Instance.GameStateType = typeof(string);
                else if (kind == "input") TypeStore.Instance.PlayerInputType = typeof(string);
                else TypeStore.Instance.GameEventType = typeof(string);
            });
            Assert.That(TypeStore.Instance.CreateBlankGameState(), Is.TypeOf<TestGameStateDTO>());
            Assert.That(TypeStore.Instance.CreateBlankPlayerInput(), Is.TypeOf<TestPlayerInputDTO>());
            Assert.That(TypeStore.Instance.GameEventType, Is.EqualTo(typeof(TestGameEventDTO)));
        }

        [Test]
        public void GivenAnExpiredAdmissionRecord_WhenTheWindowAdvances_ThenOldInputStaysInvalidAndFreshInputIsAccepted()
        {
            var policy = new InputAdmission(new SimulationLimits { historyTicks = 2, futureInputTicks = 2 });
            policy.AssignPlayer(1, 7);
            policy.ValidateValue = (_, _) => true;
            var inputs = new Dictionary<byte, IPlayerInput> { [1] = new TestPlayerInputDTO() };
            policy.BeginUpdate(1);
            Assert.That(policy.TryAccept(7, inputs, 1, 1, 0, typeof(TestPlayerInputDTO)), Is.EqualTo(InputRejection.None));
            policy.BeginUpdate(3);
            Assert.That(policy.TryAccept(7, inputs, 1, 3, 0, typeof(TestPlayerInputDTO)), Is.EqualTo(InputRejection.InvalidTick));
            Assert.That(policy.TryAccept(7, inputs, 3, 3, 0, typeof(TestPlayerInputDTO)), Is.EqualTo(InputRejection.None));
        }

        [TestCase("null")]
        [TestCase("type")]
        [TestCase("validator")]
        public void GivenUnvalidatedInput_WhenSubmitted_ThenNoPlayerTickIsReserved(string invalid)
        {
            var policy = new InputAdmission(new SimulationLimits());
            policy.AssignPlayer(1, 7);
            policy.ValidateValue = invalid == "validator" ? null : (_, _) => true;
            var inputs = new Dictionary<byte, IPlayerInput> { [1] = invalid == "null" ? null : new TestPlayerInputDTO() };
            policy.BeginUpdate(1);
            Assert.That(policy.TryAccept(7, inputs, 1, 1, 0, invalid == "type" ? typeof(WideInput) : typeof(TestPlayerInputDTO)),
                Is.EqualTo(InputRejection.InvalidValue));
            inputs[1] = new TestPlayerInputDTO();
            policy.ValidateValue = (_, _) => true;
            Assert.That(policy.TryAccept(7, inputs, 1, 1, 0, typeof(TestPlayerInputDTO)), Is.EqualTo(InputRejection.None));
        }

        [Test]
        public void GivenOnlySpeculativeInput_WhenPruned_ThenPredictionDoesNotPromoteItToAuthority()
        {
            var buffer = new InputsBuffer();
            buffer[1][3] = new InputWrapper { input = new TestPlayerInputDTO { buttonWasPressed = true } };
            buffer.RemoveBefore(2);
            Assert.That(buffer.Count, Is.Zero);
            Assert.That(((TestPlayerInputDTO)buffer.PredictInput(3, 3)).buttonWasPressed, Is.False);
        }

        [Test]
        public void GivenEventsBeforeAndAtTheRetentionBoundary_WhenPruned_ThenOnlyExpiredAndEmptyBucketsDisappear()
        {
            var buffer = new GameEventsBuffer();
            buffer[1].Add(new TestGameEventDTO { EventValue = 1 });
            buffer[2].Add(new TestGameEventDTO { EventValue = 2 });
            _ = buffer[3];
            buffer.RemoveBefore(2);
            Assert.That(buffer.Count, Is.EqualTo(1));
            Assert.That(buffer.EventCount, Is.EqualTo(1));
            Assert.That(buffer[2].Single(), Is.EqualTo(new TestGameEventDTO { EventValue = 2 }));
        }

        [Test]
        public void GivenAnOversizedEventHistory_WhenSerialized_ThenItFailsBeforeWritingThePayload()
        {
            var buffer = new GameEventsBuffer();
            for (int i = 0; i <= 65536; i++) buffer[i].Add(new TestGameEventDTO { EventValue = i });
            using var writer = new FastBufferWriter(32, Allocator.Temp);
            Assert.Throws<InvalidOperationException>(() => writer.WriteNetworkSerializable(buffer));
            Assert.That(writer.Length, Is.Zero);
        }

        [Test]
        public void GivenManyIndividuallyValidInputs_WhenTheirPacketExceedsTheBudget_ThenSerializationRejectsIt()
        {
            TypeStore.Instance.PlayerInputType = typeof(WideInput);
            var dto = new PlayerInputsDTO();
            for (int i = 0; i < 65; i++) dto.PlayerInputs[(byte)i] = new WideInput();
            using var writer = new FastBufferWriter(70000, Allocator.Temp);
            Assert.Throws<InvalidOperationException>(() => writer.WriteNetworkSerializable(dto));
        }

        [Test]
        public void GivenAnExplicitRestoredIdentity_WhenItReplacesAnObject_ThenOnlyTheReplacementOwnsThatIdentity()
        {
            var ids = new NetworkIdManager(Substitute.For<IInternalNetworkStateManager>());
            var first = new GameObject("old identity");
            var restored = new GameObject("restored identity");
            try
            {
                ids.RegisterGameObject(first, 42);
                ids.RegisterGameObject(restored, 42);
                Assert.That(first.GetComponent<NetworkId>().networkId, Is.Zero);
                Assert.That(restored.GetComponent<NetworkId>().networkId, Is.EqualTo(42));
                Assert.That(ids.GetGameObjectByNetworkId(42), Is.SameAs(restored));
                Assert.That(ids.GetAllNetworkIdGameObjects(), Is.EquivalentTo(new[] { restored }));
            }
            finally { Object.DestroyImmediate(first); Object.DestroyImmediate(restored); }
        }

        [Test]
        public void GivenEveryAutomaticIdentityReserved_WhenAnotherIsRequested_ThenExhaustionDoesNotWrapOrStealAnId()
        {
            var ids = new NetworkIdManager(Substitute.For<IInternalNetworkStateManager>());
            var reserved = Enumerable.Range(1, 254).Select(_ => ids.ReserveNetworkId()).ToArray();
            Assert.That(reserved, Is.EqualTo(Enumerable.Range(1, 254).Select(i => (byte)i)));
            Assert.Throws<Exception>(() => ids.ReserveNetworkId());
            ids.ReleaseNetworkId(42);
            Assert.That(ids.ReserveNetworkId(), Is.EqualTo(42));
        }

        [Test]
        public void GivenAnUnregisteredIdentity_WhenReleasedDuringRollback_ThenItWarnsAndLeavesAllocationIntact()
        {
            var ids = new NetworkIdManager(Substitute.For<IInternalNetworkStateManager>());
            LogAssert.Expect(LogType.Warning, "Tried to release network ID 42, but this is not a registered network ID.  This may happen during rollback scenarios.");
            ids.ReleaseNetworkId(42);
            Assert.That(ids.ReserveNetworkId(), Is.EqualTo(1));
        }

        private struct NullState : IGameState
        {
            public byte[] GetBinaryRepresentation() => null;
            public void RestoreFromBinaryRepresentation(byte[] bytes) { }
        }

        public struct WideInput : IPlayerInput
        {
            public bool Equals(IPlayerInput other) => other is WideInput;
            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                byte value = 0;
                for (int i = 0; i < 1024; i++) serializer.SerializeValue(ref value);
            }
        }
    }
}
