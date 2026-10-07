using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Native.Lan;
using ONI_Together.Multiplayer.Integration.Transport.Native.Steam;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed partial class ProductionSessionActivationOwner
    {
        private bool TryReadHostPrecondition(out string detail)
        {
            if (!_root.WorldLoadDispatchGate.HasLoadedWorld)
            {
                detail = "host requires a loaded world";
                return false;
            }
            if (!_snapshotArtifacts.TryDescribeActiveArtifact(
                    out string artifactId)
                || string.IsNullOrWhiteSpace(artifactId))
            {
                detail = "host requires an active save artifact";
                return false;
            }
            detail = string.Empty;
            return true;
        }

        private void TerminateFailedAttempt(ref string detail)
        {
            try
            {
                if (_runtime != null || _sessions.ActiveRuntime != null)
                    _sessions.TerminateSession();
                else
                {
                    // Released, not merely terminated. TerminateAttempt ends
                    // this incarnation but leaves the preload source still
                    // holding it, and PrepareBootstrap hands back whatever it
                    // holds -- so the next join received a Terminal bootstrap
                    // and failed with "Bootstrap transport setup is closed
                    // after generation activation". A deliberate terminate
                    // learned this already; the failure path had not, and that
                    // is a second reason a refused join needed a redundant
                    // terminate before the next one could work. It also hands
                    // back the control slot's pre-generation ingress, which
                    // TerminateAttempt leaves bound.
                    _sessions.ReleaseClientAttempt(_bootstrap);
                    // The bridge owns the pending-join slot, and a failure with
                    // no bootstrap at all still has to free it.
                    _sessions.ClearPendingClientAttempt();
                }
            }
            catch (Exception error)
            {
                detail += "; session cleanup failed closed: " + error.Message;
            }
            finally
            {
                ReleaseUnallocatedHostGeneration();
            }
        }

        private void ReleaseUnallocatedHostGeneration()
        {
            CanonicalEpochGeneration? generation = _hostCanonicalGeneration;
            _hostCanonicalGeneration = null;
            if (generation.HasValue)
                _canonicalGenerationAllocator
                    .TryReleaseReservedCanonicalGeneration(generation.Value);
        }

        private static void RequireApplied(
            WorldLoadTransitionResult result,
            string operation)
        {
            if (result?.Succeeded != true)
                throw new InvalidOperationException(
                    operation + "failed: " + result?.Failure);
        }

        private TrustedProposalIdentity CaptureLocalHostAuthority(
            AuthenticatedControlBootstrap bootstrap)
        {
            if (!bootstrap.Connections.TryResolveClientHostCarrier(
                    out NativeTransportCarrier carrier))
                throw new InvalidOperationException(
                    "Loopback host transport registered no local carrier.");
            return new TrustedProposalIdentity(
                LogicalPeerId.HostSystem,
                NetworkSessionTransportDirectory.CreateBinding(carrier.Identity));
        }

        private static INativeHostTransportConfiguration
            CreateHostTransportConfiguration(
                HostActivationRequest request,
                CanonicalEpochGeneration generation)
        {
            if (request.Transport == SessionTransportKind.Steam)
            {
                return new SteamCompositeHostTransportConfiguration(
                    new LoopbackHostTransportConfiguration(generation.Value),
                    new SteamworksHostTransportConfiguration(
                        request.Port,
                        TimeSpan.FromSeconds(
                            Configuration.GetHostProperty<int>("TimeoutSeconds")),
                        Configuration.GetHostProperty<int>("MaxMessagesPerPoll"),
                        generation.Value));
            }
            return new CompositeHostTransportConfiguration(
                new LoopbackHostTransportConfiguration(generation.Value),
                new LiteNetHostTransportConfiguration(
                    request.BindAddress,
                    request.Port,
                    LiteNetTransportDefaults.HostConnectionCapacity,
                    LiteNetTransportDefaults.HostConnectionTimeout,
                    generation.Value));
        }

        private static INativeClientTransportConfiguration
            CreateClientTransportConfiguration(ClientActivationRequest request)
        {
            if (request.Transport == SessionTransportKind.Steam)
            {
                ushort virtualPort = SteamLobby.CurrentVirtualPort;
                if (virtualPort == 0)
                    throw new InvalidOperationException(
                        "Steam lobby virtual port is unavailable.");
                return new SteamworksClientTransportConfiguration(
                    request.SteamHostPlatformId,
                    virtualPort,
                    TimeSpan.FromSeconds(
                        Configuration.GetClientProperty<int>("TimeoutSeconds")),
                    Configuration.GetClientProperty<int>("MaxMessagesPerPoll"),
                    ClientTransportIdentityDefaults.UnboundSessionEpoch);
            }
            return new LiteNetClientTransportConfiguration(
                request.HostAddress,
                request.Port,
                LiteNetTransportDefaults.ClientConnectionTimeout);
        }

        private static string BuildArtifactId(HostActivationRequest request)
            => string.Concat(
                "session-host-reload::", request.BindAddress, "::", request.Port);

        private static SnapshotArtifact CreateHostSourceArtifact(
            SaveArtifactIdentity source,
            CanonicalEpochGeneration canonicalGeneration)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (string.IsNullOrWhiteSpace(source.SourcePath)
                || !File.Exists(source.SourcePath))
                throw new FileNotFoundException(
                    "Host save artifact source is unavailable.",
                    source.SourcePath);
            byte[] bytes = File.ReadAllBytes(source.SourcePath);
            var identity = new SnapshotArtifactIdentity(
                source.ArtifactId,
                canonicalGeneration,
                StableDigest.Sha256(bytes));
            return new SnapshotArtifact(identity, bytes);
        }

        private void SetState(SessionState state, string detail)
        {
            switch (state)
            {
                case SessionState.HostArming:
                    SessionLoadingProgress.Begin(SessionLoadingStage.PreparingWorld);
                    break;
                case SessionState.ClientJoining:
                    SessionLoadingProgress.Begin(SessionLoadingStage.Connecting);
                    break;
                case SessionState.ClientLoading:
                    // Native load may have already started inside the same
                    // admission callback. Do not move its progress backwards.
                    if (SessionLoadingProgress.Read().Stage == SessionLoadingStage.Connecting)
                        SessionLoadingProgress.SetStage(SessionLoadingStage.ReceivingSnapshot);
                    break;
                case SessionState.ClientLive:
                case SessionState.HostLive:
                    SessionLoadingProgress.SetStage(SessionLoadingStage.Complete);
                    break;
                case SessionState.Terminated:
                    SessionLoadingProgress.SetStage(SessionLoadingStage.Failed);
                    break;
                case SessionState.Idle:
                    SessionLoadingProgress.Clear();
                    break;
            }
            _state = state;
            _detail = detail ?? string.Empty;
        }

        private SessionActivationOutcome Applied(string detail)
            => new SessionActivationOutcome(
                SessionActivationOutcomeCode.Applied, _state, detail);

        private SessionActivationOutcome Awaiting(
            SessionActivationOutcomeCode code,
            string detail)
            => new SessionActivationOutcome(code, _state, detail);

        private SessionActivationOutcome Rejected(string detail)
            => new SessionActivationOutcome(
                SessionActivationOutcomeCode.Rejected, _state, detail);

        /// <summary>
        /// A rejection that reports the attempt's own terminal state rather
        /// than whatever the owner settled to afterwards.
        /// </summary>
        /// <remarks>
        /// An attempt that failed before it took the world hands the owner
        /// straight back to Idle, so reading <c>_state</c> here would report
        /// the port's readiness for the next attempt as if it were this
        /// attempt's result.
        /// </remarks>
        private static SessionActivationOutcome Terminal(string detail)
            => new SessionActivationOutcome(
                SessionActivationOutcomeCode.Rejected,
                SessionState.Terminated,
                detail);

        private sealed class ExactSnapshotArtifactReader : ISnapshotArtifactReadPort
        {
            private readonly SnapshotArtifact _artifact;

            internal ExactSnapshotArtifactReader(SnapshotArtifact artifact)
                => _artifact = artifact
                    ?? throw new ArgumentNullException(nameof(artifact));

            public byte[] ReadAllBytes(SnapshotArtifactIdentity artifact)
            {
                if (artifact == null || !ReferenceEquals(artifact, _artifact.Identity))
                    throw new InvalidOperationException(
                        "Native load requested a stale host snapshot artifact.");
                return _artifact.ToArray();
            }
        }
    }
}
