using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicSyncBoundaryTests
	{
		private static UnityEngine.Random.State _shimRandomState;
		[UnitTest(name: "Active deterministic simulation rejects stale baseline and command gap", category: "Determinism")]
		public static UnitTestResult ActiveSimulationRejectsInvalidBaselineAndCommandGap()
		{
			// Given
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(true);
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline(tick: 4);
				var invalidBaseline = new DeterministicBaseline(
					new DeterministicBaseline.ClockState(4, 0d, 0),
					new DeterministicBaseline.RandomStates(
						new DeterministicRandomState(0, 0, 0, 0), default,
						DeterministicImmigrantDecks.Capture()),
					new DeterministicBaseline.WorldState(
						new DeterministicBaseline.AllocatorState(1, 1, null),
						new DeterministicBaseline.PendingState(
							null,
							new DeterministicGamePhase(0f, 0, false),
							default),
						new DeterministicBaseline.WorldDamageState(null, null)));
				// When
				bool applied = DeterministicSimulation.ApplyBaseline(1, baseline);
				bool staleAccepted = DeterministicSimulation.ApplyBaseline(1, baseline);
				bool invalidAccepted = DeterministicSimulation.ApplyBaseline(2, invalidBaseline);
				CommandAdmissionResult gap = DeterministicSimulation.AcceptCommand(
					new DeterministicCommand(5, 2, 91, 701, Array.Empty<byte>()));
				DeterministicBaseline afterReject = DeterministicSimulation.CaptureBaseline();
				CommandAdmissionResult contiguous = DeterministicSimulation.AcceptCommand(
					new DeterministicCommand(5, 1, 91, 701, Array.Empty<byte>()));
				// Then
				if (true != DeterministicSimulation.Active || true != applied
				    || false != staleAccepted || false != invalidAccepted
				    || CommandAdmissionResult.SequenceGap != gap
				    || 0UL != afterReject.CommandSequence
				    || CommandAdmissionResult.Invalid != contiguous)
					return UnitTestResult.Fail(
						"Active deterministic simulation accepted stale RNG baseline or crossed a command gap");
				return UnitTestResult.Pass(
					"Active simulation rejects invalid baselines and gaps without advancing timeline state");
			}
			finally
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}
		[UnitTest(
			name: "Client deterministic tick restores random state and authority",
			category: "Determinism",
			headlessUnsupportedReason: "Requires Unity Random native state calls")]
		public static UnitTestResult ClientTickRestoresRandomStateAndAuthority()
		{
			// Given
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			UnityEngine.Random.State originalRandomState = _shimRandomState;
			var harmony = new Harmony("oni-together.tests.deterministic-random");
			try
			{
				PatchUnityRandomCalls(harmony);
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				_shimRandomState = CreateRandomState(0x13572468);
				UnityEngine.Random.State expectedInterfaceState = _shimRandomState;
				MultiplayerSession.SetTransportHost(true);
				DeterministicSimulation.StartHost(0x24681357UL, 0);
				DeterministicBaseline baseline = DeterministicSimulation.CaptureBaseline();
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(false);
				bool applied = DeterministicSimulation.ApplyBaseline(1, baseline);
				bool committed = DeterministicSimulation.CommitBaseline(1);
				DeterministicSimulation.ObserveHostOpinion(
					new DeterministicSyncOpinion(1, 0, 1, 0.05f));
				// When
				bool advanced = DeterministicSimulation.BeforeSimulationTick(0.05f);
				bool enteredSimulation = DeterministicSimulation.IsSimulating;
				bool assumedHost = MultiplayerSession.IsTransportHost;
				bool ceasedClient = !MultiplayerSession.IsClient;
				bool suppressed;
				using (DeterministicCommandContext.Enter(17))
					suppressed = DeterministicSimulation.SuppressDuplicateCommandOutput(
						new ChatMessagePacket());
				DeterministicBaseline runningBaseline = DeterministicSimulation.CaptureBaseline();
				_shimRandomState = CreateRandomState(unchecked((int)0xDEADBEEF));
				DeterministicSimulation.AfterSimulationTick();
				UnityEngine.Random.State actualInterfaceState = _shimRandomState;
				// Then
				if (true != applied || true != committed || true != advanced || true != enteredSimulation
				    || true != assumedHost || true != ceasedClient || true != suppressed
				    || 1L != runningBaseline.Tick || DeterministicSimulation.IsSimulating
				    || MultiplayerSession.IsTransportHost || !MultiplayerSession.IsClient
				    || DeterministicSimulation.SuppressDuplicateCommandOutput(new ChatMessagePacket())
				    || !SameUnityRandomState(expectedInterfaceState, actualInterfaceState))
					return UnitTestResult.Fail(
						"Client tick did not apply temporary authority or restore interface RNG and roles");
				return UnitTestResult.Pass(
					"Client tick suppresses only duplicate command output and restores RNG and roles");
			}
			finally
			{
				DeterministicSimulation.Reset();
				_shimRandomState = originalRandomState;
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				harmony.UnpatchAll(harmony.Id);
			}
		}
		[UnitTest(name: "Deterministic command wire rejects malformed bounds", category: "Networking")]
		public static UnitTestResult CommandWireRejectsMalformedBounds()
		{
			// Given
			var packet = new DeterministicCommandPacket();
			int packetId = PacketRegistry.GetPacketId(new ChatMessagePacket());

			// When
			bool negativeTick = RejectsWire(packet, writer =>
				WriteCommandWire(writer, -1, 1, 81, packetId, 0));
			bool zeroSequence = RejectsWire(new DeterministicCommandPacket(), writer =>
				WriteCommandWire(writer, 1, 0, 81, packetId, 0));
			bool oversizedPayload = RejectsWire(new DeterministicCommandPacket(), writer =>
				WriteCommandWire(
					writer, 1, 1, 81, packetId,
					DeterministicCommandPacket.MaxPayloadBytes + 1));
			bool truncatedControlOnly = RejectsWire(new DeterministicCommandPacket(), writer =>
				WriteCommandWire(writer, 1, 1, 81, packetId, 0, writeControlOnly: false));

			// Then
			if (true != negativeTick || true != zeroSequence || true != oversizedPayload
			    || true != truncatedControlOnly)
				return UnitTestResult.Fail(
					"Command wire accepted malformed bounds or a truncated control-only marker");
			return UnitTestResult.Pass(
				"Command deserialization rejects malformed scheduling, payload bounds, and truncated control state");
		}

		private static bool RejectsWire(
			DeterministicCommandPacket packet, Action<BinaryWriter> write)
		{
			try
			{
				using var stream = new MemoryStream();
				using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
					write(writer);
				stream.Position = 0;
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				packet.Deserialize(reader);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}

		private static void PatchUnityRandomCalls(Harmony harmony)
		{
			var transpiler = new HarmonyMethod(
				AccessTools.Method(typeof(DeterministicSyncBoundaryTests), nameof(ReplaceUnityRandomCalls)));
			harmony.Patch(
				AccessTools.Method(typeof(DeterministicSimulation),
					nameof(DeterministicSimulation.BeforeSimulationTick)),
				transpiler: transpiler);
			harmony.Patch(
				AccessTools.Method(typeof(DeterministicSimulation),
					nameof(DeterministicSimulation.AfterSimulationTick)),
				transpiler: transpiler);
			harmony.Patch(
				AccessTools.Method(typeof(DeterministicSimulation),
					nameof(DeterministicSimulation.Reset)),
				transpiler: transpiler);
		}

		private static IEnumerable<CodeInstruction> ReplaceUnityRandomCalls(
			IEnumerable<CodeInstruction> instructions)
		{
			foreach (CodeInstruction instruction in instructions)
			{
				if (instruction.operand is MethodInfo method
				    && method.DeclaringType == typeof(UnityEngine.Random))
					instruction.operand = AccessTools.Method(
						typeof(DeterministicSyncBoundaryTests), $"Shim{method.Name}");
				yield return instruction;
			}
		}

		private static UnityEngine.Random.State Shimget_state() => _shimRandomState;
		private static void Shimset_state(UnityEngine.Random.State state) => _shimRandomState = state;
		private static void ShimInitState(int seed) => _shimRandomState = CreateRandomState(seed);

		private static UnityEngine.Random.State CreateRandomState(int seed)
		{
			byte[] bytes = new byte[Marshal.SizeOf<UnityEngine.Random.State>()];
			for (int index = 0; index < bytes.Length; index++)
				bytes[index] = (byte)(seed >> ((index & 3) * 8));
			IntPtr buffer = Marshal.AllocHGlobal(bytes.Length);
			try
			{
				Marshal.Copy(bytes, 0, buffer, bytes.Length);
				return Marshal.PtrToStructure<UnityEngine.Random.State>(buffer);
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
		}

		private static bool SameUnityRandomState(
			UnityEngine.Random.State expected,
			UnityEngine.Random.State actual)
		{
			byte[] expectedBytes = RandomStateBytes(expected);
			byte[] actualBytes = RandomStateBytes(actual);
			if (expectedBytes.Length != actualBytes.Length)
				return false;
			for (int index = 0; index < expectedBytes.Length; index++)
				if (expectedBytes[index] != actualBytes[index])
					return false;
			return true;
		}

		private static byte[] RandomStateBytes(UnityEngine.Random.State state)
		{
			int size = Marshal.SizeOf<UnityEngine.Random.State>();
			IntPtr buffer = Marshal.AllocHGlobal(size);
			try
			{
				Marshal.StructureToPtr(state, buffer, false);
				var bytes = new byte[size];
				Marshal.Copy(buffer, bytes, 0, size);
				return bytes;
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
		}

		private static void WriteCommandWire(
			BinaryWriter writer, long tick, ulong sequence,
			ulong senderId, int packetId, int payloadLength, bool writeControlOnly = true)
		{
			writer.Write(tick);
			writer.Write(sequence);
			writer.Write(senderId);
			writer.Write(packetId);
			writer.Write(payloadLength);
			if (writeControlOnly)
				writer.Write(false);
		}
	}
}
