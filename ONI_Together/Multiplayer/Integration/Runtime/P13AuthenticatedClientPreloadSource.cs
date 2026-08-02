using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class P13AuthenticatedClientPreloadSource
        : IP13AuthenticatedClientPreloadSource
    {
        private readonly object _gate = new object();
        private readonly ProductionP13SessionControlFactory _controls;
        private readonly P13AuthenticatedControlBootstrapInputs _inputs;
        private readonly P13SealedArtifactLifecycle _artifacts;
        private P13AuthenticatedControlBootstrap _bootstrap;
        private P13ClientSessionStartSource _preloads;
        private CanonicalEpochGeneration? _activeGeneration;
        private MultiplayerRuntimeRole? _activeRole;
        private BootstrapActivationReservation _activationReservation;

        public bool HasActiveSession
        {
            get { lock (_gate) return _activeGeneration.HasValue; }
        }

        public MultiplayerRuntimeRole? ActiveRole
        {
            get { lock (_gate) return _activeRole; }
        }

        internal P13AuthenticatedClientPreloadSource(
            ProductionP13SessionControlFactory controls,
            P13AuthenticatedControlBootstrapInputs inputs,
            P13SealedArtifactLifecycle artifacts)
        {
            _controls = controls ?? throw new ArgumentNullException(nameof(controls));
            _inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            _artifacts = artifacts
                ?? throw new ArgumentNullException(nameof(artifacts));
        }

        public P13AuthenticatedControlBootstrap PrepareBootstrap()
        {
            lock (_gate)
            {
                if (_activeGeneration.HasValue)
                    throw new InvalidOperationException(
                        "An active bootstrap incarnation cannot prepare a successor.");
                if (_bootstrap != null)
                    return _bootstrap;
                _bootstrap = _controls.PrepareBootstrap(_inputs);
                _preloads = new P13ClientSessionStartSource(
                    _artifacts, _bootstrap.ClientProjections);
                return _bootstrap;
            }
        }

        private void CommitActive(BootstrapActivationReservation reservation)
        {
            lock (_gate)
            {
                RequireCurrent(reservation.Bootstrap);
                if (_activeGeneration.HasValue
                    || !ReferenceEquals(_activationReservation, reservation))
                {
                    throw new InvalidOperationException(
                        "Bootstrap activation does not match its exact reservation.");
                }
                _activeGeneration = reservation.Generation;
                _activeRole = reservation.Role;
                reservation.MarkCommitted();
                _activationReservation = null;
            }
        }

        public IP13BootstrapActivationReservation PrepareActive(
            P13AuthenticatedControlBootstrap bootstrap,
            CanonicalEpochGeneration generation,
            MultiplayerRuntimeRole role)
        {
            lock (_gate)
            {
                RequireCurrent(bootstrap);
                if (_activeGeneration.HasValue
                    || _activationReservation != null
                    || bootstrap.CanonicalGeneration != generation)
                {
                    throw new InvalidOperationException(
                        "Bootstrap activation reservation is not exact.");
                }
                _activationReservation = new BootstrapActivationReservation(
                    this, bootstrap, generation, role);
                return _activationReservation;
            }
        }

        public void ReleaseAttempt(P13AuthenticatedControlBootstrap bootstrap)
        {
            lock (_gate)
            {
                RequireCurrent(bootstrap);
                if (_activeGeneration.HasValue || _activationReservation != null)
                    throw new InvalidOperationException(
                        "An active bootstrap cannot release as an attempt.");
                bootstrap.TerminateAttempt();
                ClearCurrent();
            }
        }

        public void ReleaseActive(
            P13AuthenticatedControlBootstrap bootstrap,
            CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                RequireCurrent(bootstrap);
                if (_activeGeneration != generation || !_activeRole.HasValue)
                    throw new InvalidOperationException(
                        "Bootstrap active release rejects a stale generation.");
                bootstrap.TerminateAttempt();
                ClearCurrent();
            }
        }

        private void RequireCurrent(P13AuthenticatedControlBootstrap bootstrap)
        {
            if (bootstrap == null || !ReferenceEquals(_bootstrap, bootstrap))
                throw new InvalidOperationException(
                    "Bootstrap owner rejects a stale incarnation.");
        }

        private void ClearCurrent()
        {
            _bootstrap = null;
            _preloads = null;
            _activeGeneration = null;
            _activeRole = null;
        }

        private void Cancel(BootstrapActivationReservation reservation)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_activationReservation, reservation))
                    throw new InvalidOperationException(
                        "Bootstrap owner rejects a stale activation reservation.");
                _activationReservation = null;
            }
        }

        private sealed class BootstrapActivationReservation
            : IP13BootstrapActivationReservation
        {
            private readonly P13AuthenticatedClientPreloadSource _owner;
            private bool _committed;
            private bool _cancelled;
            public P13AuthenticatedControlBootstrap Bootstrap { get; }
            public CanonicalEpochGeneration Generation { get; }
            public MultiplayerRuntimeRole Role { get; }

            internal BootstrapActivationReservation(
                P13AuthenticatedClientPreloadSource owner,
                P13AuthenticatedControlBootstrap bootstrap,
                CanonicalEpochGeneration generation,
                MultiplayerRuntimeRole role)
            {
                _owner = owner;
                Bootstrap = bootstrap;
                Generation = generation;
                Role = role;
            }

            internal void MarkCommitted() => _committed = true;

            public void CommitActive()
            {
                if (_committed || _cancelled)
                    throw new InvalidOperationException(
                        "Bootstrap activation reservation is already consumed.");
                _owner.CommitActive(this);
            }

            public void Dispose()
            {
                if (_committed)
                    return;
                if (_cancelled)
                    throw new InvalidOperationException(
                        "Bootstrap activation reservation was already cancelled.");
                _owner.Cancel(this);
                _cancelled = true;
            }
        }

        public bool TryReadAuthenticatedPreload(
            out AuthenticatedClientSessionPreload preload,
            out IP13ArtifactCurrentness currentness)
        {
            lock (_gate)
            {
                if (_preloads == null)
                    throw new InvalidOperationException(
                        "Authenticated bootstrap must be prepared before client preload.");
                return _preloads.TryReadAuthenticatedPreload(
                    out preload, out currentness);
            }
        }
    }

}
