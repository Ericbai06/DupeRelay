using System;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Client;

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
                InstallOptionalRuntimeDiagnostics(_root.IntentPort);
            }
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

        public static bool TryBindHostSession(HostAuthoritySeed seed)
        {
            MultiplayerPersistentRoot root;
            lock (Gate)
                root = _root;
            if (root == null || seed == null)
                return false;
            root.BindHostSession(seed);
            return true;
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
            IIntentPort intentPort);

        static partial void ResetOptionalRuntimeDiagnostics();
    }
}
