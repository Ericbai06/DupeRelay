using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public sealed class U59ActiveSimulationWorldSource
        : IActiveSimulationWorldSource
    {
        public IReadOnlyList<int> CaptureActiveWorldIds()
        {
            ClusterManager manager = ClusterManager.Instance
                ?? throw new InvalidOperationException(
                    "U59 cluster manager is unavailable for simulation world capture.");
            int[] worldIds = manager.WorldContainers
                .Where(world => world != null)
                .Select(world => world.id)
                .OrderBy(worldId => worldId)
                .ToArray();
            if (worldIds.Length == 0)
                throw new InvalidOperationException(
                    "U59 simulation has no active world containers.");
            return Array.AsReadOnly(worldIds);
        }
    }
}
