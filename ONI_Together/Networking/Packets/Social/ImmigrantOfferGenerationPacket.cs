using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;
using System.IO;

namespace ONI_Together.Networking.Packets.Social
{
	internal sealed class ImmigrantOfferGenerationPacket
		: IPacket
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
			throw new System.InvalidOperationException(
				"Immigration offers are host-planned typed commands.");
		}

		private void ValidateWire()
		{
			if (PrintingPodNetId <= 0 || OfferGeneration < 0)
				throw new InvalidDataException(
					"Invalid immigrant offer generation request");
		}
	}
}
