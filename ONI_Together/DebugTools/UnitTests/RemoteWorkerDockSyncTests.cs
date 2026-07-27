using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Bionic;
using ONI_Together.Patches.DLC.Bionic;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class RemoteWorkerDockSyncTests
	{
		[UnitTest(name: "Remote worker dock Harmony targets match build 740622", category: "Sync")]
		public static UnitTestResult HarmonyTargets()
		{
			if (!Matches(typeof(RemoteWorkerDock), "RequestNewWorker", typeof(void), typeof(object)) ||
			    !Matches(typeof(RemoteWorkerDock), "MakeNewWorker", typeof(void), typeof(object)) ||
			    !Matches(typeof(RemoteWorkerDock), nameof(RemoteWorkerDock.StartWorking), typeof(bool),
				    typeof(RemoteWorkTerminal)) ||
			    !Matches(typeof(RemoteWorkerDock), nameof(RemoteWorkerDock.OnRemoteWorkTick), typeof(bool),
				    typeof(float)) ||
			    !Matches(typeof(RemoteWorkerSM), nameof(RemoteWorkerSM.TickResources), typeof(void), typeof(float)) ||
			    !Matches(typeof(RemoteWorkTerminal), "OnWorkTick", typeof(bool), typeof(WorkerBase), typeof(float)))
				return UnitTestResult.Fail("A RemoteWorkerDock authority target changed");
			return UnitTestResult.Pass("RemoteWorkerDock authority targets match build 740622");
		}

		[UnitTest(name: "Remote worker dock requests require verified relay", category: "Sync")]
		public static UnitTestResult RequestAuthority()
		{
			if (new RemoteWorkerDockSelectionRequestPacket() is not IClientRelayable)
				return UnitTestResult.Fail("Remote worker dock authority marker is missing");

			return UnitTestResult.Pass("Remote worker dock selection requests remain relayable commands");
		}

		[UnitTest(name: "Remote worker dock state is bounded absolute state", category: "Sync")]
		public static UnitTestResult StateRoundtrip()
		{
			var input = new RemoteWorkerDockStatePacket
			{
				DockNetId = 101,
				Revision = 5,
				WorkerNetId = 202,
				TerminalNetId = 303,
				Docked = true,
				ActivelyControlled = true,
				ActivelyWorking = false,
				Available = false,
				PlayNewWorker = true,
				Charge = 42f,
				WorkerPrimary = Element(SimHashes.Steel, 200f, 310f),
				WorkerOil = Element(SimHashes.CrudeOil, 7f, 300f),
				WorkerGunk = Element(SimHashes.LiquidGunk, 2f, 301f),
				DockMaterial = Element(SimHashes.Steel, 250f, 305f),
				DockOil = Element(SimHashes.CrudeOil, 20f, 300f),
				DockGunk = Element(SimHashes.LiquidGunk, 4f, 302f)
			};
			RemoteWorkerDockStatePacket output = Roundtrip(input, new RemoteWorkerDockStatePacket());
			if (output.DockNetId != 101 || output.Revision != 5 || output.WorkerNetId != 202 ||
			    output.TerminalNetId != 303 || !output.Docked || !output.ActivelyControlled ||
			    output.Charge != 42f || output.WorkerPrimary.Mass != 200f ||
			    output.DockMaterial.Mass != 250f || output.WorkerOil.Mass != 7f)
				return UnitTestResult.Fail("Remote worker dock absolute state did not roundtrip");

			input.Charge = RemoteWorkerDockStatePacket.MaxCharge + 0.1f;
			if (input.IsWireValid())
				return UnitTestResult.Fail("Out-of-bounds remote worker charge was accepted");
			input.Charge = 42f;
			input.WorkerOil.Mass = RemoteWorkerDockStatePacket.MaxWorkerResourceMass + 0.1f;
			if (input.IsWireValid())
				return UnitTestResult.Fail("Out-of-bounds worker resource mass was accepted");
			return UnitTestResult.Pass("Relationships, element data, and resource masses are bounded absolute state");
		}

		[UnitTest(name: "Remote worker dock revisions are monotonic", category: "Sync")]
		public static UnitTestResult RevisionMonotonicity()
		{
			if (!RemoteWorkerDockSync.IsNewerRevision(4, 5) ||
				    RemoteWorkerDockSync.IsNewerRevision(5, 5) ||
			    RemoteWorkerDockSync.IsNewerRevision(6, 5))
				return UnitTestResult.Fail("Remote worker dock revision gate is incorrect");
			return UnitTestResult.Pass("Stale remote worker dock revisions are ignored");
		}

		private static RemoteWorkerElementState Element(SimHashes element, float mass, float temperature)
			=> new RemoteWorkerElementState
			{
				Present = true,
				ElementId = (int)element,
				Mass = mass,
				Temperature = temperature,
				DiseaseIndex = byte.MaxValue
			};

		private static T Roundtrip<T>(T input, T output) where T : IPacket
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				input.Serialize(writer);
			stream.Position = 0;
			using var reader = new BinaryReader(stream);
			output.Deserialize(reader);
			if (stream.Position != stream.Length)
				throw new InvalidDataException("Remote worker dock packet left unread bytes");
			return output;
		}

		private static bool Matches(Type type, string name, Type returnType, params Type[] parameters)
		{
			MethodInfo method = AccessTools.Method(type, name, parameters);
			return method != null && method.ReturnType == returnType;
		}

	}
}
