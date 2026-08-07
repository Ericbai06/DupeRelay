using System;
using System.Reflection;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    public sealed class NativeEventMaterializationPort : IIncubationNativePort
    {
        private readonly NativeTargetHandlePort _nativeTargets;
        private readonly IHarmonyExecutionPermitIssuer _permitIssuer;
        private readonly WorldHarmonyIngressBindings _ingress;
        private static readonly MethodInfo SpawnBabyMethod =
            typeof(IncubationMonitor).GetMethod(
                "SpawnBaby",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(IncubationMonitor.Instance) },
                null)
            ?? throw new MissingMethodException(
                typeof(IncubationMonitor).FullName,
                "SpawnBaby(IncubationMonitor.Instance)");

        public NativeEventMaterializationPort(
            EntityMaterializerRegistry materializers,
            NativeWorldModuleDependencies dependencies)
        {
            _ = materializers ?? throw new ArgumentNullException(nameof(materializers));
            if (dependencies == null) throw new ArgumentNullException(nameof(dependencies));
            _nativeTargets = dependencies.NativeTargets;
            _permitIssuer = dependencies.PermitIssuer;
            _ingress = dependencies.IngressBindings;
        }

        public void ApplyStart(
            IncubationTransitionCommit commit,
            ResolvedEntityTarget incubator)
        {
            if (commit == null || incubator == null)
                throw new ArgumentNullException(commit == null ? nameof(commit) : nameof(incubator));
            if (commit.Phase != IncubationTransitionCommit.TransitionPhase.Start)
                throw new InvalidOperationException(
                    "Only an incubation Start commit may enter the hatching state.");
            IncubationMonitor.Instance monitor = RequireMonitor(incubator);
            using IDisposable permit = _permitIssuer.PermitExecution(
                _ingress.Require("world.incubation.go-to"));
            monitor.GoTo(monitor.sm.hatching_pst);
        }

        public ExpectedBindingDescriptor MaterializeComplete(
            IncubationTransitionCommit commit,
            ResolvedEntityTarget incubator,
            INativeMaterializationObservation observation)
        {
            if (commit == null || incubator == null)
                throw new ArgumentNullException(commit == null ? nameof(commit) : nameof(incubator));
            if (observation == null)
                throw new ArgumentNullException(nameof(observation));
            if (commit.Phase != IncubationTransitionCommit.TransitionPhase.Complete)
                throw new InvalidOperationException(
                    "Only an incubation Complete commit may materialize a creature.");
            if (commit.Result.TemplateArguments.Length != 0)
                throw new InvalidOperationException(
                    "Native incubation template arguments require an explicit registered initializer.");
            IncubationMonitor.Instance monitor = RequireMonitor(incubator);
            using NativeTargetHandlePort.IncubationCreationScope creation =
                _nativeTargets.BeginIncubationCreation(commit.Result.Identity);
            using (IDisposable permit = _permitIssuer.PermitExecution(
                       _ingress.Require("world.incubation.spawn-baby")))
                SpawnBabyMethod.Invoke(null, new object[] { monitor });
            if (creation.Captured == null || creation.Captured.IsNullOrDestroyed())
                throw new InvalidOperationException(
                    "Native incubation produced no exact matching object.");
            observation.MarkObservableSideEffect();
            return creation.BindCaptured();
        }

        private IncubationMonitor.Instance RequireMonitor(ResolvedEntityTarget incubator)
        {
            GameObject source = _nativeTargets.Require(incubator);
            return source.GetSMI<IncubationMonitor.Instance>()
                ?? throw new InvalidOperationException(
                    "Native incubation target has no active IncubationMonitor instance.");
        }
    }
}
