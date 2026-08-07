using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    internal sealed class NativeFreshHostCanonicalRandomSource
        : IFreshHostCanonicalRandomSource
    {
        private readonly object _gate = new();
        private readonly NativePersistentSessionSeedSource _seedSource = new();
        private long _lastCapturedOperation;

        public ImmutablePayload CaptureAfterLoadedWorld(
            NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            try
            {
                HostGenesisOriginRoles.RequireConsistentNativeShape(
                    completion.Capability.Role,
                    completion.Request.Kind,
                    completion.Capability.SnapshotGeneration.HasValue);
            }
            catch (ArgumentException)
            {
                throw new InvalidOperationException(
                    "Canonical random state requires a host genesis world completion.");
            }
            lock (_gate)
            {
                long operation = completion.OperationGeneration.Value;
                if (operation <= _lastCapturedOperation)
                {
                    throw new InvalidOperationException(
                        "Fresh-host world completion was already consumed or is stale.");
                }
                ImmutablePayload state =
                    _seedSource.CaptureInitialCanonicalRandomState();
                _lastCapturedOperation = operation;
                return state;
            }
        }
    }
}
