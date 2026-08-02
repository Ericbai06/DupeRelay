using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionClientNativeWorldRebindPort
        : IClientNativeWorldRebindPort, IClientNativeWorldRebindProof
    {
        private readonly ICanonicalNativeSaveObservationSource _nativeSaves;
        private readonly IActiveSimulationWorldSource _activeWorlds;
        private readonly IClientStateHashPortFactory _stateHashes;

        internal ProductionClientNativeWorldRebindPort(
            ICanonicalNativeSaveObservationSource nativeSaves,
            IActiveSimulationWorldSource activeWorlds,
            IClientStateHashPortFactory stateHashes)
        {
            _nativeSaves = nativeSaves
                ?? throw new ArgumentNullException(nameof(nativeSaves));
            _activeWorlds = activeWorlds
                ?? throw new ArgumentNullException(nameof(activeWorlds));
            _stateHashes = stateHashes
                ?? throw new ArgumentNullException(nameof(stateHashes));
        }

        public void ValidateExistingWorld(ClientNativeWorldRebindRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (!_nativeSaves.ObserveNativeSaveDigest().Equals(
                    request.Snapshot.Manifest.NativeSaveDigest))
            {
                throw new InvalidOperationException(
                    "The current native world does not match the admitted snapshot.");
            }
            RequireExactActiveWorldSet(_activeWorlds.CaptureActiveWorldIds());
            IClientStateHashPort stateHash = _stateHashes.Create(request.Binding)
                ?? throw new InvalidOperationException(
                    "Client state-hash factory returned no epoch-bound port.");
            var receipt = request.Checkpoint.AppliedReceipt;
            ClientStateHashResult observed = stateHash.Compute(
                request.Binding.CanonicalGeneration,
                receipt.CompletedTick,
                receipt.LastExecutedSequence);
            if (observed == null
                || !observed.Succeeded
                || !observed.StateHash.Equals(receipt.StateHash))
            {
                throw new InvalidOperationException(
                    "The current simulation world does not match the applied checkpoint.");
            }
        }

        public bool Matches(ClientEpochLease lease, CanonicalSnapshot snapshot)
        {
            return lease != null
                && snapshot?.Manifest?.PrefixAnchor != null
                && snapshot.Manifest.PrefixAnchor.CanonicalGeneration.Value > 0
                && _nativeSaves.ObserveNativeSaveDigest().Equals(
                    snapshot.Manifest.NativeSaveDigest)
                && HasValidActiveWorldSet();
        }

        private bool HasValidActiveWorldSet()
        {
            IReadOnlyList<int> activeWorldIds = _activeWorlds.CaptureActiveWorldIds();
            return activeWorldIds != null
                && activeWorldIds.Count > 0
                && activeWorldIds.All(worldId => worldId >= 0)
                && activeWorldIds.Distinct().Count() == activeWorldIds.Count;
        }

        private static void RequireExactActiveWorldSet(
            IReadOnlyList<int> activeWorldIds)
        {
            if (activeWorldIds == null
                || activeWorldIds.Count == 0
                || activeWorldIds.Any(worldId => worldId < 0)
                || activeWorldIds.Distinct().Count() != activeWorldIds.Count)
            {
                throw new InvalidOperationException(
                    "Existing-world rebind requires a nonempty, unique, nonnegative active world set.");
            }
        }
    }
}
