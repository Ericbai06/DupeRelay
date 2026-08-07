using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    public sealed class NativeActiveSimulationWorldSource
        : IActiveSimulationWorldSource
    {
        public IReadOnlyList<int> CaptureActiveWorldIds()
        {
            ClusterManager manager = ClusterManager.Instance
                ?? throw new InvalidOperationException(
                    "Native cluster manager is unavailable for simulation world capture.");
            int[] worldIds = manager.WorldContainers
                .Where(world => world != null)
                .Select(world => world.id)
                .OrderBy(worldId => worldId)
                .ToArray();
            if (worldIds.Length == 0)
                throw new InvalidOperationException(
                    "Native simulation has no active world containers.");
            return Array.AsReadOnly(worldIds);
        }
    }
}
