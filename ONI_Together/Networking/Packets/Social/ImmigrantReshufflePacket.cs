using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ONI_Together.Networking.Packets.Social
{
	internal enum ImmigrantReshuffleEntryType : byte
	{
		Character,
		CarePackage,
	}

	internal sealed class ImmigrantReshuffleTarget
	{
		internal const int MaxModelCount = 16;
		internal const int MaxSelectorLength = 1024;

		internal int OptionIndex;
		internal ImmigrantReshuffleEntryType EntryType;
		internal bool IsStarter;
		internal string GuaranteedAptitudeId = string.Empty;
		internal List<string> PermittedModelIds = new();

		internal void Serialize(BinaryWriter writer)
		{
			ValidateWire();
			writer.Write(OptionIndex);
			writer.Write((byte)EntryType);
			writer.Write(IsStarter);
			writer.Write(GuaranteedAptitudeId);
			writer.Write(PermittedModelIds.Count);
			foreach (string modelId in PermittedModelIds)
				writer.Write(modelId);
		}

		internal static ImmigrantReshuffleTarget Deserialize(BinaryReader reader)
		{
			var target = new ImmigrantReshuffleTarget
			{
				OptionIndex = reader.ReadInt32(),
				EntryType = (ImmigrantReshuffleEntryType)reader.ReadByte(),
				IsStarter = reader.ReadBoolean(),
				GuaranteedAptitudeId = BoundedUtf8StringReader.Read(
					reader, MaxSelectorLength, "immigrant aptitude selector"),
			};
			int count = reader.ReadInt32();
			if (count < 0 || count > MaxModelCount)
				throw new InvalidDataException(
					$"Invalid immigrant model selector count: {count}");
			target.PermittedModelIds = new List<string>(count);
			for (int index = 0; index < count; index++)
				target.PermittedModelIds.Add(BoundedUtf8StringReader.Read(
					reader, MaxSelectorLength, "immigrant model selector"));
			target.ValidateWire();
			return target;
		}

		internal void ValidateWire()
		{
			if (OptionIndex < 0
			    || !System.Enum.IsDefined(typeof(ImmigrantReshuffleEntryType), EntryType)
			    || GuaranteedAptitudeId == null
			    || GuaranteedAptitudeId.Length > MaxSelectorLength
			    || PermittedModelIds == null
			    || PermittedModelIds.Count > MaxModelCount
			    || PermittedModelIds.Any(id =>
				    string.IsNullOrWhiteSpace(id)
				    || id.Length > MaxSelectorLength)
			    || PermittedModelIds.Distinct().Count() != PermittedModelIds.Count
			    || EntryType == ImmigrantReshuffleEntryType.Character
			    && PermittedModelIds.Count == 0
			    || EntryType == ImmigrantReshuffleEntryType.CarePackage
			    && (GuaranteedAptitudeId.Length != 0
			        || PermittedModelIds.Count != 0))
				throw new InvalidDataException("Invalid immigrant reshuffle target");
		}
	}

	internal sealed class ImmigrantReshufflePacket
		: IPacket, IDeterministicGameCommand
	{
		internal const int MaxTargetCount = 64;

		public int PrintingPodNetId;
		public int OfferGeneration;
		public string OfferCommitment = string.Empty;
		private List<ImmigrantReshuffleTarget> _targets = new();

		internal IReadOnlyList<ImmigrantReshuffleTarget> Targets => _targets;

		internal static ImmigrantReshufflePacket Create(
			int printingPodNetId,
			int offerGeneration,
			string offerCommitment,
			IEnumerable<ImmigrantReshuffleTarget> targets)
			=> new()
			{
				PrintingPodNetId = printingPodNetId,
				OfferGeneration = offerGeneration,
				OfferCommitment = offerCommitment,
				_targets = targets.ToList(),
			};

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidateWire();
			writer.Write(PrintingPodNetId);
			writer.Write(OfferGeneration);
			writer.Write(OfferCommitment);
			writer.Write(_targets.Count);
			foreach (ImmigrantReshuffleTarget target in _targets)
				target.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			PrintingPodNetId = reader.ReadInt32();
			OfferGeneration = reader.ReadInt32();
			OfferCommitment = BoundedUtf8StringReader.Read(
				reader, 64, "immigrant offer commitment");
			int count = reader.ReadInt32();
			if (count <= 0 || count > MaxTargetCount)
				throw new InvalidDataException(
					$"Invalid immigrant reshuffle target count: {count}");
			_targets = new List<ImmigrantReshuffleTarget>(count);
			for (int index = 0; index < count; index++)
				_targets.Add(ImmigrantReshuffleTarget.Deserialize(reader));
			ValidateWire();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			DispatchContext context = PacketHandler.CurrentContext;
			if (!MultiplayerSession.InSession
			    || !context.IsDeterministicCommand
			    || !PacketHandler.IsVerifiedCommandSender(context)
			    || !ImmigrantOfferState.TryReshuffle(this))
				DebugConsole.LogWarning(
					$"[ImmigrantReshufflePacket] Rejected reshuffle from {context.SenderId}");
		}

		private void ValidateWire()
		{
			if (PrintingPodNetId <= 0
			    || OfferGeneration < 0
			    || !ImmigrantOfferState.IsCanonicalCommitment(OfferCommitment)
			    || _targets == null
			    || _targets.Count == 0
			    || _targets.Count > MaxTargetCount
			    || _targets.Select(target => target.OptionIndex).Distinct().Count()
			    != _targets.Count)
				throw new InvalidDataException("Invalid immigrant reshuffle request");
			int previous = -1;
			foreach (ImmigrantReshuffleTarget target in _targets)
			{
				target.ValidateWire();
				if (target.OptionIndex <= previous)
					throw new InvalidDataException(
						"Immigrant reshuffle targets must use stable slot order");
				previous = target.OptionIndex;
			}
		}
	}
}
