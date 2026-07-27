using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Determinism;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Prioritize
{
    public class PrioritizePacket : DragToolPacket, IDeterministicGameCommand
    {
        public PrioritizePacket()
        {
            using var _ = Profiler.Scope();

            ToolInstance = PrioritizeTool.Instance;
            ToolMode     = DragToolMode.OnDragTool;
        }

		public override void Serialize(BinaryWriter writer)
		{
			base.Serialize(writer);
			if (!PriorityAuthority.IsValidToolRequest(cell, distFromOrigin, Priority))
				throw new InvalidDataException("Invalid prioritize tool request");
		}

		public override void Deserialize(BinaryReader reader)
		{
			base.Deserialize(reader);
			if (!PriorityAuthority.IsValidToolRequest(cell, distFromOrigin, Priority))
				throw new InvalidDataException("Invalid prioritize tool request");
		}

		public override void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			bool protocolVerified = PacketHandler.IsVerifiedCommandSender(context);
			if (!ShouldAccept(context, protocolVerified) ||
			    !PriorityAuthority.IsValidToolRequest(cell, distFromOrigin, Priority))
				return;

			base.OnDispatched();
		}

		internal static bool ShouldAccept(
			DispatchContext context,
			bool protocolVerified)
			=> context.IsDeterministicCommand && protocolVerified;
    }

	internal static class PriorityAuthority
	{
		internal static bool IsValidClientPriority(PrioritySetting priority)
		{
			switch (priority.priority_class)
			{
				case PriorityScreen.PriorityClass.basic:
				case PriorityScreen.PriorityClass.high:
					return priority.priority_value >= 1 && priority.priority_value <= 9;
				case PriorityScreen.PriorityClass.topPriority:
					return priority.priority_value == 1;
				default:
					return false;
			}
		}

		internal static bool IsValidStatePriority(int priorityClass, int priorityValue)
		{
			if (priorityClass < (int)PriorityScreen.PriorityClass.idle ||
			    priorityClass > (int)PriorityScreen.PriorityClass.compulsory)
				return false;
			return priorityValue >= -1 && priorityValue <= 9;
		}

		internal static bool IsValidToolRequest(int cell, int distance, PrioritySetting priority)
			=> Grid.IsValidCell(cell) && distance >= 0 && distance <= Grid.CellCount &&
			   IsValidClientPriority(priority);

		internal static bool IsCurrentIdentity(NetworkIdentity identity)
			=> identity != null && identity.NetId != 0
			   && identity.LifecycleRevision != 0 && !identity.IsLifecycleTerminal
			   && NetworkIdentityRegistry.IsRegistered(identity, identity.NetId)
			   && NetworkIdentityRegistry.GetLastLifecycleRevision(identity.NetId)
			      == identity.LifecycleRevision
			   && !NetworkIdentityRegistry.IsLifecycleTombstoned(identity.NetId);
	}

	public sealed class PrioritizeTargetRequestPacket : IPacket, IClientRelayable,
		ISenderBoundRelay, IDeterministicGameCommand
	{
		public ulong SenderId;
		ulong ISenderBoundRelay.RelaySenderId => SenderId;
		public int NetId;
		public ulong TargetLifecycleRevision;
		public int PriorityClass;
		public int PriorityValue;

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			writer.Write(SenderId);
			writer.Write(NetId);
			writer.Write(TargetLifecycleRevision);
			writer.Write(PriorityClass);
			writer.Write(PriorityValue);
		}

		public void Deserialize(BinaryReader reader)
		{
			SenderId = reader.ReadUInt64();
			NetId = reader.ReadInt32();
			TargetLifecycleRevision = reader.ReadUInt64();
			PriorityClass = reader.ReadInt32();
			PriorityValue = reader.ReadInt32();
			Validate();
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			bool protocolVerified = PacketHandler.IsVerifiedCommandSender(context);
			if (!ShouldAccept(context, protocolVerified) ||
			    !NetworkIdentityRegistry.TryGet(NetId, out NetworkIdentity identity) ||
			    !PriorityAuthority.IsCurrentIdentity(identity) ||
			    !identity.TryGetComponent(out Prioritizable prioritizable) ||
			    !prioritizable.IsPrioritizable())
				return;

			if (identity.LifecycleRevision != TargetLifecycleRevision
			    || NetworkIdentityRegistry.IsLifecycleTombstoned(NetId))
				return;
			var priority = new PrioritySetting((PriorityScreen.PriorityClass)PriorityClass, PriorityValue);
			if (prioritizable.GetMasterPriority().Equals(priority))
				return;
			prioritizable.SetMasterPriority(priority);
		}

		private bool ShouldAccept(
			DispatchContext context,
			bool protocolVerified)
			=> context.IsDeterministicCommand && protocolVerified
			   && SenderId != 0 && SenderId == context.SenderId;

		internal static bool TryCreateClientRequest(
			NetworkIdentity identity, PrioritySetting priority,
			out PrioritizeTargetRequestPacket request)
		{
			request = null;
			if (identity == null || identity.NetId == 0
			    || !NetworkIdentityRegistry.IsRegistered(identity, identity.NetId)
			    || NetworkIdentityRegistry.IsLifecycleTombstoned(identity.NetId))
				return false;
			ulong lifecycle = NetworkIdentityRegistry.GetLastLifecycleRevision(identity.NetId);
			if (lifecycle == 0 || identity.LifecycleRevision != lifecycle)
				return false;
			request = new PrioritizeTargetRequestPacket
			{
				SenderId = MultiplayerSession.LocalUserID,
				NetId = identity.NetId,
				TargetLifecycleRevision = lifecycle,
				PriorityClass = (int)priority.priority_class,
				PriorityValue = priority.priority_value
			};
			return true;
		}

		private void Validate()
		{
			if (SenderId == 0 || NetId == 0 || TargetLifecycleRevision == 0
			    || TargetLifecycleRevision > long.MaxValue
			    || !PriorityAuthority.IsValidClientPriority(
				    new PrioritySetting((PriorityScreen.PriorityClass)PriorityClass, PriorityValue)))
				throw new InvalidDataException("Invalid prioritize target request");
		}
	}
}
