using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public interface IHostWorldLoadCompletion
    {
        WorldLoadLifecycleRole Role { get; }
        WorldLoadOperationGeneration OperationGeneration { get; }
        bool IsSameOperationAs(WorldLoadCapability nativeCapability);
        void ConsumeForGenesis();
    }
}
