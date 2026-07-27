using System.IO;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Deconstruct
{
	public sealed class DeconstructPacket : DragToolPacket, ISenderBoundRelay,
		IDeterministicGameCommand
	{
#if DEBUG
		private int _evidenceBuildingNetId;
#endif

		public ulong SenderId;

		ulong ISenderBoundRelay.RelaySenderId => SenderId;

		public DeconstructPacket()
		{
			using var _ = Profiler.Scope();
			ToolInstance = DeconstructTool.Instance;
			ToolMode = DragToolMode.OnDragTool;
		}

		internal static DeconstructPacket CreateLocal(int targetCell, int distance)
		{
			var packet = new DeconstructPacket
			{
				cell = targetCell,
				distFromOrigin = distance,
				SenderId = NetworkConfig.GetLocalID(),
			};
#if DEBUG
			packet._evidenceBuildingNetId = ResolveBuildingNetId(targetCell);
#endif
			return packet;
		}

		public override void Serialize(BinaryWriter writer)
		{
			base.Serialize(writer);
			ValidateWire();
			writer.Write(SenderId);
		}

		public override void Deserialize(BinaryReader reader)
		{
			base.Deserialize(reader);
			SenderId = reader.ReadUInt64();
			ValidateWire();
		}

		public override void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (!IsValidCommand(context))
				return;
			base.OnDispatched();
#if DEBUG
			LogEvidence("command-applied", 0, "sync:69ec0b319cb1b56d3833df00");
#endif
		}

		private bool IsValidCommand(DispatchContext context)
			=> context.IsDeterministicCommand
			   && context.SenderId == SenderId
			   && PacketHandler.IsCurrentDispatchContext(context);

#if DEBUG
		internal void LogOriginalBlocked(string entryId)
			=> LogEvidence("client-original-blocked", 0, entryId);

		private void LogEvidence(string phase, ulong revision, string entryId)
		{
			if (_evidenceBuildingNetId == 0)
				_evidenceBuildingNetId = ResolveBuildingNetId(cell);
			IntegrationScenarioEvidenceCore.Log(TypedEvidenceRuntimeContext.Create(
				"deconstruct", phase, (long)revision,
				new DeconstructTarget
				{
					BuildingNetId = _evidenceBuildingNetId,
					TargetCell = cell,
				},
				new DeconstructState { Action = "drag", Tombstone = false }, entryId));
		}

		private static int ResolveBuildingNetId(int targetCell)
		{
			if (!Grid.IsValidCell(targetCell))
				return 0;
			UnityEngine.GameObject building = Grid.Objects[targetCell, (int)ObjectLayer.Building];
			return building?.GetComponent<ONI_Together.Networking.Components.NetworkIdentity>()?.NetId ?? 0;
		}
#endif

		private void ValidateWire()
		{
			if (SenderId == 0 || !Grid.IsValidCell(cell)
			    || distFromOrigin < 0 || distFromOrigin > Grid.CellCount)
				throw new InvalidDataException("Invalid deconstruct drag metadata");
		}

		internal static string CanonicalState(int targetCell, int distance)
			=> targetCell.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"
			   + distance.ToString(System.Globalization.CultureInfo.InvariantCulture);

	}
}
