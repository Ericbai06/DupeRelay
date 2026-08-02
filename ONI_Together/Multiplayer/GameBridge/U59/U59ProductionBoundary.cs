using System;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.U59.Harmony;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;
using ONI_Together.Multiplayer.GameBridge.U59.World;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59ProductionBoundaryDependencies
    {
        public LifecycleRegistry Lifecycles { get; }
        public INativeLifecycleObservationSink LifecycleObservations { get; }
        public INativeWorldLoadCompletionSink WorldLoadCompletions { get; }
        public IHostNativeObservationCapturePort NativeObservationCapture { get; }

        public U59ProductionBoundaryDependencies(
            LifecycleRegistry lifecycles,
            INativeLifecycleObservationSink lifecycleObservations,
            INativeWorldLoadCompletionSink worldLoadCompletions,
            IHostNativeObservationCapturePort nativeObservationCapture)
        {
            Lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            LifecycleObservations = lifecycleObservations
                ?? throw new ArgumentNullException(nameof(lifecycleObservations));
            WorldLoadCompletions = worldLoadCompletions
                ?? throw new ArgumentNullException(nameof(worldLoadCompletions));
            NativeObservationCapture = nativeObservationCapture
                ?? throw new ArgumentNullException(nameof(nativeObservationCapture));
        }
    }

    public sealed class U59ProductionBoundary
    {
        private readonly HarmonyLib.Harmony _harmony;
        private readonly U59WorldLifecycleAdapter _worldLifecycle;
        private readonly U59LifecyclePatchAdapter _entityLifecycle;
        private readonly U59PreGenerationNativeTickFactsSource _preGenerationTicks;
        private readonly IHostNativeObservationCapturePort _nativeObservationCapture;
        private readonly U59HarmonyBootstrap _harmonyBootstrap = new();
        private U59HarmonyTargetCatalog _catalog;
        private U59NativeObservationIngressBindings _nativeObservationIngress;
        private HarmonySyncBridge _proposalBridge;
        private ToolHarmonyIngressBindings _toolIngress;
        private WorldHarmonyIngressBindings _worldIngress;
        private SocialHarmonyIngressBindings _socialIngress;
        private bool _installed;

        public U59NativeTargetHandlePort NativeTargets { get; }
        public INativeWorldLoadPort WorldLoads { get; }
        public IFreshHostNativeWorldLoadPort FreshHostWorldLoads { get; }
        internal U59WorldLoadOperationSlot WorldLoadOperations { get; }
        internal U59PreGenerationNativeTickFactsSource PreGenerationTicks
            => _preGenerationTicks;

        public static U59ProductionBoundary Create(
            HarmonyLib.Harmony harmony,
            U59ProductionBoundaryDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            return new U59ProductionBoundary(
                harmony,
                dependencies.Lifecycles,
                dependencies.LifecycleObservations,
                dependencies.WorldLoadCompletions,
                dependencies.NativeObservationCapture);
        }

        public U59ProductionBoundary(
            HarmonyLib.Harmony harmony,
            LifecycleRegistry lifecycles,
            INativeLifecycleObservationSink lifecycleObservations,
            INativeWorldLoadCompletionSink worldLoadCompletions,
            IHostNativeObservationCapturePort nativeObservationCapture)
        {
            _harmony = harmony ?? throw new ArgumentNullException(nameof(harmony));
            _nativeObservationCapture = nativeObservationCapture
                ?? throw new ArgumentNullException(nameof(nativeObservationCapture));
            NativeTargets = new U59NativeTargetHandlePort();
            var operations = new U59WorldLoadOperationSlot(NativeTargets);
            WorldLoads = operations;
            FreshHostWorldLoads = operations;
            WorldLoadOperations = operations;
            _preGenerationTicks = new U59PreGenerationNativeTickFactsSource();
            _worldLifecycle = new U59WorldLifecycleAdapter(
                operations,
                worldLoadCompletions
                    ?? throw new ArgumentNullException(nameof(worldLoadCompletions)),
                _preGenerationTicks);
            _entityLifecycle = new U59LifecyclePatchAdapter(
                lifecycles ?? throw new ArgumentNullException(nameof(lifecycles)),
                NativeTargets,
                lifecycleObservations
                    ?? throw new ArgumentNullException(nameof(lifecycleObservations)));
        }

        public void BindNativeObservationIngress(
            HarmonySyncBridge bridge,
            WorldHarmonyIngressBindings ingressBindings,
            IProductionNativeIncubationIngressPolicy incubationPolicy,
            IProductionNativeSpawnIngressPolicy nativeSpawnPolicy)
        {
            if (_installed)
                throw new InvalidOperationException(
                    "U59 production boundary is already installed.");
            if (_nativeObservationIngress != null)
                throw new InvalidOperationException(
                    "U59 native observation ingress is already bound.");
            if (_proposalBridge != null && !ReferenceEquals(_proposalBridge, bridge))
                throw new InvalidOperationException(
                    "U59 native observation and proposal ingress require one bridge.");
            U59HarmonyTargetCatalog catalog = Prepare();
            _nativeObservationIngress = new U59NativeObservationIngressBindings(
                _nativeObservationCapture,
                bridge,
                ingressBindings,
                incubationPolicy,
                nativeSpawnPolicy,
                catalog.Describe(
                    "substance.spawn-resource",
                    "discarded-result-capture.v1"));
        }

        public void BindProposalIngress(
            HarmonySyncBridge bridge,
            ToolHarmonyIngressBindings toolIngress,
            WorldHarmonyIngressBindings worldIngress,
            SocialHarmonyIngressBindings socialIngress)
        {
            if (_installed)
                throw new InvalidOperationException(
                    "U59 production boundary is already installed.");
            if (_proposalBridge != null)
                throw new InvalidOperationException(
                    "U59 proposal ingress is already bound.");
            if (_nativeObservationIngress != null
                && !ReferenceEquals(_nativeObservationIngress.Bridge, bridge))
            {
                throw new InvalidOperationException(
                    "U59 proposal and native observation ingress require one bridge.");
            }
            _proposalBridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _toolIngress = toolIngress ?? throw new ArgumentNullException(nameof(toolIngress));
            _worldIngress = worldIngress ?? throw new ArgumentNullException(nameof(worldIngress));
            _socialIngress = socialIngress ?? throw new ArgumentNullException(nameof(socialIngress));
        }

        public U59HarmonyTargetCatalog Prepare()
        {
            if (_installed)
                throw new InvalidOperationException(
                    "U59 production boundary is already installed.");
            if (_catalog == null)
            {
                _catalog = U59HarmonyTargetCatalog.Create();
                _preGenerationTicks.BindNativeTimingAbi(
                    _catalog.Fingerprint("game.sim-every-tick"),
                    _catalog.Fingerprint("game.update"));
            }
            return _catalog;
        }

        public void Install(
            U59SimulationLoopAdapter simulation,
            U59NativeLayoutProducerIngress nativeLayoutIngress)
        {
            if (simulation == null)
                throw new ArgumentNullException(nameof(simulation));
            if (nativeLayoutIngress == null)
                throw new ArgumentNullException(nameof(nativeLayoutIngress));
            if (_installed)
                throw new InvalidOperationException(
                    "U59 production boundary is already installed.");
            if (_nativeObservationIngress == null)
                throw new InvalidOperationException(
                    "U59 native observation ingress was not bound.");
            if (_proposalBridge == null)
                throw new InvalidOperationException(
                    "U59 proposal ingress was not bound.");
            Prepare();
            _harmonyBootstrap.InstallPrepared(
                _harmony,
                _catalog,
                simulation,
                _preGenerationTicks,
                _worldLifecycle,
                _entityLifecycle,
                _nativeObservationIngress,
                nativeLayoutIngress,
                _toolIngress,
                _worldIngress,
                _socialIngress);
            _installed = true;
        }

        public void Teardown()
        {
            try
            {
                if (_installed)
                    _harmonyBootstrap.Teardown(_harmony);
            }
            finally
            {
                _preGenerationTicks.Terminate();
                _installed = false;
            }
        }
    }
}
