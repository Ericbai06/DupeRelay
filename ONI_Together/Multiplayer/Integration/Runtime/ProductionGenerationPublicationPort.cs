using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionGenerationPublicationPort
        : IGenerationPublicationPort
    {
        private readonly object _gate = new object();
        private readonly SealedArtifactLifecycle _artifacts;
        private readonly ProductionProcessTransportBindingSlot _transport;
        private readonly LocalAuthorityIdentitySlot _localAuthority;
        private readonly HostAuthorityLifecycleBindingSlot _hostLifecycle;
        private readonly HostGenerationAdmissionFactsSlot _hostAdmissionFacts;
        private readonly HostAuthoritySessionSlot _hostSession;
        private readonly ProductionHostSessionRuntimePublicationSlot _hostPublication;
        private readonly ProductionClientWorldBindingSlot _clientPublication;
        private PublicationReservation _reservation;
        private PublicationBinding _active;
        private bool _terminal;
        internal ProductionGenerationPublicationPort(
            SealedArtifactLifecycle artifacts,
            ProductionProcessTransportBindingSlot transport,
            LocalAuthorityIdentitySlot localAuthority,
            HostAuthorityLifecycleBindingSlot hostLifecycle,
            HostGenerationAdmissionFactsSlot hostAdmissionFacts,
            HostAuthoritySessionSlot hostSession,
            ProductionHostSessionRuntimePublicationSlot hostPublication,
            ProductionClientWorldBindingSlot clientPublication)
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
            _clientPublication = clientPublication
                ?? throw new ArgumentNullException(nameof(clientPublication));
        }
        public IGenerationPublicationReservation PrepareFreshHost(
            FreshGenerationPublication publication)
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
                    != FreshHostGenesisClaimState.Pending)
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
        public IGenerationPublicationReservation PrepareClient(
            ClientGenerationPublication publication)
        {
            if (publication == null) throw new ArgumentNullException(nameof(publication));
            VerifiedClientGenerationMaterial material = publication.Material;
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
            if (!_artifacts.TryReadPublished(out SealedCanonicalArtifact artifact))
            {
                throw new InvalidOperationException(
                    "Client publication requires a current sealed artifact.");
            }
            return Reserve(new PublicationBinding(
                generation, artifact, publication.LocalAuthority, publication.Runtime,
                clientStart: material.AuthenticatedStart));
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
                        "Only the exact active  generation may clear publication.");
                }
                try
                {
                    if (_active.FreshGenesis == null)
                    {
                        _hostSession.ResetExact(generation);
                        if (_active.ClientStart != null)
                            _clientPublication.ClearExact(generation);
                    }
                    else
                    {
                        _hostPublication.ClearExact(generation);
                    }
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
        private IGenerationPublicationReservation Reserve(
            PublicationBinding binding)
        {
            lock (_gate)
            {
                RequireLive();
                Validate(binding);
                if (_reservation != null || _active != null)
                {
                    throw new InvalidOperationException(
                        "A  generation publication is already reserved or active.");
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
                        "publication reservation is stale or already consumed.");
                }
                Validate(reservation.Binding);
                PublicationBinding binding = reservation.Binding;
                HostAuthorityLifecycleBinding lifecycle = null;
                bool hostFactsBound = false;
                bool transportBound = false;
                bool authorityBound = false;
                bool hostPublished = false;
                bool clientPublished = false;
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
                    else if (binding.ClientStart != null)
                    {
                        // The joiner's counterpart to the host publish above.
                        // This call is what reaches StartNativeLoad and puts
                        // the transferred world on screen; it goes last in the
                        // commit so a world load never starts over state that
                        // is still capable of rolling back.
                        _clientPublication.Publish(binding.ClientStart);
                        clientPublished = true;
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
                    if (clientPublished)
                    {
                        try { _clientPublication.ClearExact(binding.Generation); }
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
                    out SealedCanonicalArtifact current)
                || !ReferenceEquals(current.Snapshot, binding.Artifact.Snapshot)
                || current.SnapshotGeneration != binding.Artifact.SnapshotGeneration)
            {
                throw new InvalidOperationException(
                    "publication requires one exact current artifact and generation.");
            }
        }
        private void RequireLive()
        {
            if (_terminal)
                throw new InvalidOperationException(
                    "generation publication port is terminal.");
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
            FreshHostGenesisClaimLease claim =
                binding.FreshGenesis?.GenesisClaim;
            if (claim == null)
                return;
            if (claim.State != FreshHostGenesisClaimState.Pending)
                throw new InvalidOperationException(
                    "Fresh publication requires a pending native timing claim.");
            claim.CommitPublished();
        }

        private static void ReleasePendingNativeTickFacts(
            PublicationBinding binding)
        {
            FreshHostGenesisClaimLease claim =
                binding.FreshGenesis?.GenesisClaim;
            if (claim?.State == FreshHostGenesisClaimState.Pending)
                claim.ReleaseUnpublished();
        }

        private static void ReleasePublishedNativeTickFacts(
            PublicationBinding binding,
            CanonicalEpochGeneration generation)
        {
            FreshHostGenesisClaimLease claim =
                binding.FreshGenesis?.GenesisClaim;
            if (claim == null)
                return;
            if (claim.State != FreshHostGenesisClaimState.Published)
                throw new InvalidOperationException(
                    "Fresh publication lost its published native timing claim.");
            claim.ReleasePublished(generation);
        }

        private sealed class PublicationBinding
        {
            internal CanonicalEpochGeneration Generation { get; }
            internal SealedCanonicalArtifact Artifact { get; }
            internal TrustedProposalIdentity LocalAuthority { get; }
            internal GenerationPublicationRuntime Runtime { get; }
            internal FreshGenesisPublicationMaterial FreshGenesis { get; }
            // A joiner's authenticated start. Publishing it is what loads the
            // transferred world, so it has to survive as far as Commit.
            internal ClientSessionStart ClientStart { get; }
            internal HostAuthorityLifecycleBinding HostLifecycle { get; set; }
            internal PublicationBinding(
                CanonicalEpochGeneration generation,
                SealedCanonicalArtifact artifact,
                TrustedProposalIdentity localAuthority,
                GenerationPublicationRuntime runtime,
                FreshGenesisPublicationMaterial freshGenesis = null,
                ClientSessionStart clientStart = null)
            {
                Generation = generation;
                Artifact = artifact ?? throw new ArgumentNullException(nameof(artifact));
                LocalAuthority = localAuthority ?? throw new ArgumentNullException(nameof(localAuthority));
                Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
                FreshGenesis = freshGenesis;
                ClientStart = clientStart;
            }
        }

        private sealed class PublicationReservation
            : IGenerationPublicationReservation
        {
            private readonly ProductionGenerationPublicationPort _owner;
            private bool _committed;

            internal PublicationBinding Binding { get; }

            internal PublicationReservation(
                ProductionGenerationPublicationPort owner,
                PublicationBinding binding)
            {
                _owner = owner ?? throw new ArgumentNullException(nameof(owner));
                Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            }

            public void Commit()
            {
                if (_committed)
                    throw new InvalidOperationException(
                        "publication reservation is already committed.");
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
