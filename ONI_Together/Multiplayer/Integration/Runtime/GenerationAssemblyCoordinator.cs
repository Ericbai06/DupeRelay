using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class GenerationAssemblyCoordinator
        : ISessionTerminationPort
    {
        private readonly object _gate = new object();
        private readonly ProductionGenerationSimulationFactory _simulations;
        private readonly ProductionSessionControlFactory _controls;
        private readonly GenerationSimulationLoopBindingSlot _loop;
        private readonly SessionControlSlot _controlSlot;
        private readonly IGenerationPublicationPort _publication;
        private readonly IGenerationCommandPlaneFactory _commandPlanes;
        private readonly GenerationSessionFactoriesSlot _sessionFactories;
        private readonly FreshHostGenesisBootstrapExecutor _genesis;
        private readonly ICanonicalNativeLayoutPort _nativeLayout;
        private readonly IAuthenticatedClientPreloadSource _bootstraps;
        private GenerationRuntime _active;
        private GenerationCommandPlane _activeCommandPlane;

        internal GenerationAssemblyCoordinator(
            GenerationAssemblyFactories factories,
            GenerationProcessSlots slots,
            GenerationAssemblyServices services)
        {
            if (factories == null) throw new ArgumentNullException(nameof(factories));
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            if (services == null) throw new ArgumentNullException(nameof(services));
            _simulations = factories.Simulations;
            _controls = factories.Controls;
            _commandPlanes = factories.CommandPlanes;
            _loop = slots.Loop;
            _controlSlot = slots.Control;
            _sessionFactories = slots.SessionFactories;
            _publication = services.Publication;
            _genesis = services.Genesis;
            _nativeLayout = services.Guards.NativeLayout;
            _bootstraps = services.Bootstraps;
            services.Guards.Termination.Bind(this);
        }
        public GenerationRuntime AssembleFreshHost(
            FreshHostAssemblyRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            lock (_gate)
            {
                RequireDetached();
                CanonicalEpochGeneration generation = request.Origin.CanonicalGeneration;
                GenerationSimulationAggregateOwner simulationOwner = null;
                GenerationSimulationAggregate simulation = null;
                ProductionSessionControl control = null;
                GenerationCommandPlane commandPlane = null;
                IGenerationPublicationReservation publication = null;
                IBootstrapActivationReservation bootstrapActivation = null;
                bool controlInstalled = false;
                bool factoriesInstalled = false;
                bool publicationCommitted = false;
                bool bootstrapCommitted = false;
                try
                {
                    NativeLayoutManifest nativeLayout =
                        _nativeLayout.SealFresh(generation);
                    _loop.BeginBinding(generation);
                    simulationOwner = _simulations.CreateFreshOwner(
                        request.Origin, request.NativeTickFacts);
                    simulation = simulationOwner.Aggregate;
                    _loop.BindGenesis(simulationOwner.Genesis);
                    FreshHostGenesisExecutionPreparation preparation =
                        _genesis.Prepare(simulationOwner);
                    FreshHostGenesisResult result = _genesis.Execute(preparation);
                    RequireFreshResult(generation, result);
                    CanonicalGenerationInputs controlInputs =
                        request.ControlInputs.Create(result)
                        ?? throw new InvalidOperationException(
                            "Fresh Stage B control inputs were not produced.");
                    if (controlInputs.CanonicalGeneration != generation)
                        throw new InvalidOperationException(
                            "Fresh Stage B control inputs target another generation.");
                    _controls.PrepareGeneration(
                        controlInputs, simulation.NativePlans, request.Bootstrap);
                    commandPlane = _commandPlanes.Create(
                        request.Bootstrap, controlInputs, simulation)
                        ?? throw new InvalidOperationException(
                            "Fresh generation command-plane factory returned no binding.");
                    control = _controls.ActivateGeneration(
                        controlInputs,
                        simulation.NativePlans,
                        request.Bootstrap,
                        commandPlane);
                    GenerationSessionFactories factories =
                        commandPlane.SessionFactories;
                    RequireFactories(generation, factories);
                    publication = _publication.PrepareFreshHost(
                        new FreshGenerationPublication(
                            new FreshGenesisPublicationMaterial(
                                request.Origin,
                                result,
                                request.GenesisClaim),
                            request.LocalAuthority,
                            new GenerationPublicationRuntime(
                                control, simulation, nativeLayout)))
                        ?? throw new InvalidOperationException(
                            "Fresh generation publication returned no reservation.");
                    simulation.BindRoleLoop(factories.Simulation);
                    _loop.PromoteGenesis(generation, simulation.Driver);
                    _sessionFactories.Install(factories);
                    factoriesInstalled = true;
                    _controlSlot.InstallForGeneration(control);
                    controlInstalled = true;
                    bootstrapActivation = _bootstraps.PrepareActive(
                        request.Bootstrap,
                        generation,
                        MultiplayerRuntimeRole.Host);
                    publication.Commit();
                    publicationCommitted = true;
                    bootstrapActivation.CommitActive();
                    bootstrapCommitted = true;
                    _active = new GenerationRuntime(simulation, control);
                    _activeCommandPlane = commandPlane;
                    return _active;
                }
                catch
                {
                    try
                    {
                        bootstrapActivation?.Dispose();
                        bootstrapActivation = null;
                        if (publicationCommitted)
                            _publication.ClearExact(generation);
                    }
                    finally
                    {
                        try
                        {
                            RollBackUnpublished(new GenerationRollbackState(
                                generation,
                                new GenerationRollbackRuntime(
                                    simulation,
                                    control,
                                    commandPlane,
                                    request.Bootstrap),
                                new GenerationInstallState(
                                    controlInstalled, factoriesInstalled)));
                        }
                        finally
                        {
                            try
                            {
                                ReleasePendingNativeTickFactsClaim(
                                    request.GenesisClaim);
                            }
                            finally
                            {
                                ReleaseBootstrapAfterFailure(
                                    request.Bootstrap,
                                    generation,
                                    bootstrapCommitted);
                            }
                        }
                    }
                    throw;
                }
                finally
                {
                    bootstrapActivation?.Dispose();
                    publication?.Dispose();
                }
            }
        }

        internal NativeLayoutManifest PrepareFreshHostLayout(
            CanonicalEpochGeneration generation)
            => _nativeLayout.SealFresh(generation);

        /// <summary>
        /// Moves a joiner's loop slot out of Loading once its world has actually
        /// loaded. Until this runs the slot answers Skip, which is what keeps
        /// the driver from being handed unarmed ordinary native calls while the
        /// world is still coming up.
        /// </summary>
        internal void PromoteClientLoaded()
        {
            lock (_gate)
            {
                GenerationRuntime active = _active
                    ?? throw new InvalidOperationException(
                        "No exact generation is active for client promotion.");
                _loop.PromoteLoaded(
                    active.CanonicalGeneration, active.Simulation.Driver);
            }
        }

        public GenerationRuntime AssembleClient(
            ClientAssemblyRequest request,
            IClientSnapshotActivationFactory clientActivation)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (clientActivation == null)
                throw new ArgumentNullException(nameof(clientActivation));
            lock (_gate)
            {
                RequireDetached();
                CanonicalEpochGeneration generation = request.Material.CanonicalGeneration;
                GenerationSimulationAggregateOwner simulationOwner = null;
                GenerationSimulationAggregate simulation = null;
                ProductionSessionControl control = null;
                GenerationCommandPlane commandPlane = null;
                ClientSnapshotActivation activation = null;
                IGenerationPublicationReservation publication = null;
                IBootstrapActivationReservation bootstrapActivation = null;
                bool controlInstalled = false;
                bool factoriesInstalled = false;
                bool publicationCommitted = false;
                bool bootstrapCommitted = false;
                try
                {
                    NativeLayoutManifest nativeLayout =
                        _nativeLayout.RequireClientLayout(
                            generation,
                            request.Material.Snapshot.DeterministicState.NativeSimulationState);
                    _loop.BeginLoading(generation);
                    simulationOwner = _simulations.CreateClientOwner(request.Material);
                    simulation = simulationOwner.Aggregate;
                    activation = clientActivation.Create(request.Material, simulation)
                        ?? throw new InvalidOperationException(
                            "Client snapshot activation returned no exact session start.");
                    if (activation.Start.Epoch.SnapshotGeneration
                        != request.Material.SnapshotGeneration
                        || activation.Start.Epoch.Snapshot.Manifest.PrefixAnchor
                            .CanonicalGeneration != generation)
                    {
                        throw new InvalidOperationException(
                            "Client snapshot activation changed the authenticated identity.");
                    }
                    _controls.PrepareGeneration(
                        request.ControlInputs,
                        simulation.NativePlans,
                        request.Bootstrap);
                    commandPlane = _commandPlanes.Create(
                        request.Bootstrap, request.ControlInputs, simulation)
                        ?? throw new InvalidOperationException(
                            "Client generation command-plane factory returned no binding.");
                    control = _controls.ActivateGeneration(
                        request.ControlInputs,
                        simulation.NativePlans,
                        request.Bootstrap,
                        commandPlane);
                    GenerationSessionFactories factories =
                        commandPlane.SessionFactories;
                    RequireFactories(generation, factories);
                    publication = _publication.PrepareClient(
                        new ClientGenerationPublication(
                            activation.VerifiedMaterial,
                            request.LocalAuthority,
                            new GenerationPublicationRuntime(
                                control, simulation, nativeLayout)))
                        ?? throw new InvalidOperationException(
                            "Client generation publication returned no reservation.");
                    simulation.BindRoleLoop(factories.Simulation);
                    _loop.BindLoaded(simulation);
                    _sessionFactories.Install(factories);
                    factoriesInstalled = true;
                    _controlSlot.InstallForGeneration(control);
                    controlInstalled = true;
                    bootstrapActivation = _bootstraps.PrepareActive(
                        request.Bootstrap,
                        generation,
                        MultiplayerRuntimeRole.Client);
                    publication.Commit();
                    publicationCommitted = true;
                    bootstrapActivation.CommitActive();
                    bootstrapCommitted = true;
                    _active = new GenerationRuntime(
                        simulation, control, activation);
                    _activeCommandPlane = commandPlane;
                    return _active;
                }
                catch
                {
                    try
                    {
                        bootstrapActivation?.Dispose();
                        bootstrapActivation = null;
                        if (publicationCommitted)
                            _publication.ClearExact(generation);
                    }
                    finally
                    {
                        try
                        {
                            RollBackUnpublished(new GenerationRollbackState(
                                generation,
                                new GenerationRollbackRuntime(
                                    simulation,
                                    control,
                                    commandPlane,
                                    request.Bootstrap,
                                    activation),
                                new GenerationInstallState(
                                    controlInstalled, factoriesInstalled)));
                        }
                        finally
                        {
                            ReleaseBootstrapAfterFailure(
                                request.Bootstrap,
                                generation,
                                bootstrapCommitted);
                        }
                    }
                    throw;
                }
                finally
                {
                    bootstrapActivation?.Dispose();
                    publication?.Dispose();
                }
            }
        }

        [Obsolete("Client activation must supply an exact snapshot activation factory.")]
        public GenerationRuntime AssembleClient(ClientAssemblyRequest request)
            => throw new InvalidOperationException(
                "Client generation assembly requires an exact snapshot activation factory.");

        public void TerminateSession()
        {
            lock (_gate)
            {
                GenerationRuntime active = _active
                    ?? throw new InvalidOperationException(
                        "No exact  generation is active for termination.");
                CanonicalEpochGeneration generation = active.CanonicalGeneration;
                active.ClientActivation?.ClearExact();
                _loop.BeginTerminating(generation);
                _loop.ClearExact(generation);
                _publication.ClearExact(generation);
                _sessionFactories.ClearExact(generation);
                try { active.Control.Release(_controlSlot); }
                finally
                {
                    try { _activeCommandPlane?.ReleaseUnpublished(); }
                    finally
                    {
                        try { active.Simulation.Dispose(); }
                        finally
                        {
                            try
                            {
                                _bootstraps.ReleaseActive(
                                    active.Control.Bootstrap,
                                    generation);
                            }
                            finally
                            {
                                _activeCommandPlane = null;
                                _active = null;
                            }
                        }
                    }
                }
            }
        }

        private void RollBackUnpublished(GenerationRollbackState rollback)
        {
            if (rollback == null) throw new ArgumentNullException(nameof(rollback));
            rollback.Runtime.ClientActivation?.ClearExact();
            if (_loop.Phase is GenerationSimulationLoopBindingPhase.Genesis
                or GenerationSimulationLoopBindingPhase.Bound)
                _loop.BeginTerminating(rollback.Generation);
            if (_loop.Phase != GenerationSimulationLoopBindingPhase.Detached)
                _loop.ClearExact(rollback.Generation);
            if (rollback.Installed.Factories)
                _sessionFactories.ClearExact(rollback.Generation);
            if (rollback.Installed.Control)
                rollback.Runtime.Control.Release(_controlSlot);
            else
                rollback.Runtime.Control?.ReleaseUninstalled();
            rollback.Runtime.CommandPlane?.ReleaseUnpublished();
            rollback.Runtime.Simulation?.Dispose();
        }

        private void RequireDetached()
        {
            if (_active != null
                || _activeCommandPlane != null
                || _loop.Phase != GenerationSimulationLoopBindingPhase.Detached)
            {
                throw new InvalidOperationException(
                    "A  generation is already assembled or binding.");
            }
        }

        private static void RequireFreshResult(
            CanonicalEpochGeneration generation,
            FreshHostGenesisResult result)
        {
            if (result?.Seed?.Position.CanonicalGeneration != generation
                || result.TickStart == null
                || result.TickCompletion == null
                || result.RetainedTail?.ExactEnvelopeBytes.Count != 1
                || !result.TickCompletionEnvelopeBytes.Equals(
                    result.RetainedTail.ExactEnvelopeBytes[0]))
            {
                throw new InvalidOperationException(
                    "Fresh genesis did not produce the exact J0/J1/J2 result "
                    + "with an exclusive J2 retained tail.");
            }
        }

        private static void RequireFactories(
            CanonicalEpochGeneration generation,
            GenerationSessionFactories factories)
        {
            if (factories.CanonicalGeneration != generation)
                throw new InvalidOperationException(
                    "Generation command-plane factories target another generation.");
        }

        private static void ReleasePendingNativeTickFactsClaim(
            FreshHostGenesisClaimLease claim)
        {
            if (claim?.State == FreshHostGenesisClaimState.Pending)
                claim.ReleaseUnpublished();
        }

        private void ReleaseBootstrapAfterFailure(
            AuthenticatedControlBootstrap bootstrap,
            CanonicalEpochGeneration generation,
            bool bootstrapCommitted)
        {
            if (bootstrapCommitted)
                _bootstraps.ReleaseActive(bootstrap, generation);
            else
                _bootstraps.ReleaseAttempt(bootstrap);
        }
    }
}
