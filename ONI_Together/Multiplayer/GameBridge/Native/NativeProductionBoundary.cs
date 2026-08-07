using System;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeProductionBoundaryDependencies
    {
        public LifecycleRegistry Lifecycles { get; }
        public INativeLifecycleObservationSink LifecycleObservations { get; }
        public INativeWorldLoadCompletionSink WorldLoadCompletions { get; }
        public IHostNativeObservationCapturePort NativeObservationCapture { get; }

        public NativeProductionBoundaryDependencies(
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

    public sealed class NativeProductionBoundary
    {
        private readonly HarmonyLib.Harmony _harmony;
        private readonly NativeWorldLifecycleAdapter _worldLifecycle;
        private readonly NativeLifecyclePatchAdapter _entityLifecycle;
        private readonly NativePreGenerationNativeTickFactsSource _preGenerationTicks;
        private readonly IHostNativeObservationCapturePort _nativeObservationCapture;
        private readonly NativeHarmonyBootstrap _harmonyBootstrap = new();
        private NativeHarmonyTargetCatalog _catalog;
        private NativeObservationIngressBindings _nativeObservationIngress;
        private HarmonySyncBridge _proposalBridge;
        private ToolHarmonyIngressBindings _toolIngress;
        private WorldHarmonyIngressBindings _worldIngress;
        private SocialHarmonyIngressBindings _socialIngress;
        private bool _installed;

        public NativeTargetHandlePort NativeTargets { get; }
        public INativeWorldLoadPort WorldLoads { get; }
        public IOriginalWorldLoadPort OriginalWorldLoads { get; }
        public IFreshHostNativeWorldLoadPort FreshHostWorldLoads { get; }
        internal NativeWorldLoadOperationSlot WorldLoadOperations { get; }
        internal NativePreGenerationNativeTickFactsSource PreGenerationTicks
            => _preGenerationTicks;

        public static NativeProductionBoundary Create(
            HarmonyLib.Harmony harmony,
            NativeProductionBoundaryDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            return new NativeProductionBoundary(
                harmony,
                dependencies.Lifecycles,
                dependencies.LifecycleObservations,
                dependencies.WorldLoadCompletions,
                dependencies.NativeObservationCapture);
        }

        public NativeProductionBoundary(
            HarmonyLib.Harmony harmony,
            LifecycleRegistry lifecycles,
            INativeLifecycleObservationSink lifecycleObservations,
            INativeWorldLoadCompletionSink worldLoadCompletions,
            IHostNativeObservationCapturePort nativeObservationCapture)
        {
            _harmony = harmony ?? throw new ArgumentNullException(nameof(harmony));
            _nativeObservationCapture = nativeObservationCapture
                ?? throw new ArgumentNullException(nameof(nativeObservationCapture));
            NativeTargets = new NativeTargetHandlePort();
            var operations = new NativeWorldLoadOperationSlot(NativeTargets);
            WorldLoads = operations;
            OriginalWorldLoads = new NativeOriginalWorldLoadPort();
            FreshHostWorldLoads = operations;
            WorldLoadOperations = operations;
            _preGenerationTicks = new NativePreGenerationNativeTickFactsSource();
            _worldLifecycle = new NativeWorldLifecycleAdapter(
                operations,
                worldLoadCompletions
                    ?? throw new ArgumentNullException(nameof(worldLoadCompletions)),
                _preGenerationTicks);
            _entityLifecycle = new NativeLifecyclePatchAdapter(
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
                    "Native production boundary is already installed.");
            if (_nativeObservationIngress != null)
                throw new InvalidOperationException(
                    "native observation ingress is already bound.");
            if (_proposalBridge != null && !ReferenceEquals(_proposalBridge, bridge))
                throw new InvalidOperationException(
                    "native observation and proposal ingress require one bridge.");
            NativeHarmonyTargetCatalog catalog = Prepare();
            _nativeObservationIngress = new NativeObservationIngressBindings(
                _nativeObservationCapture,
                bridge,
                ingressBindings,
                incubationPolicy,
                nativeSpawnPolicy,
                catalog.Describe(
                    "substance.spawn-resource",
                    "discarded-result-capture.v1"));
        }

        internal void BindPreGenerationCompletedPlan(
            Action<CanonicalNativeStepPlan> completedPlanSink)
            => _preGenerationTicks.BindCompletedPlanSink(completedPlanSink);

        public void BindProposalIngress(
            HarmonySyncBridge bridge,
            ToolHarmonyIngressBindings toolIngress,
            WorldHarmonyIngressBindings worldIngress,
            SocialHarmonyIngressBindings socialIngress)
        {
            if (_installed)
                throw new InvalidOperationException(
                    "Native production boundary is already installed.");
            if (_proposalBridge != null)
                throw new InvalidOperationException(
                    "Native proposal ingress is already bound.");
            if (_nativeObservationIngress != null
                && !ReferenceEquals(_nativeObservationIngress.Bridge, bridge))
            {
                throw new InvalidOperationException(
                    "Native proposal and native observation ingress require one bridge.");
            }
            _proposalBridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _toolIngress = toolIngress ?? throw new ArgumentNullException(nameof(toolIngress));
            _worldIngress = worldIngress ?? throw new ArgumentNullException(nameof(worldIngress));
            _socialIngress = socialIngress ?? throw new ArgumentNullException(nameof(socialIngress));
        }

        public NativeHarmonyTargetCatalog Prepare()
        {
            if (_installed)
                throw new InvalidOperationException(
                    "Native production boundary is already installed.");
            if (_catalog == null)
            {
                _catalog = NativeHarmonyTargetCatalog.Create();
                _preGenerationTicks.BindNativeTimingAbi(
                    _catalog.Fingerprint("game.sim-every-tick"),
                    _catalog.Fingerprint("game.update"));
            }
            return _catalog;
        }

        public void Install(NativeSimulationLoopAdapter simulation)
        {
            if (simulation == null)
                throw new ArgumentNullException(nameof(simulation));
            if (_installed)
                throw new InvalidOperationException(
                    "Native production boundary is already installed.");
            if (_nativeObservationIngress == null)
                throw new InvalidOperationException(
                    "native observation ingress was not bound.");
            if (_proposalBridge == null)
                throw new InvalidOperationException(
                    "Native proposal ingress was not bound.");
            Prepare();
            _harmonyBootstrap.InstallPrepared(
                _harmony,
                _catalog,
                simulation,
                _preGenerationTicks,
                _worldLifecycle,
                _entityLifecycle,
                _nativeObservationIngress,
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
