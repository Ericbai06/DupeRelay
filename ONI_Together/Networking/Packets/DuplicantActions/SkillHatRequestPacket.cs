using System;
using System.IO;
using System.Linq;
using ONI_Together.Diagnostics;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.Duplicant;
using Shared.Interfaces.Networking;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration;
using ONI_Together.Networking.Components;

namespace ONI_Together.Networking.Packets.DuplicantActions;

public sealed class SkillHatRequestPacket : IPacket, IClientRelayable
{
	internal const int MaxHatIdLength = 256;
	public int WorldId;
	public long NetId;
	public long LifecycleRevision;
	public int StablePrefabHash;
	public string TargetHat = string.Empty;

	public SyncTargetId ProposalTarget => SyncTargetId.Entity(
		WorldId, NetId, LifecycleRevision, StablePrefabHash);

	public void Serialize(BinaryWriter writer)
	{
		if (!IsWireValid())
			throw new InvalidDataException("Invalid skill hat request");
		writer.Write(WorldId);
		writer.Write(NetId);
		writer.Write(LifecycleRevision);
		writer.Write(StablePrefabHash);
		writer.Write(TargetHat);
	}

	public void Deserialize(BinaryReader reader)
	{
		WorldId = reader.ReadInt32();
		NetId = reader.ReadInt64();
		LifecycleRevision = reader.ReadInt64();
		StablePrefabHash = reader.ReadInt32();
		TargetHat = reader.ReadString();
		if (!IsWireValid())
			throw new InvalidDataException("Invalid skill hat request");
	}

	public void OnDispatched() => throw new InvalidOperationException(
		"Legacy skill packets must enter through the named proposal decoder.");

	internal static bool ShouldAccept(DispatchContext context, bool protocolVerified)
		=> context.IsDeterministicCommand && protocolVerified;

	internal static bool IsKnownHat(MinionResume resume, string targetHat)
		=> resume != null && (string.IsNullOrEmpty(targetHat)
		   || resume.GetAllHats().Any(hat => string.Equals(hat.Hat, targetHat, StringComparison.Ordinal)));

	private bool IsWireValid()
		=> WorldId >= 0 && NetId > 0 && LifecycleRevision > 0
		   && StablePrefabHash != 0 && TargetHat != null
		   && TargetHat.Length <= MaxHatIdLength;
}
