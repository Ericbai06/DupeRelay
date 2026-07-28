using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;
using System.IO;

namespace ONI_Together.Networking.Packets.Social
{
	internal sealed class ImmigrantOfferGenerationPacket
		: IPacket, IDeterministicGameCommand
	{
		public int PrintingPodNetId;
		public int OfferGeneration;

		internal static ImmigrantOfferGenerationPacket Create(
			int printingPodNetId,
			int offerGeneration)
			=> new()
			{
				PrintingPodNetId = printingPodNetId,
				OfferGeneration = offerGeneration,
			};

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidateWire();
			writer.Write(PrintingPodNetId);
			writer.Write(OfferGeneration);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			PrintingPodNetId = reader.ReadInt32();
			OfferGeneration = reader.ReadInt32();
			ValidateWire();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			DispatchContext context = PacketHandler.CurrentContext;
			if (!MultiplayerSession.InSession
			    || !context.IsDeterministicCommand
			    || !PacketHandler.IsVerifiedCommandSender(context)
			    || !TryResolveCurrentTelepad(out Telepad telepad)
			    || !ImmigrantOfferState.Generate(
				    new ImmigrantOfferGenerationRequest(
					    telepad,
					    new ImmigrantOfferIdentity(
						    PrintingPodNetId,
						    OfferGeneration),
					    DeterministicCommandContext.IssuedBySelf)))
				DebugConsole.LogWarning(
					$"[ImmigrantOfferGenerationPacket] Rejected generation from {context.SenderId}");
		}

		private bool TryResolveCurrentTelepad(out Telepad telepad)
		{
			telepad = null;
			Immigration immigration = Immigration.Instance;
			return immigration != null
			       && immigration.ImmigrantsAvailable
			       && immigration.spawnIdx == OfferGeneration
			       && NetworkIdentityRegistry.TryGetComponent(
				       PrintingPodNetId, out telepad);
		}

		private void ValidateWire()
		{
			if (PrintingPodNetId <= 0 || OfferGeneration < 0)
				throw new InvalidDataException(
					"Invalid immigrant offer generation request");
		}
	}
}
