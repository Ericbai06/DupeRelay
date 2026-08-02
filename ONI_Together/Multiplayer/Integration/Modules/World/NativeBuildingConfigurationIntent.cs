using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.Integration.Modules.World
{
    public sealed class NativeBuildingConfigurationIntent
    {
        public SyncTargetId Target { get; set; }
        public SyncTargetId ReferenceTarget { get; set; }
        public int NetId { get; set; }
        public int Cell { get; set; }
        public int ConfigHash { get; set; }
        public BuildingConfigurationKind ConfigType { get; set; }
            = BuildingConfigurationKind.Float;
        public int SliderIndex { get; set; }
        public float Value { get; set; }
        public int ReferenceNetId { get; set; }
        public string StringValue { get; set; } = string.Empty;
        public string SecondaryStringValue { get; set; } = string.Empty;
    }
}
