using System;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class ProductionProcessTopology
    {
        private static readonly object CreateGate = new object();
        private static bool _createConsumed;

        private readonly ProcessCompositionGraph _graph;
        private readonly object _lifetimeGate = new object();
        private bool _installed;
        private bool _tornDown;

        private ProductionProcessTopology(ProcessCompositionGraph graph)
        {
            _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        }

        public static MultiplayerBootstrapConfiguration CreateConfiguration(
            Harmony exactHarmony,
            MultiplayerDurableStorageRoot durableStorage)
        {
            if (exactHarmony == null)
                throw new ArgumentNullException(nameof(exactHarmony));
            if (durableStorage == null)
                throw new ArgumentNullException(nameof(durableStorage));
            lock (CreateGate)
            {
                if (_createConsumed)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.DuplicateCreate,
                        "process-topology.create",
                        "production_topology_create_is_one_shot");
                }
                _createConsumed = true;
            }

            ProcessCompositionGraph graph = ProcessCompositionGraph.Compose(
                exactHarmony, durableStorage);
            return new MultiplayerBootstrapConfiguration(
                new ProductionProcessTopology(graph));
        }

        internal MultiplayerPersistentRoot Install()
        {
            lock (_lifetimeGate)
            {
                if (_tornDown)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.AlreadyTornDown,
                        "process-topology.install",
                        "production_topology_was_torn_down");
                }
                if (_installed)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.DuplicateInstall,
                        "process-topology.install",
                        "production_topology_install_is_one_shot");
                }

                if (!_graph.IsRootComplete)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.RootCompositionIncomplete,
                        "process-topology.root",
                        "production_root_wiring_is_incomplete");
                }

                _graph.Install();
                _installed = true;
                return _graph.Root
                    ?? throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.RootCompositionIncomplete,
                        "process-topology.root",
                        "production_root_install_returned_no_root");
            }
        }

        internal void Teardown()
        {
            lock (_lifetimeGate)
            {
                if (_tornDown)
                    return;
                _tornDown = true;
                _graph.Teardown();
            }
        }

        private sealed class ProcessCompositionGraph
        {
            private readonly IProductionNativeRuntime _nativeRuntime;
            private readonly ProductionProcessIdentityGraph _identities;
            private readonly GenerationSimulationLoopBindingSlot _loop;
            private readonly ProductionSessionLifecycleBridge _sessions;
            private bool _installed;

            internal MultiplayerPersistentRoot Root { get; private set; }
            internal bool IsRootComplete => Root != null;

            private ProcessCompositionGraph(
                IProductionNativeRuntime nativeRuntime,
                ProductionProcessIdentityGraph identities,
                GenerationSimulationLoopBindingSlot loop,
                ProductionSessionLifecycleBridge sessions,
                MultiplayerPersistentRoot root)
            {
                _nativeRuntime = nativeRuntime
                    ?? throw new ArgumentNullException(nameof(nativeRuntime));
                _identities = identities
                    ?? throw new ArgumentNullException(nameof(identities));
                _loop = loop ?? throw new ArgumentNullException(nameof(loop));
                _sessions = sessions
                    ?? throw new ArgumentNullException(nameof(sessions));
                Root = root ?? throw new ArgumentNullException(nameof(root));
            }

            internal static ProcessCompositionGraph Compose(
                Harmony harmony,
                MultiplayerDurableStorageRoot durableStorage)
            {
                if (harmony == null)
                    throw new ArgumentNullException(nameof(harmony));
                if (durableStorage == null)
                    throw new ArgumentNullException(nameof(durableStorage));
                ProductionPreRootComposition preRoot = ComposePreRoot(harmony);
                RequireNativeLayout(preRoot);
                MultiplayerPersistentRoot root;
                try
                {
                    ProductionGenerationOwnerBundle owners =
                        ProductionPersistentRootComposition.PrepareOwners(
                            preRoot, durableStorage);
                    ProductionGenerationProviderComposition.Compose(
                        preRoot, owners);
                    RequireGenerationComposition(preRoot);
                    root = ProductionPersistentRootComposition.Compose(
                        preRoot, owners);
                }
                catch (ProductionGenerationRootCompositionException exception)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.RootCompositionIncomplete,
                        ProductionGenerationAssemblyCompositionException.CompositionSeam,
                        ProductionGenerationAssemblyCompositionException.CompositionDetailId,
                        exception);
                }
                catch (ProductionGenerationAssemblyCompositionException exception)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.RootCompositionIncomplete,
                        ProductionGenerationAssemblyCompositionException.CompositionSeam,
                        ProductionGenerationAssemblyCompositionException.CompositionDetailId,
                        exception);
                }
                catch (Exception exception)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.RootCompositionIncomplete,
                        "process-topology.persistent-root",
                        "persistent_root_composition_failed",
                        exception);
                }
                return new ProcessCompositionGraph(
                    preRoot.Protocol.NativeRuntime,
                    preRoot.Identities,
                    preRoot.Generation.Loop,
                    preRoot.Generation.RequireOperationalAssemblyBinding().Lifecycle,
                    root);
            }

            private static ProductionPreRootComposition ComposePreRoot(
                Harmony harmony)
            {
                try
                {
                    return ProductionPreRootComposition.Compose(harmony);
                }
                catch (ProductionPreRootCompositionException exception)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.NativeRuntimeUnavailable,
                        exception.Seam,
                        exception.DetailId,
                        exception.InnerException ?? exception);
                }
                catch (Exception exception)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.NativeRuntimeUnavailable,
                        "game-bridge.native.runtime",
                        "native_production_native_runtime_unavailable",
                        exception);
                }
            }

            private static void RequireNativeLayout(
                ProductionPreRootComposition preRoot)
            {
                if (preRoot.Protocol.NativeLayout == null)
                {
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.NativeLayoutProviderUnavailable,
                        "native.native-layout.manifest-provider",
                        "canonical_native_bucket_cursor_provider_missing");
                }
            }

            private static void RequireGenerationComposition(
                ProductionPreRootComposition preRoot)
            {
                ProductionGenerationRootCompositionResult result =
                    ProductionGenerationRootComposition.Compose(
                        new ProductionGenerationRootEvidence(
                            preRoot.Identities,
                            preRoot.Protocol,
                            preRoot.Generation));
                if (result.CanBindAtomically)
                    return;
                throw ProductionCompositionTerminal.Create(
                    ProductionCompositionTerminalCode.RootCompositionIncomplete,
                    ProductionGenerationAssemblyCompositionException.CompositionSeam,
                    ProductionGenerationAssemblyCompositionException.CompositionDetailId,
                    new ProductionGenerationRootCompositionException(result));
            }

            internal void Install()
            {
                if (_installed)
                    throw ProductionCompositionTerminal.Create(
                        ProductionCompositionTerminalCode.DuplicateInstall,
                        "process-topology.graph-install",
                        "production_graph_install_is_one_shot");
                _sessions.PrepareAuthenticatedBootstrap();
                try
                {
                    _nativeRuntime.Install(_loop);
                    _identities.MarkNativeIngressInstalled();
                    _installed = true;
                }
                catch
                {
                    _identities.MarkNativeIngressUninstalled();
                    _nativeRuntime.Teardown();
                    throw;
                }
            }

            internal void Teardown()
            {
                if (!_installed)
                    return;
                _identities.MarkNativeIngressUninstalled();
                try
                {
                    _nativeRuntime.Teardown();
                }
                finally
                {
                    _installed = false;
                }
            }
        }
    }
}
