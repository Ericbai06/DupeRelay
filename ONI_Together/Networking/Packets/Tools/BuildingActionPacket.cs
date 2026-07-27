using System.IO;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools
{
	public enum BuildingActionKind : byte
	{
		QueueDeconstruct = 1,
		CancelDeconstruct = 2,
		CancelConstruct = 3,
	}

	public sealed class BuildingActionPacket : IPacket, IClientRelayable, IDeterministicGameCommand,
		ISenderBoundRelay
	{
		public static bool ProcessingIncoming;
		public ulong SenderId;
		public int NetId;
		public ulong LifecycleRevision;
		public BuildingActionKind Action;
#if DEBUG
		private int _evidenceTargetCell = -1;
#endif

		ulong ISenderBoundRelay.RelaySenderId => SenderId;

		public static BuildingActionPacket CreateLocal(int netId, BuildingActionKind action)
		{
			ulong lifecycle = NetworkIdentityRegistry.GetLastLifecycleRevision(netId);
			var packet = new BuildingActionPacket
			{
				SenderId = NetworkConfig.GetLocalID(),
				NetId = netId,
				LifecycleRevision = lifecycle,
				Action = action,
			};
#if DEBUG
			packet._evidenceTargetCell = ResolveEvidenceCell(netId);
#endif
			return packet;
		}

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidateWire();
			writer.Write(SenderId);
			writer.Write(NetId);
			writer.Write(LifecycleRevision);
			writer.Write((byte)Action);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			SenderId = reader.ReadUInt64();
			NetId = reader.ReadInt32();
			LifecycleRevision = reader.ReadUInt64();
			Action = (BuildingActionKind)reader.ReadByte();
			ValidateWire();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			DispatchContext context = PacketHandler.CurrentContext;
			if (!IsValidCommand(context) || !TryApply())
				return;
#if DEBUG
			LogEvidence("command-applied", 0, "sync:f60e38b805c1052cff0fec0d");
#endif
		}

		private bool IsValidCommand(DispatchContext context)
			=> context.IsDeterministicCommand
			   && context.SenderId == SenderId
			   && PacketHandler.IsCurrentDispatchContext(context)
			   && IsCurrentLifecycle();

#if DEBUG
		internal void LogOriginalBlocked(string entryId)
			=> LogEvidence("client-original-blocked", LifecycleRevision, entryId);

		private void LogEvidence(string phase, ulong revision, string entryId)
		{
			IntegrationScenarioEvidenceCore.Log(
				TypedEvidenceRuntimeContext.Create(
					scenario: "deconstruct", phase: phase, revision: (long)revision,
					target: new DeconstructTarget
					{
						BuildingNetId = NetId,
						TargetCell = ResolveTargetCell(),
					},
					state: new DeconstructState
					{
						Action = Action.ToString(),
						Tombstone = NetworkIdentityRegistry.IsLifecycleTombstoned(NetId),
					},
					entryId: entryId));
		}

		private int ResolveTargetCell()
			=> _evidenceTargetCell >= 0
				? _evidenceTargetCell : ResolveEvidenceCell(NetId);

		private static int ResolveEvidenceCell(int netId)
			=> NetworkIdentityRegistry.TryGet(netId, out NetworkIdentity identity)
				? Grid.PosToCell(identity.gameObject) : -1;
#endif

		private bool IsCurrentLifecycle()
			=> LifecycleRevision != 0
			   && LifecycleRevision == NetworkIdentityRegistry.GetLastLifecycleRevision(NetId)
			   && !NetworkIdentityRegistry.IsLifecycleTombstoned(NetId);

		private bool TryApply()
		{
			if (!NetworkIdentityRegistry.TryGet(NetId, out NetworkIdentity identity)
			    || identity?.gameObject == null)
				return false;
#if DEBUG
			_evidenceTargetCell = Grid.PosToCell(identity.gameObject);
#endif

			ProcessingIncoming = true;
			try
			{
				switch (Action)
				{
					case BuildingActionKind.QueueDeconstruct:
						return identity.gameObject.TryGetComponent(out Deconstructable queued)
						       && ApplyQueue(queued);
					case BuildingActionKind.CancelDeconstruct:
						return identity.gameObject.TryGetComponent(out Deconstructable cancelled)
						       && ApplyCancel(cancelled);
					case BuildingActionKind.CancelConstruct:
						identity.gameObject.Trigger(2127324410);
						return true;
					default:
						return false;
				}
			}
			finally
			{
				ProcessingIncoming = false;
			}
		}

		private static bool ApplyQueue(Deconstructable target)
		{
			target.QueueDeconstruction(userTriggered: true);
			return true;
		}

		private static bool ApplyCancel(Deconstructable target)
		{
			target.CancelDeconstruction();
			return true;
		}

		private void ValidateWire()
		{
			if (SenderId == 0 || NetId == 0 || LifecycleRevision == 0
			    || LifecycleRevision > long.MaxValue
			    || Action < BuildingActionKind.QueueDeconstruct
			    || Action > BuildingActionKind.CancelConstruct)
				throw new InvalidDataException("Invalid building action metadata");
		}

		internal static string CanonicalState(int netId, BuildingActionKind action)
			=> netId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + action;
	}
}
