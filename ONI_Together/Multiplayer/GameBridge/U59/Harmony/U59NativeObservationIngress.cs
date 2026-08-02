using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.U59.World;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.U59.Harmony
{
    internal sealed class U59NativeObservationIngressBindings
    {
        private const string IncubationStartTargetId = "world.incubation.go-to";
        private const string IncubationCompleteTargetId = "world.incubation.spawn-baby";

        public IHostNativeObservationCapturePort Capture { get; }
        public HarmonySyncBridge Bridge { get; }
        public IProductionNativeIncubationIngressPolicy IncubationPolicy { get; }
        public IProductionNativeSpawnIngressPolicy NativeSpawnPolicy { get; }
        public SyncMethodDescriptor NativeSpawn { get; }
        public HarmonyIngressBinding IncubationStart { get; }
        public HarmonyIngressBinding IncubationComplete { get; }

        public U59NativeObservationIngressBindings(
            IHostNativeObservationCapturePort capture,
            HarmonySyncBridge bridge,
            WorldHarmonyIngressBindings ingressBindings,
            IProductionNativeIncubationIngressPolicy incubationPolicy,
            IProductionNativeSpawnIngressPolicy nativeSpawnPolicy,
            SyncMethodDescriptor nativeSpawn)
        {
            Capture = capture ?? throw new ArgumentNullException(nameof(capture));
            Bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            IncubationPolicy = incubationPolicy
                ?? throw new ArgumentNullException(nameof(incubationPolicy));
            NativeSpawnPolicy = nativeSpawnPolicy
                ?? throw new ArgumentNullException(nameof(nativeSpawnPolicy));
            NativeSpawn = nativeSpawn ?? throw new ArgumentNullException(nameof(nativeSpawn));
            if (ingressBindings == null)
                throw new ArgumentNullException(nameof(ingressBindings));
            IncubationStart = RequireObservation(
                ingressBindings.Require(IncubationStartTargetId));
            IncubationComplete = RequireObservation(
                ingressBindings.Require(IncubationCompleteTargetId));
        }

        public HarmonyIngressBinding RequireIncubation(string targetId)
            => targetId switch
            {
                IncubationStartTargetId => IncubationStart,
                IncubationCompleteTargetId => IncubationComplete,
                _ => throw new InvalidOperationException(
                    "Unknown U59 native observation target '" + targetId + "'.")
            };

        private static HarmonyIngressBinding RequireObservation(
            HarmonyIngressBinding binding)
        {
            if (binding.Mode != HarmonyIngressMode.HostNativeObservation)
                throw new InvalidOperationException(
                    "U59 native observation binding has the wrong ingress mode.");
            return binding;
        }
    }

    internal static class U59NativeObservationIngress
    {
        private static U59NativeObservationIngressBindings _bindings;

        internal static void Install(U59NativeObservationIngressBindings bindings)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            if (_bindings != null)
                throw new InvalidOperationException(
                    "U59 native observation ingress is already installed.");
            _bindings = bindings;
        }

        internal static void Uninstall(U59NativeObservationIngressBindings bindings)
        {
            if (_bindings == null)
                return;
            if (!ReferenceEquals(_bindings, bindings))
                throw new InvalidOperationException(
                    "U59 native observation ingress does not match the installed boundary.");
            _bindings = null;
        }

        internal static SyncMethodDescriptor RequireNativeSpawnDescriptor()
            => RequireBindings().NativeSpawn;

        internal static SyncMethodDescriptor RequireIncubationDescriptor(
            string targetId)
            => RequireBindings().RequireIncubation(targetId).Descriptor;

        internal static ProductionNativeIncubationIngressDisposition
            ResolveIncubationDisposition()
            => RequireBindings().IncubationPolicy.Resolve();

        internal static bool TryResolveIncubationDisposition(
            out ProductionNativeIncubationIngressDisposition disposition)
        {
            U59NativeObservationIngressBindings bindings = _bindings;
            if (bindings == null)
            {
                disposition = default;
                return false;
            }
            disposition = bindings.IncubationPolicy.Resolve();
            return true;
        }

        internal static ProductionNativeSpawnIngressDisposition
            ResolveNativeSpawnDisposition()
            => RequireBindings().NativeSpawnPolicy.Resolve();

        internal static void Capture(HostNativeObservationCapture capture)
            => RequireBindings().Capture.Capture(
                capture ?? throw new ArgumentNullException(nameof(capture)));

        internal static bool EnterIncubation(
            HostNativeObservationCapture capture,
            string targetId)
        {
            if (capture == null) throw new ArgumentNullException(nameof(capture));
            U59NativeObservationIngressBindings bindings = RequireBindings();
            HarmonyCallDisposition disposition = bindings.Bridge.EnterHostNativeObservation(
                bindings.RequireIncubation(targetId),
                () =>
                {
                    bindings.Capture.Capture(capture);
                    return true;
                });
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        private static U59NativeObservationIngressBindings RequireBindings()
            => _bindings ?? throw new InvalidOperationException(
                "U59 native observation ingress was not configured.");
    }
}
