using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public enum U59NativeLayoutObservationKind
    {
        BucketRegistration = 1
    }

    public sealed class U59NativeLayoutTargetBinding
    {
        public MethodInfo Target { get; }
        public U59NativeLayoutObservationKind ObservationKind { get; }
        public string StableTargetKey { get; }

        internal U59NativeLayoutTargetBinding(
            MethodInfo target,
            U59NativeLayoutObservationKind observationKind)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
            ObservationKind = observationKind;
            StableTargetKey = BuildTargetKey(target, observationKind);
        }

        private static string BuildTargetKey(
            MethodInfo target,
            U59NativeLayoutObservationKind observationKind)
        {
            string module = target.Module.ModuleVersionId.ToString("D");
            string declaring = target.DeclaringType?.FullName
                ?? throw new InvalidOperationException(
                    "A native layout target must have a declaring type.");
            return string.Concat(
                observationKind.ToString(), ":", module, ":", declaring, ":",
                target.MetadataToken.ToString("x8"), ":", target.Name);
        }
    }

    public sealed class U59NativeLayoutProducerTargetCatalog
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, U59NativeLayoutTargetBinding> _targets =
            new Dictionary<string, U59NativeLayoutTargetBinding>(StringComparer.Ordinal);

        public IReadOnlyList<U59NativeLayoutTargetBinding> Targets
        {
            get
            {
                lock (_gate)
                {
                    return Array.AsReadOnly(
                        _targets.Values
                            .OrderBy(target => target.StableTargetKey, StringComparer.Ordinal)
                            .ToArray());
                }
            }
        }

        public U59NativeLayoutTargetBinding RegisterClosedTarget(
            MethodInfo target,
            U59NativeLayoutObservationKind observationKind)
        {
            RequireClosedTarget(target);
            var binding = new U59NativeLayoutTargetBinding(target, observationKind);
            lock (_gate)
            {
                if (_targets.ContainsKey(binding.StableTargetKey))
                    throw new InvalidOperationException(
                        "Duplicate U59 native layout target registration is terminal.");
                _targets.Add(binding.StableTargetKey, binding);
            }
            return binding;
        }

        public U59NativeLayoutTargetBinding RequireRegisteredTarget(
            MethodInfo target,
            U59NativeLayoutObservationKind observationKind)
        {
            RequireClosedTarget(target);
            string key = new U59NativeLayoutTargetBinding(target, observationKind).StableTargetKey;
            lock (_gate)
            {
                if (!_targets.TryGetValue(key, out U59NativeLayoutTargetBinding binding))
                    throw new InvalidOperationException(
                        "Unknown or unregistered U59 native layout producer target.");
                if (binding.ObservationKind != observationKind)
                    throw new InvalidOperationException(
                        "U59 native layout observation kind mismatch.");
                return binding;
            }
        }

        public U59NativeLayoutProducerContext CreateBucketContext(
            MethodInfo target,
            Type bucketType,
            string bucketName,
            int rate)
        {
            U59NativeLayoutTargetBinding binding = RequireRegisteredTarget(
                target, U59NativeLayoutObservationKind.BucketRegistration);
            return U59NativeLayoutProducerContext.CreateBucket(
                binding, bucketType, bucketName, rate);
        }

        private static void RequireClosedTarget(MethodInfo target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (target.ContainsGenericParameters
                || target.DeclaringType?.ContainsGenericParameters == true)
                throw new InvalidOperationException(
                    "U59 native layout production requires a closed MethodInfo target.");
            if (target.IsStatic == false && target.DeclaringType == null)
                throw new InvalidOperationException(
                    "U59 native layout target has no declaring type.");
        }
    }

    public sealed class U59NativeLayoutProducerContext
    {
        public U59NativeLayoutTargetBinding Target { get; }
        public U59NativeLayoutObservationKind ObservationKind => Target.ObservationKind;
        public string BucketType { get; }
        public string Name { get; }
        public int Rate { get; }
        public bool IsSimulationRate => Rate >= 3 && Rate <= 7;
        public bool IsRenderRate => Rate >= 0 && Rate <= 2;
        public string StableKey { get; }

        private U59NativeLayoutProducerContext(
            U59NativeLayoutTargetBinding target,
            Type updateType,
            string name,
            int rate)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
            BucketType = RequireTypeName(updateType, nameof(updateType));
            Name = RequireText(name, nameof(name));
            if (rate < 0 || rate > 7)
                throw new ArgumentOutOfRangeException(nameof(rate));
            Rate = rate;
            StableKey = BuildStableKey();
        }

        internal static U59NativeLayoutProducerContext CreateBucket(
            U59NativeLayoutTargetBinding target,
            Type bucketType,
            string bucketName,
            int rate)
            => new U59NativeLayoutProducerContext(
                RequireObservationKind(
                    target, U59NativeLayoutObservationKind.BucketRegistration),
                bucketType,
                bucketName,
                rate);

        private string BuildStableKey()
            => string.Join(
                "|",
                Target.StableTargetKey,
                ObservationKind,
                BucketType,
                Name,
                Rate.ToString(System.Globalization.CultureInfo.InvariantCulture));

        private static U59NativeLayoutTargetBinding RequireObservationKind(
            U59NativeLayoutTargetBinding target,
            U59NativeLayoutObservationKind expected)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (target.ObservationKind != expected)
                throw new ArgumentException("Native layout observation kind mismatch.", nameof(target));
            return target;
        }

        private static string RequireTypeName(Type value, string parameterName)
        {
            if (value == null) throw new ArgumentNullException(parameterName);
            return value.FullName
                ?? throw new ArgumentException(
                    "Native layout producer type must have a stable FullName.",
                    parameterName);
        }

        private static string RequireText(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 512)
                throw new ArgumentException(
                    "Native layout producer identity text is required.", parameterName);
            return value;
        }
    }
}
