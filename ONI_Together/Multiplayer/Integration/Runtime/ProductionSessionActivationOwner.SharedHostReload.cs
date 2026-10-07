using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed partial class ProductionSessionActivationOwner
    {
        private RoomReloadIdentity _sharedHostReloadIdentity;
        internal bool HasSharedHostLoadInFlight => _joinPointReload.InFlight;

        internal string BeginSharedHostJoinPointReload(SealedCanonicalArtifact artifact, RoomReloadIdentity identity)
        {
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            if (_joinPointReload.InFlight) return "Another native host reload is still in flight.";
            _sharedHostReloadIdentity = identity;
            string failure = BeginHostJoinPointReload(artifact);
            if (failure.Length != 0 && ReferenceEquals(_sharedHostReloadIdentity, identity))
                _sharedHostReloadIdentity = null;
            return failure;
        }

        internal string ValidateSharedHostSnapshot(CanonicalSnapshot snapshot)
        {
            if (snapshot == null || _runtime == null) return "The host's shared snapshot validation state is unavailable.";
            try
            {
                CanonicalSnapshotStateObservation observed = _runtime.Simulation.DeterministicState.Observe();
                return observed.Matches(snapshot.Manifest) ? string.Empty
                    : "The host's current snapshot did not pass complete readback: " + observed.DescribeMismatch(snapshot.Manifest);
            }
            catch (Exception error) { return "The host's current snapshot validation failed: " + error.Message; }
        }
    }
}
