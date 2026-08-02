using ONI_Together.Networking.Packets.Architecture;
using System.IO;
using Shared.Profiling;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.World
{
	internal struct BuildingConfigMetadata
	{
		internal int NetId;
		internal int Cell;
		internal int DeterministicId;
		internal BuildingConfigType ConfigType;
		internal int SliderIndex;
		internal int ReferenceNetId;
		internal float Value;
		internal string StringValue;
	}

	public enum BuildingConfigType : byte
	{
		Float = 0,      // Standard float value (valve flow, thresholds)
		Boolean = 1,    // Checkbox values
		SliderIndex = 2, // Slider with index (for multi-slider controls)
		RecipeQueue = 3, // Fabricator recipe queue (ConfigHash = recipe ID hash, Value = count)
		String = 4       // String value (tag names, text fields)
	}

	public partial class BuildingConfigPacket : IPacket, IViewportCullable
	{
		private const int MaxCell = 16 * 1024 * 1024;
		private const int MaxSliderIndex = 1024;
		private const int MaxStringLength = 1024;

		private ulong Sender;
		public int NetId;
		public ulong TargetLifecycleRevision;
		public ulong StateRevision;
		public ulong ClientRequestId;
		public ulong BaseStateRevision;
		public int Cell; // Deterministic location-based identification
		public int DeterministicBuildingId;
		public int ConfigHash; // Hash of the property name (e.g. "Threshold", "Logic")
		public float Value;
		public BuildingConfigType ConfigType = BuildingConfigType.Float;
		public int SliderIndex = 0; // For ISliderControl multi-sliders
		public int ReferenceNetId; // Optional signed host-assigned entity reference; zero means none
		public string StringValue = ""; // For tag names and text fields
		public string SecondaryStringValue = ""; // Paired string payloads that must apply atomically

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			if (!IsValidMetadata(GetMetadata())
			    || (SecondaryStringValue?.Length ?? 0) > MaxStringLength)
				throw new InvalidDataException("Invalid building config metadata");

			writer.Write(Sender);
			writer.Write(NetId);
			writer.Write(TargetLifecycleRevision);
			writer.Write(StateRevision);
			writer.Write(ClientRequestId);
			writer.Write(BaseStateRevision);
			writer.Write(Cell);
			writer.Write(DeterministicBuildingId);
			writer.Write(ConfigHash);
			writer.Write(Value);
			writer.Write((byte)ConfigType);
			writer.Write(SliderIndex);
			writer.Write(ReferenceNetId);
			writer.Write(StringValue ?? "");
			writer.Write(SecondaryStringValue ?? "");
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			Sender = reader.ReadUInt64();
			NetId = reader.ReadInt32();
			TargetLifecycleRevision = reader.ReadUInt64();
			StateRevision = reader.ReadUInt64();
			ClientRequestId = reader.ReadUInt64();
			BaseStateRevision = reader.ReadUInt64();
			Cell = reader.ReadInt32();
			DeterministicBuildingId = reader.ReadInt32();
			ConfigHash = reader.ReadInt32();
			Value = reader.ReadSingle();
			ConfigType = (BuildingConfigType)reader.ReadByte();
			SliderIndex = reader.ReadInt32();
			ReferenceNetId = reader.ReadInt32();
			StringValue = reader.ReadString();
			SecondaryStringValue = reader.ReadString();
			if (!IsValidMetadata(GetMetadata())
			    || SecondaryStringValue.Length > MaxStringLength)
				throw new InvalidDataException("Invalid building config metadata");
		}

		public void OnDispatched()
			=> throw new InvalidDataException(
				"Building-config packet ingress has no exact typed lifecycle target.");

		private BuildingConfigMetadata GetMetadata() => new()
		{
			NetId = NetId,
			Cell = Cell,
			DeterministicId = DeterministicBuildingId,
			ConfigType = ConfigType,
			SliderIndex = SliderIndex,
			ReferenceNetId = ReferenceNetId,
			Value = Value,
			StringValue = StringValue
		};

		internal static bool IsValidMetadata(BuildingConfigMetadata metadata)
			=> metadata.NetId != 0 && metadata.DeterministicId != 0
			   && metadata.Cell >= 0 && metadata.Cell < MaxCell
			   && metadata.ConfigType >= BuildingConfigType.Float
			   && metadata.ConfigType <= BuildingConfigType.String
			   && metadata.SliderIndex >= 0 && metadata.SliderIndex <= MaxSliderIndex
			   && !float.IsNaN(metadata.Value) && !float.IsInfinity(metadata.Value)
			   && (metadata.StringValue?.Length ?? 0) <= MaxStringLength;

		internal static bool IsBooleanValue(float value) => value == 0f || value == 1f;

		internal static bool IsIntegralValue(float value)
			=> value >= int.MinValue && value <= int.MaxValue && value == (int)value;

		internal static bool IsInRange(float value, float minimum, float maximum)
			=> value >= minimum && value <= maximum;

		public int GetViewportCell()
			=> Cell;
    }
}
