using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;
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
        internal ProductionP13SessionControlFactory Controls { get; }
        internal IP13GenerationCommandPlaneFactory CommandPlanes { get; }

        internal ProductionGenerationFactoryProviders(
            ProductionGenerationSimulationFactory simulations,
            ProductionP13SessionControlFactory controls,
            IP13GenerationCommandPlaneFactory commandPlanes)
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
        internal IP13GenerationPublicationPort Publication { get; }
        internal FreshHostGenesisBootstrapExecutor Genesis { get; }
        internal ICanonicalNativeLayoutPort NativeLayout { get; }

        internal ProductionGenerationRuntimeProviders(
            IP13GenerationPublicationPort publication,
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
        internal P13SessionActivationSources Activation { get; }

        internal ProductionGenerationActivationProviders(
            FreshHostActivationPorts freshHost,
            P13SessionActivationSources activation)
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
        internal P13GenerationAssemblyCoordinator Coordinator { get; }
        internal ProductionSessionLifecycleBridge Lifecycle { get; }

        private ProductionGenerationAssemblyProviderBinding(
            P13GenerationAssemblyCoordinator coordinator,
            ProductionSessionLifecycleBridge lifecycle)
        {
            Coordinator = coordinator
                ?? throw new ArgumentNullException(nameof(coordinator));
            Lifecycle = lifecycle
                ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        internal static ProductionGenerationAssemblyProviderBinding Create(
            ProductionGenerationAssemblyProviders providers,
            P13GenerationProcessSlots slots,
            P13SessionTerminationSlot termination)
        {
            if (providers == null) throw new ArgumentNullException(nameof(providers));
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            if (termination == null) throw new ArgumentNullException(nameof(termination));
            var coordinator = new P13GenerationAssemblyCoordinator(
                new P13GenerationAssemblyFactories(
                    providers.Factories.Simulations,
                    providers.Factories.Controls,
                    providers.Factories.CommandPlanes),
                slots,
                new P13GenerationAssemblyServices(
                    providers.Runtime.Publication,
                    providers.Runtime.Genesis,
                    new P13GenerationAssemblyGuards(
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
