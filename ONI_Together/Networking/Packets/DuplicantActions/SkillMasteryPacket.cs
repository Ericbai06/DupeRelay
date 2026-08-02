using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.Duplicant;
using Shared.Interfaces.Networking;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration;
using ONI_Together.Networking.Components;

namespace ONI_Together.Networking.Packets.DuplicantActions;

public sealed class SkillMasteryRequestPacket : IPacket, IClientRelayable
{
	internal const int MaxSkillIdLength = 256;
	public int WorldId;
	public long NetId;
	public long LifecycleRevision;
	public int StablePrefabHash;
	public string SkillId = string.Empty;

	public SyncTargetId ProposalTarget => SyncTargetId.Entity(
		WorldId, NetId, LifecycleRevision, StablePrefabHash);

	public void Serialize(BinaryWriter writer)
	{
		if (!IsWireValid())
			throw new InvalidDataException("Invalid skill mastery request");
		writer.Write(WorldId);
		writer.Write(NetId);
		writer.Write(LifecycleRevision);
		writer.Write(StablePrefabHash);
		writer.Write(SkillId);
	}

	public void Deserialize(BinaryReader reader)
	{
		WorldId = reader.ReadInt32();
		NetId = reader.ReadInt64();
		LifecycleRevision = reader.ReadInt64();
		StablePrefabHash = reader.ReadInt32();
		SkillId = reader.ReadString();
		if (!IsWireValid())
			throw new InvalidDataException("Invalid skill mastery request");
	}

	public void OnDispatched() => throw new System.InvalidOperationException(
		"Legacy skill packets must enter through the named proposal decoder.");

	internal static bool ShouldAccept(DispatchContext context, bool protocolVerified)
		=> context.IsDeterministicCommand && protocolVerified;

	private bool IsWireValid()
		=> WorldId >= 0 && NetId > 0 && LifecycleRevision > 0
		   && StablePrefabHash != 0 && !string.IsNullOrEmpty(SkillId)
		   && SkillId.Length <= MaxSkillIdLength;
}
