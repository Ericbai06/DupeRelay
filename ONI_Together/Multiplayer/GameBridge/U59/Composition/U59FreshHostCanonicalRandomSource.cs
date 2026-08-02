using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    internal sealed class U59FreshHostCanonicalRandomSource
        : IFreshHostCanonicalRandomSource
    {
        private readonly object _gate = new();
        private readonly U59PersistentSessionSeedSource _seedSource = new();
        private long _lastCapturedOperation;

        public ImmutablePayload CaptureAfterLoadedWorld(
            NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            if (completion.Request.Kind != NativeWorldLoadKind.GeneratedWorld
                || completion.Capability.Role
                    != WorldLoadLifecycleRole.HostBootstrap)
            {
                throw new InvalidOperationException(
                    "Canonical random state requires a fresh-host world completion.");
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
