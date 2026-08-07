using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal static class ProductionGenerationAssemblyProviderIds
    {
        internal const string SimulationFactory = "generation.simulation.factory";
        internal const string SessionControlFactory =
            "generation.session-control.factory";
        internal const string CommandPlaneFactory =
            "generation.command-plane.factory";
        internal const string Publication = "generation.publication";
        internal const string GenesisExecutor = "generation.genesis.executor";
        internal const string NativeLayout = "generation.native-layout";
        internal const string FreshHostOrigins = "generation.fresh-host.origins";
        internal const string FreshHostRandomFacts =
            "generation.fresh-host.random-facts";
        internal const string FreshHostControlInputs =
            "generation.fresh-host.control-inputs";
        internal const string ClientSessionStart =
            "generation.client.session-start";
        internal const string ClientControlInputs =
            "generation.client.control-inputs";

        private static readonly IReadOnlyList<string> AllIds = Array.AsReadOnly(
            new[]
            {
                SimulationFactory,
                SessionControlFactory,
                CommandPlaneFactory,
                Publication,
                GenesisExecutor,
                NativeLayout,
                FreshHostOrigins,
                FreshHostRandomFacts,
                FreshHostControlInputs,
                ClientSessionStart,
                ClientControlInputs
            });

        private static readonly IReadOnlyList<string> RootBlockerIds =
            Array.AsReadOnly(
                new[]
                {
                    SimulationFactory,
                    CommandPlaneFactory,
                    GenesisExecutor,
                    FreshHostOrigins,
                    FreshHostControlInputs,
                    ClientSessionStart,
                    ClientControlInputs,
                    NativeLayout
                });

        internal static IReadOnlyList<string> All => AllIds;
        internal static IReadOnlyList<string> RootBlockers => RootBlockerIds;
    }

    internal sealed class ProductionGenerationFactoryProviders
    {
        internal ProductionGenerationSimulationFactory Simulations { get; }
        internal ProductionSessionControlFactory Controls { get; }
        internal IGenerationCommandPlaneFactory CommandPlanes { get; }

        internal ProductionGenerationFactoryProviders(
            ProductionGenerationSimulationFactory simulations,
            ProductionSessionControlFactory controls,
            IGenerationCommandPlaneFactory commandPlanes)
        {
            Simulations = simulations
                ?? throw Missing(ProductionGenerationAssemblyProviderIds.SimulationFactory);
            Controls = controls
                ?? throw Missing(ProductionGenerationAssemblyProviderIds.SessionControlFactory);
            CommandPlanes = commandPlanes
                ?? throw Missing(ProductionGenerationAssemblyProviderIds.CommandPlaneFactory);
        }

        private static ArgumentNullException Missing(string providerId)
            => ProductionGenerationProviderException.Missing(providerId);
    }

    internal sealed class ProductionGenerationRuntimeProviders
    {
        internal IGenerationPublicationPort Publication { get; }
        internal FreshHostGenesisBootstrapExecutor Genesis { get; }
        internal ICanonicalNativeLayoutPort NativeLayout { get; }

        internal ProductionGenerationRuntimeProviders(
            IGenerationPublicationPort publication,
            FreshHostGenesisBootstrapExecutor genesis,
            ICanonicalNativeLayoutPort nativeLayout)
        {
            Publication = publication
                ?? throw Missing(ProductionGenerationAssemblyProviderIds.Publication);
            Genesis = genesis
                ?? throw Missing(ProductionGenerationAssemblyProviderIds.GenesisExecutor);
            NativeLayout = nativeLayout
                ?? throw Missing(ProductionGenerationAssemblyProviderIds.NativeLayout);
        }

        private static ArgumentNullException Missing(string providerId)
            => ProductionGenerationProviderException.Missing(providerId);
    }

    internal sealed class ProductionGenerationActivationProviders
    {
        internal FreshHostActivationPorts FreshHost { get; }
        internal SessionActivationSources Activation { get; }

        internal ProductionGenerationActivationProviders(
            FreshHostActivationPorts freshHost,
            SessionActivationSources activation)
        {
            FreshHost = freshHost
                ?? throw Missing(ProductionGenerationAssemblyProviderIds.FreshHostOrigins);
            Activation = activation
                ?? throw Missing(
                    ProductionGenerationAssemblyProviderIds.FreshHostControlInputs);
        }

        private static ArgumentNullException Missing(string providerId)
            => ProductionGenerationProviderException.Missing(providerId);
    }

    internal sealed class ProductionGenerationAssemblyProviders
    {
        internal ProductionGenerationFactoryProviders Factories { get; }
        internal ProductionGenerationRuntimeProviders Runtime { get; }
        internal ProductionGenerationActivationProviders Activation { get; }

        internal ProductionGenerationAssemblyProviders(
            ProductionGenerationFactoryProviders factories,
            ProductionGenerationRuntimeProviders runtime,
            ProductionGenerationActivationProviders activation)
        {
            Factories = factories ?? throw new ArgumentNullException(nameof(factories));
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            Activation = activation
                ?? throw new ArgumentNullException(nameof(activation));
        }
    }

    internal static class ProductionGenerationProviderException
    {
        internal static ArgumentNullException Missing(string providerId)
            => new ArgumentNullException(
                providerId,
                "Required production generation provider is absent: " + providerId + ".");
    }

    internal sealed class ProductionGenerationAssemblyProviderBinding
    {
        internal GenerationAssemblyCoordinator Coordinator { get; }
        internal ProductionSessionLifecycleBridge Lifecycle { get; }

        private ProductionGenerationAssemblyProviderBinding(
            GenerationAssemblyCoordinator coordinator,
            ProductionSessionLifecycleBridge lifecycle)
        {
            Coordinator = coordinator
                ?? throw new ArgumentNullException(nameof(coordinator));
            Lifecycle = lifecycle
                ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        internal static ProductionGenerationAssemblyProviderBinding Create(
            ProductionGenerationAssemblyProviders providers,
            GenerationProcessSlots slots,
            SessionTerminationSlot termination)
        {
            if (providers == null) throw new ArgumentNullException(nameof(providers));
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            if (termination == null) throw new ArgumentNullException(nameof(termination));
            var coordinator = new GenerationAssemblyCoordinator(
                new GenerationAssemblyFactories(
                    providers.Factories.Simulations,
                    providers.Factories.Controls,
                    providers.Factories.CommandPlanes),
                slots,
                new GenerationAssemblyServices(
                    providers.Runtime.Publication,
                    providers.Runtime.Genesis,
                    new GenerationAssemblyGuards(
                        providers.Runtime.NativeLayout,
                        termination),
                    providers.Activation.Activation.ClientPreloads));
            var lifecycle = new ProductionSessionLifecycleBridge(
                providers.Activation.FreshHost,
                coordinator,
                providers.Activation.Activation);
            return new ProductionGenerationAssemblyProviderBinding(
                coordinator,
                lifecycle);
        }
    }
}
