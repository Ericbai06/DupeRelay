using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.U59.Harmony
{
    public enum U59NativeProducerTargetAvailability
    {
        AvailableExactHarmonyCallback = 1
    }

    public sealed class U59NativeProducerTargetFact
    {
        public string TargetId { get; }
        public MethodInfo Target { get; }
        public U59NativeLayoutObservationKind ObservationKind { get; }
        public U59NativeProducerTargetAvailability Availability { get; }

        internal U59NativeProducerTargetFact(
            string targetId,
            MethodInfo target,
            U59NativeLayoutObservationKind observationKind)
        {
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException(
                    "U59 native producer target id is required.", nameof(targetId));
            TargetId = targetId;
            Target = target ?? throw new ArgumentNullException(nameof(target));
            ObservationKind = observationKind;
            Availability = U59NativeProducerTargetAvailability
                .AvailableExactHarmonyCallback;
        }
    }

    public sealed partial class U59HarmonyTargetCatalog
    {
        private readonly Dictionary<string, U59NativeProducerTargetFact>
            _nativeProducerTargets = new(StringComparer.Ordinal);

        public IReadOnlyList<U59NativeProducerTargetFact> NativeProducerTargets
            => Array.AsReadOnly(
                _nativeProducerTargets.Values
                    .OrderBy(fact => fact.TargetId, StringComparer.Ordinal)
                    .ToArray());

        public U59NativeProducerTargetFact GetNativeProducerTarget(
            string targetId)
        {
            if (!_nativeProducerTargets.TryGetValue(
                    targetId, out U59NativeProducerTargetFact fact))
                throw new InvalidOperationException(
                    $"U59 native producer target '{targetId}' is not registered.");
            return fact;
        }

        internal U59NativeLayoutProducerTargetCatalog
            CreateNativeLayoutProducerTargetCatalog()
        {
            var targets = new U59NativeLayoutProducerTargetCatalog();
            foreach (U59NativeProducerTargetFact fact in NativeProducerTargets)
                targets.RegisterClosedTarget(fact.Target, fact.ObservationKind);
            return targets;
        }

        partial void RegisterNativeProducerTargetFacts()
        {
            RegisterNativeProducerTarget(
                "producer.state-machine-updater.add-bucket",
                Get("producer.state-machine-updater.add-bucket"),
                U59NativeLayoutObservationKind.BucketRegistration);
        }

        private void RegisterNativeProducerTarget(
            string targetId,
            MethodInfo target,
            U59NativeLayoutObservationKind observationKind)
        {
            var fact = new U59NativeProducerTargetFact(
                targetId, target, observationKind);
            if (!_nativeProducerTargets.TryAdd(targetId, fact))
                throw new InvalidOperationException(
                    $"U59 native producer target '{targetId}' is already registered.");
        }

    }
}
