using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionGenerationProviderInputs
    {
        internal ProductionGenerationSimulationFactory SimulationFactory { get; }
        internal ProductionSessionControlFactory SessionControlFactory { get; }
        internal IGenerationCommandPlaneFactory CommandPlaneFactory { get; }
        internal IGenerationPublicationPort Publication { get; }
        internal FreshHostGenesisBootstrapExecutor GenesisExecutor { get; }
        internal ICanonicalNativeLayoutPort NativeLayout { get; }
        internal IFreshHostGenesisActivationSource FreshHostOrigins { get; }
        internal IFreshHostWorldRandomFactSource FreshHostRandomFacts { get; }
        internal IFreshHostControlInputsFactory FreshHostControlInputs { get; }
        internal IAuthenticatedClientPreloadSource ClientSessionPreload { get; }
        internal IClientControlInputsSource ClientControlInputs { get; }
        internal IClientSnapshotActivationFactory ClientActivation { get; }
        internal IClientHelloSource ClientHello { get; }

        internal ProductionGenerationProviderInputs(
            ProductionGenerationSimulationFactory simulationFactory,
            ProductionSessionControlFactory sessionControlFactory,
            IGenerationCommandPlaneFactory commandPlaneFactory,
            IGenerationPublicationPort publication,
            FreshHostGenesisBootstrapExecutor genesisExecutor,
            ICanonicalNativeLayoutPort nativeLayout,
            IFreshHostGenesisActivationSource freshHostOrigins,
            IFreshHostWorldRandomFactSource freshHostRandomFacts,
            IFreshHostControlInputsFactory freshHostControlInputs,
            IAuthenticatedClientPreloadSource clientSessionPreload,
            IClientControlInputsSource clientControlInputs,
            IClientSnapshotActivationFactory clientActivation,
            IClientHelloSource clientHello)
        {
            SimulationFactory = simulationFactory
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.SimulationFactory);
            SessionControlFactory = sessionControlFactory
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.SessionControlFactory);
            CommandPlaneFactory = commandPlaneFactory
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.CommandPlaneFactory);
            Publication = publication
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.Publication);
            GenesisExecutor = genesisExecutor
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.GenesisExecutor);
            NativeLayout = nativeLayout
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.NativeLayout);
            FreshHostOrigins = freshHostOrigins
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.FreshHostOrigins);
            FreshHostRandomFacts = freshHostRandomFacts
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.FreshHostRandomFacts);
            FreshHostControlInputs = freshHostControlInputs
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.FreshHostControlInputs);
            ClientSessionPreload = clientSessionPreload
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.ClientSessionStart);
            ClientControlInputs = clientControlInputs
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.ClientControlInputs);
            ClientActivation = clientActivation
                ?? throw ProductionGenerationProviderException.Missing(
                    ProductionGenerationAssemblyProviderIds.ClientSessionStart);
            ClientHello = clientHello
                ?? throw new ArgumentNullException(nameof(clientHello));
        }
    }

    internal sealed class ProductionGenerationProviderComposer
    {
        private const int ProviderCount = 11;
        private readonly ProductionGenerationSlots _slots;
        private readonly HostAuthoritySessionSlot _hostSession;
        private readonly HostWorldReloadFence _hostReloadFence;
        private bool _composeAttempted;

        // The host session slot and the reload fence are owner-bundle members,
        // not frozen providers, so they reach the composer directly instead of
        // travelling through the typed provider inputs.
        internal ProductionGenerationProviderComposer(
            ProductionGenerationSlots slots,
            HostAuthoritySessionSlot hostSession,
            HostWorldReloadFence hostReloadFence)
        {
            _slots = slots ?? throw new ArgumentNullException(nameof(slots));
            _hostSession = hostSession
                ?? throw new ArgumentNullException(nameof(hostSession));
            _hostReloadFence = hostReloadFence
                ?? throw new ArgumentNullException(nameof(hostReloadFence));
        }

        internal ProductionGenerationAssemblyProviderBinding Compose(
            ProductionGenerationProviderInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (_composeAttempted)
                throw new InvalidOperationException(
                    "Production generation provider composition is one-shot.");
            _composeAttempted = true;

            RequireClosedProviderIds();
            RequireDistinctOwners(inputs);

            var providers = new ProductionGenerationAssemblyProviders(
                new ProductionGenerationFactoryProviders(
                    inputs.SimulationFactory,
                    inputs.SessionControlFactory,
                    inputs.CommandPlaneFactory),
                new ProductionGenerationRuntimeProviders(
                    inputs.Publication,
                    inputs.GenesisExecutor,
                    inputs.NativeLayout),
                new ProductionGenerationActivationProviders(
                    new FreshHostActivationPorts(
                        inputs.FreshHostOrigins,
                        inputs.FreshHostRandomFacts,
                        _hostSession,
                        _hostReloadFence),
                    new SessionActivationSources(
                        inputs.FreshHostControlInputs,
                        inputs.ClientSessionPreload,
                        inputs.ClientControlInputs,
                        inputs.ClientActivation,
                        inputs.ClientHello)));

            _slots.BindOperationalAssembly(providers);
            return _slots.RequireOperationalAssemblyBinding();
        }

        private static void RequireClosedProviderIds()
        {
            IReadOnlyList<string> ids = ProductionGenerationAssemblyProviderIds.All;
            if (ids.Count != ProviderCount)
                throw new InvalidOperationException(
                    "Production generation provider ids are not closed.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    throw new InvalidOperationException(
                        "Production generation provider ids are not unique.");
            }
        }

        private static void RequireDistinctOwners(
            ProductionGenerationProviderInputs inputs)
        {
            var owners = new HashSet<object>(OwnerReferenceComparer.Instance);
            foreach (object owner in new object[]
                     {
                         inputs.SimulationFactory,
                         inputs.SessionControlFactory,
                         inputs.CommandPlaneFactory,
                         inputs.Publication,
                         inputs.GenesisExecutor,
                         inputs.NativeLayout,
                         inputs.FreshHostOrigins,
                         inputs.FreshHostRandomFacts,
                         inputs.FreshHostControlInputs,
                         inputs.ClientSessionPreload,
                         inputs.ClientControlInputs,
                         inputs.ClientActivation,
                         inputs.ClientHello
                     })
            {
                if (!owners.Add(owner))
                    throw new InvalidOperationException(
                        "Production generation provider owners must be unique.");
            }
        }

        private sealed class OwnerReferenceComparer : IEqualityComparer<object>
        {
            internal static readonly OwnerReferenceComparer Instance = new();

            public new bool Equals(object x, object y)
                => ReferenceEquals(x, y);

            public int GetHashCode(object value)
                => RuntimeHelpers.GetHashCode(value);
        }
    }
}
