using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionP13GenerationPublicationPort
        : IP13GenerationPublicationPort
    {
        private readonly object _gate = new object();
        private readonly P13SealedArtifactLifecycle _artifacts;
        private readonly ProductionProcessTransportBindingSlot _transport;
        private readonly P13LocalAuthorityIdentitySlot _localAuthority;
        private readonly HostAuthorityLifecycleBindingSlot _hostLifecycle;
        private readonly P13HostGenerationAdmissionFactsSlot _hostAdmissionFacts;
        private readonly HostAuthoritySessionSlot _hostSession;
        private readonly ProductionHostSessionRuntimePublicationSlot _hostPublication;
        private PublicationReservation _reservation;
        private PublicationBinding _active;
        private bool _terminal;
        internal ProductionP13GenerationPublicationPort(
            P13SealedArtifactLifecycle artifacts,
            ProductionProcessTransportBindingSlot transport,
            P13LocalAuthorityIdentitySlot localAuthority,
            HostAuthorityLifecycleBindingSlot hostLifecycle,
            P13HostGenerationAdmissionFactsSlot hostAdmissionFacts,
            HostAuthoritySessionSlot hostSession,
            ProductionHostSessionRuntimePublicationSlot hostPublication)
        {
            _artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _localAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
            _hostLifecycle = hostLifecycle
                ?? throw new ArgumentNullException(nameof(hostLifecycle));
            _hostAdmissionFacts = hostAdmissionFacts
                ?? throw new ArgumentNullException(nameof(hostAdmissionFacts));
            _hostSession = hostSession
                ?? throw new ArgumentNullException(nameof(hostSession));
            _hostPublication = hostPublication
                ?? throw new ArgumentNullException(nameof(hostPublication));
        }
        public IP13GenerationPublicationReservation PrepareFreshHost(
            P13FreshGenerationPublication publication)
        {
            if (publication == null) throw new ArgumentNullException(nameof(publication));
            FreshHostGenesisResult result = publication.Genesis.Result;
            if (result?.Seed?.Position == null
                || publication.Genesis.Origin == null
                || result.PublishedArtifact == null)
            {
                throw new ArgumentException(
                    "Fresh publication lacks the exact genesis identity.",
                    nameof(publication));
            }
            CanonicalEpochGeneration generation =
                result.Seed.Position.CanonicalGeneration;
            if (publication.Genesis.Origin.CanonicalGeneration != generation
                || !ReferenceEquals(result.PublishedArtifact.Snapshot,
                    result.Seed.Snapshot)
                || !ReferenceEquals(
                    publication.Genesis.GenesisClaim.NativeTickFactsClaim.Facts
                        .WorldCompletion,
                    publication.Genesis.Origin.NativeCompletion)
                || !ReferenceEquals(
                    publication.Genesis.GenesisClaim.Origin,
                    publication.Genesis.Origin)
                || publication.Genesis.GenesisClaim.NativeTickFactsClaim
                    .CanonicalGeneration
                    != generation
                || publication.Genesis.GenesisClaim.NativeTickFactsClaim.Facts.CutTick
                    != publication.Genesis.Origin.CutTick
                || publication.Genesis.GenesisClaim.State
                    != P13FreshHostGenesisClaimState.Pending)
            {
                throw new ArgumentException(
                    "Fresh publication identity does not match its genesis result.",
                    nameof(publication));
            }
            return Reserve(new PublicationBinding(
                generation, result.PublishedArtifact,
                publication.LocalAuthority, publication.Runtime,
                publication.Genesis));
        }
        public IP13GenerationPublicationReservation PrepareClient(
            P13ClientGenerationPublication publication)
        {
            if (publication == null) throw new ArgumentNullException(nameof(publication));
            P13VerifiedClientGenerationMaterial material = publication.Material;
            if (material?.AuthenticatedStart?.Epoch?.Snapshot?.Manifest?.PrefixAnchor
                == null)
            {
                throw new ArgumentException(
                    "Client publication lacks the exact authenticated snapshot.",
                    nameof(publication));
            }
            CanonicalEpochGeneration generation = material.AuthenticatedStart.Epoch
                .Snapshot.Manifest.PrefixAnchor.CanonicalGeneration;
            if (material.CanonicalGeneration != generation
                || !ReferenceEquals(material.Snapshot,
                    material.AuthenticatedStart.Epoch.Snapshot))
            {
                throw new ArgumentException(
                    "Client publication identity does not match its authenticated start.",
                    nameof(publication));
            }
            if (!_artifacts.TryReadPublished(out P13SealedCanonicalArtifact artifact))
            {
                throw new InvalidOperationException(
                    "Client publication requires a current sealed artifact.");
            }
            return Reserve(new PublicationBinding(
                generation, artifact, publication.LocalAuthority, publication.Runtime));
        }
        public void ClearExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                RequireLive();
                if (_reservation != null || _active == null
                    || _active.Generation != generation)
                {
                    throw new InvalidOperationException(
                        "Only the exact active P13 generation may clear publication.");
                }
                try
                {
                    if (_active.FreshGenesis == null)
                        _hostSession.ResetExact(generation);
                    else
                        _hostPublication.ClearExact(generation);
                    _transport.ClearExact(generation, _active.Runtime.Control);
                    _localAuthority.Reset();
                    ClearHostPublication(_active);
                    ReleasePublishedNativeTickFacts(_active, generation);
                    _active = null;
                }
                catch
                {
                    _terminal = true;
                    throw;
                }
            }
        }
        private IP13GenerationPublicationReservation Reserve(
            PublicationBinding binding)
        {
            lock (_gate)
            {
                RequireLive();
                Validate(binding);
                if (_reservation != null || _active != null)
                {
                    throw new InvalidOperationException(
                        "A P13 generation publication is already reserved or active.");
                }
                _reservation = new PublicationReservation(this, binding);
                return _reservation;
            }
        }
        private void Commit(PublicationReservation reservation)
        {
            lock (_gate)
            {
                RequireLive();
                if (!ReferenceEquals(_reservation, reservation))
                {
                    throw new InvalidOperationException(
                        "P13 publication reservation is stale or already consumed.");
                }
                Validate(reservation.Binding);
                PublicationBinding binding = reservation.Binding;
                HostAuthorityLifecycleBinding lifecycle = null;
                bool hostFactsBound = false;
                bool transportBound = false;
                bool authorityBound = false;
                bool hostPublished = false;
                try
                {
                    if (binding.FreshGenesis != null)
                    {
                        lifecycle = _hostLifecycle.BindFreshGenesis(
                            binding.FreshGenesis.Result.Seed,
                            binding.FreshGenesis.Origin.HostCompletion);
                        _hostAdmissionFacts.BindFreshGenesis(
                            binding.FreshGenesis.Result.Seed,
                            lifecycle,
                            binding.FreshGenesis.Result.GenerationMaterial);
                        hostFactsBound = true;
                    }
                    _transport.Bind(binding.Runtime.Control);
                    transportBound = true;
                    try
                    {
                        _localAuthority.Bind(binding.LocalAuthority);
                        authorityBound = true;
                    }
                    catch
                    {
                        _transport.ClearExact(
                            binding.Generation, binding.Runtime.Control);
                        transportBound = false;
                        throw;
                    }
                    if (binding.FreshGenesis != null)
                    {
                        _hostPublication.Publish(
                            binding.FreshGenesis.Result.Seed);
                        hostPublished = true;
                    }
                    if (lifecycle != null)
                        _hostLifecycle.CommitFreshGenesis(
                            lifecycle,
                            binding.FreshGenesis.Origin.HostCompletion);
                    binding.HostLifecycle = lifecycle;
                    CommitNativeTickFacts(binding);
                    _active = binding;
                    _reservation = null;
                }
                catch
                {
                    Exception rollbackFailure = null;
                    if (hostPublished)
                    {
                        try { _hostPublication.ClearExact(binding.Generation); }
                        catch (Exception exception) { rollbackFailure ??= exception; }
                    }
                    if (authorityBound)
                    {
                        try { _localAuthority.Reset(); }
                        catch (Exception exception) { rollbackFailure ??= exception; }
                    }
                    if (transportBound)
                    {
                        try
                        {
                            _transport.ClearExact(
                                binding.Generation, binding.Runtime.Control);
                        }
                        catch (Exception exception) { rollbackFailure ??= exception; }
                    }
                    if (hostFactsBound)
                    {
                        try
                        {
                            _hostAdmissionFacts.ClearAfterTerminalGeneration(
                                lifecycle);
                        }
                        catch (Exception exception) { rollbackFailure ??= exception; }
                    }
                    if (lifecycle != null)
                    {
                        try
                        {
                            _hostLifecycle.ClearAfterTerminalGeneration(lifecycle);
                        }
                        catch (Exception exception) { rollbackFailure ??= exception; }
                    }
                    try { ReleasePendingNativeTickFacts(binding); }
                    catch (Exception exception) { rollbackFailure ??= exception; }
                    _terminal = rollbackFailure != null;
                    _reservation = null;
                    if (rollbackFailure != null)
                    {
                        throw new InvalidOperationException(
                            "Fresh generation publication rollback failed closed.",
                            rollbackFailure);
                    }
                    throw;
                }
            }
        }
        private void Release(PublicationReservation reservation)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_reservation, reservation))
                    return;
                ReleasePendingNativeTickFacts(reservation.Binding);
                _reservation = null;
            }
        }
        private void Validate(PublicationBinding binding)
        {
            if (binding == null || binding.Generation.Value <= 0
                || binding.Artifact == null || binding.LocalAuthority == null
                || binding.Runtime?.Control == null || binding.Runtime.Simulation == null
                || binding.Runtime.NativeLayout == null
                || binding.Runtime.NativeLayout.CanonicalGeneration != binding.Generation
                || binding.Runtime.Control.CanonicalGeneration != binding.Generation
                || binding.Runtime.Simulation.CanonicalGeneration != binding.Generation
                || binding.Artifact.Manifest?.PrefixAnchor?.CanonicalGeneration
                    != binding.Generation
                || !binding.Artifact.IsCurrent()
                || !_artifacts.TryReadPublished(
                    out P13SealedCanonicalArtifact current)
                || !ReferenceEquals(current.Snapshot, binding.Artifact.Snapshot)
                || current.SnapshotGeneration != binding.Artifact.SnapshotGeneration)
            {
                throw new InvalidOperationException(
                    "P13 publication requires one exact current artifact and generation.");
            }
        }
        private void RequireLive()
        {
            if (_terminal)
                throw new InvalidOperationException(
                    "P13 generation publication port is terminal.");
        }

        private void ClearHostPublication(PublicationBinding binding)
        {
            HostAuthorityLifecycleBinding lifecycle = binding.HostLifecycle;
            if (lifecycle == null)
                return;
            _hostAdmissionFacts.ClearAfterTerminalGeneration(lifecycle);
            _hostLifecycle.ClearAfterTerminalGeneration(lifecycle);
            binding.HostLifecycle = null;
        }

        private static void CommitNativeTickFacts(PublicationBinding binding)
        {
            P13FreshHostGenesisClaimLease claim =
                binding.FreshGenesis?.GenesisClaim;
            if (claim == null)
                return;
            if (claim.State != P13FreshHostGenesisClaimState.Pending)
                throw new InvalidOperationException(
                    "Fresh publication requires a pending native timing claim.");
            claim.CommitPublished();
        }

        private static void ReleasePendingNativeTickFacts(
            PublicationBinding binding)
        {
            P13FreshHostGenesisClaimLease claim =
                binding.FreshGenesis?.GenesisClaim;
            if (claim?.State == P13FreshHostGenesisClaimState.Pending)
                claim.ReleaseUnpublished();
        }

        private static void ReleasePublishedNativeTickFacts(
            PublicationBinding binding,
            CanonicalEpochGeneration generation)
        {
            P13FreshHostGenesisClaimLease claim =
                binding.FreshGenesis?.GenesisClaim;
            if (claim == null)
                return;
            if (claim.State != P13FreshHostGenesisClaimState.Published)
                throw new InvalidOperationException(
                    "Fresh publication lost its published native timing claim.");
            claim.ReleasePublished(generation);
        }

        private sealed class PublicationBinding
        {
            internal CanonicalEpochGeneration Generation { get; }
            internal P13SealedCanonicalArtifact Artifact { get; }
            internal TrustedProposalIdentity LocalAuthority { get; }
            internal P13GenerationPublicationRuntime Runtime { get; }
            internal P13FreshGenesisPublicationMaterial FreshGenesis { get; }
            internal HostAuthorityLifecycleBinding HostLifecycle { get; set; }
            internal PublicationBinding(
                CanonicalEpochGeneration generation,
                P13SealedCanonicalArtifact artifact,
                TrustedProposalIdentity localAuthority,
                P13GenerationPublicationRuntime runtime,
                P13FreshGenesisPublicationMaterial freshGenesis = null)
            {
                Generation = generation;
                Artifact = artifact ?? throw new ArgumentNullException(nameof(artifact));
                LocalAuthority = localAuthority ?? throw new ArgumentNullException(nameof(localAuthority));
                Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
                FreshGenesis = freshGenesis;
            }
        }

        private sealed class PublicationReservation
            : IP13GenerationPublicationReservation
        {
            private readonly ProductionP13GenerationPublicationPort _owner;
            private bool _committed;

            internal PublicationBinding Binding { get; }

            internal PublicationReservation(
                ProductionP13GenerationPublicationPort owner,
                PublicationBinding binding)
            {
                _owner = owner ?? throw new ArgumentNullException(nameof(owner));
                Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            }

            public void Commit()
            {
                if (_committed)
                    throw new InvalidOperationException(
                        "P13 publication reservation is already committed.");
                _owner.Commit(this);
                _committed = true;
            }

            public void Dispose()
            {
                if (!_committed)
                    _owner.Release(this);
            }
        }
    }
}
