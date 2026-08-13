using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public interface IActiveSimulationWorldSource
    {
        IReadOnlyList<int> CaptureActiveWorldIds();
    }

    public interface IZeroCommandTickRandomPort
    {
        void Prepare(CanonicalEpochGeneration canonicalGeneration, long tick);
    }

    public sealed class ZeroCommandTickRandomPort
        : IZeroCommandTickRandomPort
    {
        private readonly ISessionRandomStatePort _random;
        private readonly IActiveSimulationWorldSource _activeWorlds;

        public ZeroCommandTickRandomPort(
            ISessionRandomStatePort random,
            IActiveSimulationWorldSource activeWorlds)
        {
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _activeWorlds = activeWorlds
                ?? throw new ArgumentNullException(nameof(activeWorlds));
        }

        public void Prepare(CanonicalEpochGeneration canonicalGeneration, long tick)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            IReadOnlyList<int> captured = _activeWorlds.CaptureActiveWorldIds()
                ?? throw new InvalidOperationException(
                    "Active simulation world source returned no world set.");
            int[] worldIds = captured.OrderBy(worldId => worldId).ToArray();
            if (worldIds.Length == 0
                || worldIds.Any(worldId => worldId < 0)
                || worldIds.Distinct().Count() != worldIds.Length)
                throw new InvalidOperationException(
                    "Active simulation world set must be nonempty, unique, and nonnegative.");
            // Retire before minting, so a tick's own streams survive its hash.
            // Both the host and the client reach this with the same lease tick,
            // which is what keeps the two retained sets identical.
            _random.RetireTickStreamsBefore(tick);
            foreach (int worldId in worldIds)
                _random.Create(RandomStreamId.Tick(
                    canonicalGeneration, worldId, tick));
        }
    }
}
