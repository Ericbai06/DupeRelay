using System;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public static partial class MultiplayerRuntimeBootstrap
    {
        private static readonly object Gate = new object();
        private static MultiplayerBootstrapConfiguration _configuration;
        private static MultiplayerPersistentRoot _root;

        public static void Configure(MultiplayerBootstrapConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            lock (Gate)
            {
                if (_root != null || _configuration != null)
                    throw new InvalidOperationException(
                        "Multiplayer bootstrap configuration is immutable once supplied.");
                _configuration = configuration;
            }
        }

        public static void Install()
        {
            lock (Gate)
            {
                if (_root != null)
                    throw new InvalidOperationException(
                        "Multiplayer runtime bootstrap is already installed.");
                MultiplayerBootstrapConfiguration configuration = _configuration
                    ?? throw new InvalidOperationException(
                        "Typed multiplayer bootstrap configuration was not supplied.");
                _root = configuration.Install();
                InstallOptionalRuntimeDiagnostics(
                    _root.IntentPort,
                    _root.SessionActivation,
                    _root);
            }
        }

        /// <summary>
        /// Polls the session transport every Game.Update.
        /// </summary>
        /// <remarks>
        /// The other two pumps both stand down at the worst moment: the
        /// handshake pump once the generation activates, and the tick pump
        /// whenever the world is paused -- which a joiner's world is, from its
        /// spawn until the Ready handoff completes. Between them the joiner
        /// stopped hearing the host just as ReadyCommitted was sent.
        /// </remarks>
        public static void PumpSessionTransportFromUpdate()
        {
            MultiplayerPersistentRoot root;
            lock (Gate) root = _root;
            root?.PumpSessionTransportFromUpdate();
        }

        public static bool TryReadRuntimeStatus(
            out RuntimeSessionStatus status)
        {
            lock (Gate)
            {
                status = _root?.Read();
                return status != null;
            }
        }

        public static bool TryReadSessionActivation(
            out ISessionActivationPort activation)
        {
            lock (Gate)
            {
                activation = _root?.SessionActivation;
                return activation != null;
            }
        }

        /// <summary>
        /// Retires the previous session attempt's verdict, for callers about
        /// to start an asynchronous Steam lobby operation.
        /// </summary>
        /// <remarks>
        /// Silent when the runtime is not installed: this only retires a stale
        /// reading, so with no port there is no stale reading to retire.
        /// </remarks>
        public static void NoteSessionAttemptStarting()
        {
            ISessionActivationPort activation;
            lock (Gate) activation = _root?.SessionActivation;
            activation?.NoteAttemptStarting();
        }

        public static bool TryReadSaveArtifactCatalog(
            out ISaveArtifactCatalogPort catalog)
        {
            lock (Gate)
            {
                catalog = _root?.SaveArtifactCatalog;
                return catalog != null;
            }
        }

        internal static void PumpClientHandshakeBeforeNativeTickCapture()
        {
            MultiplayerPersistentRoot root;
            lock (Gate) root = _root;
            root?.PumpClientHandshakeBeforeNativeTickCapture();
        }

        /// <summary>
        /// The transport pump that survives a scene swap.
        /// </summary>
        internal static void PumpTransportAcrossWorldLoad()
        {
            MultiplayerPersistentRoot root;
            lock (Gate) root = _root;
            root?.PumpTransportAcrossWorldLoad();
        }

        /// <summary>
        /// Closes any live session transport as the process exits, so the peer
        /// on the other end sees a disconnect instead of a timeout.
        /// </summary>
        public static void StopSessionTransportForProcessExit()
        {
            MultiplayerPersistentRoot root;
            lock (Gate) root = _root;
            root?.StopSessionTransportForProcessExit();
        }

        internal static bool TryLoadHostSave(
            string artifactId,
            HostActivationRequest request,
            out SessionActivationOutcome outcome)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            lock (Gate)
            {
                IHostSaveLoadPort hostSaveLoad =
                    _root?.SessionActivation as IHostSaveLoadPort;
                outcome = hostSaveLoad?.TryLoadHostSave(artifactId, request);
                return outcome != null;
            }
        }

        public static bool TryBindClientSession(ClientSessionStart start)
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            if (root == null || start == null)
                return false;
            root.BindClientSession(start);
            return true;
        }

        public static bool TryPrepareClientReady(out ClientStepResult result)
        {
            MultiplayerPersistentRoot root;
            lock (Gate) root = _root;
            result = root?.PrepareClientReady();
            return result?.IsFailure == false;
        }

        public static bool TryCommitHostWorldActivation()
        {
            MultiplayerPersistentRoot root;
            lock (Gate) root = _root;
            return root != null && root.TryCommitHostWorldActivation();
        }

        public static void ResetSession()
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            root?.ResetSession();
        }

        /// <summary>
        /// The colony is being destroyed: reset the session and record that this
        /// process no longer has a world.
        /// </summary>
        /// <remarks>
        /// Separate from <see cref="ResetSession"/> because the two facts have
        /// different lifetimes and were being conflated. Ending a session does
        /// not close the colony -- the player is still looking at it -- so a
        /// teardown that also cleared "a world is loaded" made the running
        /// colony unhostable for the rest of the launch.
        /// </remarks>
        public static void ResetSessionAfterWorldUnload()
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            if (root == null) return;
            root.WorldLoadDispatchGate.MarkWorldUnavailable();
            root.ResetSession();
        }

        /// <summary>A world finished spawning, whoever asked for it.</summary>
        public static void MarkWorldLoaded()
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            root?.WorldLoadDispatchGate.MarkWorldAvailable();
        }

        public static void ReleaseSessionCheckpoint()
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            root?.ReleaseSessionCheckpoint();
        }

        public static bool TryReceive(
            byte[] wireBytes,
            TrustedTransportIdentity source,
            out PersistentIngressStatus status)
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            if (root == null)
            {
                status = PersistentIngressStatus.Rejected;
                return false;
            }
            status = root.ReceiveWire(wireBytes, source);
            return status == PersistentIngressStatus.Applied;
        }

        public static bool TrySendAuthorityFrame(
            Common.Protocol.AuthorityFrame frame,
            AuthorityPeerTarget target)
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            return root != null && root.TrySendAuthorityFrame(frame, target);
        }

        public static void Teardown()
        {
            lock (Gate)
            {
                MultiplayerBootstrapConfiguration configuration = _configuration;
                configuration?.Teardown();
                ResetOptionalRuntimeDiagnostics();
                _root = null;
                _configuration = null;
            }
        }

        static partial void InstallOptionalRuntimeDiagnostics(
            IIntentPort intentPort,
            ISessionActivationPort sessionActivation,
            IReadOnlyQueryPort queryPort);

        static partial void ResetOptionalRuntimeDiagnostics();
    }
}
