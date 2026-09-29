using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed class NativeHarmonyIngressValidator
    {
        private sealed class ProposalPrefixRecord
        {
            internal MethodBase Target { get; }
            internal MethodInfo Prefix { get; }

            internal ProposalPrefixRecord(MethodBase target, MethodInfo prefix)
            {
                Target = target ?? throw new ArgumentNullException(nameof(target));
                Prefix = prefix ?? throw new ArgumentNullException(nameof(prefix));
            }
        }

        private static readonly object ProposalPrefixLock = new();
        private static readonly Dictionary<string, List<ProposalPrefixRecord>>
            ProposalPrefixRecords = new(StringComparer.Ordinal);
        private readonly NativeHarmonyTargetCatalog _catalog;

        public NativeHarmonyIngressValidator(NativeHarmonyTargetCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public RegistrationValidationResult Validate(
            string targetId,
            SyncMethodDescriptor descriptor)
        {
            if (string.IsNullOrWhiteSpace(targetId))
                return RegistrationValidationResult.Invalid(
                    "Native Harmony target id is required.");
            if (descriptor == null)
                return RegistrationValidationResult.Invalid(
                    "Harmony ingress descriptor is required.");
            try
            {
                _catalog.RequireIngressTarget(targetId);
            }
            catch (InvalidOperationException error)
            {
                return RegistrationValidationResult.Invalid(error.Message);
            }
            MethodInfo method;
            try
            {
                method = _catalog.Get(targetId);
            }
            catch (InvalidOperationException error)
            {
                return RegistrationValidationResult.Invalid(error.Message);
            }
            string[] actualParameters = method.GetParameters()
                .Select(parameter => parameter.ParameterType.FullName)
                .ToArray();
            if (method.DeclaringType?.FullName != descriptor.DeclaringTypeName
                || method.Name != descriptor.MethodName
                || method.ReturnType.FullName != descriptor.ReturnTypeName
                || !actualParameters.SequenceEqual(descriptor.ParameterTypeNames))
                return RegistrationValidationResult.Invalid(
                    $"Resolved Native target '{targetId}' does not match its ingress descriptor.");
            if (!string.Equals(
                    descriptor.BindingFingerprint,
                    _catalog.Fingerprint(targetId),
                    StringComparison.Ordinal))
                return RegistrationValidationResult.Invalid(
                    $"Resolved Native target '{targetId}' has a different binding fingerprint.");
            if (method.ReturnType == typeof(void))
            {
                if (descriptor.ReturnPolicy != ProposalReturnPolicy.Void)
                    return RegistrationValidationResult.Invalid(
                        $"Void Native ingress '{targetId}' requires the void return policy.");
            }
            else if (descriptor.ReturnPolicy != ProposalReturnPolicy.ExplicitAdapter)
            {
                return RegistrationValidationResult.Invalid(
                    $"Non-void Native ingress '{targetId}' requires an explicit return adapter.");
            }
            return RegistrationValidationResult.Valid;
        }

        internal static void BeginProposalPrefixInstallation(
            HarmonyLib.Harmony harmony)
        {
            if (harmony == null)
                throw new ArgumentNullException(nameof(harmony));
            lock (ProposalPrefixLock)
                ProposalPrefixRecords[harmony.Id] = new List<ProposalPrefixRecord>();
        }

        internal static void RecordProposalPrefix(
            HarmonyLib.Harmony harmony,
            MethodBase target,
            MethodInfo prefix)
        {
            if (harmony == null)
                throw new ArgumentNullException(nameof(harmony));
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (prefix == null)
                throw new ArgumentNullException(nameof(prefix));
            if (!IsProposalPrefix(prefix))
                return;
            lock (ProposalPrefixLock)
            {
                if (!ProposalPrefixRecords.TryGetValue(
                        harmony.Id,
                        out List<ProposalPrefixRecord> records))
                    throw new InvalidOperationException(
                        "Native proposal prefix installation was not started.");
                records.Add(new ProposalPrefixRecord(target, prefix));
            }
        }

        internal static void ValidateInstalledProposalPrefixes(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog,
            IEnumerable<HarmonyIngressBinding> bindings)
        {
            if (harmony == null)
                throw new ArgumentNullException(nameof(harmony));
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            if (bindings == null)
                throw new ArgumentNullException(nameof(bindings));

            List<HarmonyIngressBinding> declared = bindings.ToList();
            if (declared.Any(binding => binding == null))
                throw new InvalidOperationException(
                    "Native proposal prefix validation received a null binding.");
            if (declared.Select(binding => binding.TargetId).Distinct(
                    StringComparer.Ordinal).Count() != declared.Count)
                throw new InvalidOperationException(
                    "Native proposal prefix validation received duplicate bindings.");

            List<ProposalPrefixRecord> expected = ReadProposalPrefixRecords(harmony);
            List<ProposalPrefixRecord> actual = ReadInstalledProposalPrefixes(harmony);
            RequireSamePrefixSet(expected, actual, "installation calls", "Harmony patches");

            var declaredTargets = declared.ToDictionary(
                binding => catalog.Get(binding.TargetId),
                binding => binding,
                EqualityComparer<MethodBase>.Default);
            foreach (HarmonyIngressBinding binding in declared)
            {
                MethodInfo target = catalog.Get(binding.TargetId);
                ProposalPrefixRecord installed = RequireOne(
                    actual,
                    target,
                    binding.TargetId);
                if (!IsExpectedIngressType(binding.TargetId, installed.Prefix))
                    throw new InvalidOperationException(
                        "Native proposal prefix owner type does not match target '"
                        + binding.TargetId + "'.");
            }
            foreach (ProposalPrefixRecord record in actual)
            {
                if (!declaredTargets.ContainsKey(record.Target))
                    throw new InvalidOperationException(
                        "Native proposal prefix is installed on an unbound target: "
                        + record.Target.FullDescription());
                Patches patches = HarmonyLib.Harmony.GetPatchInfo(record.Target);
                if (patches == null || !patches.Prefixes.Any(prefix =>
                        prefix.owner == harmony.Id
                        && prefix.PatchMethod == record.Prefix))
                    throw new InvalidOperationException(
                        "Native proposal prefix disappeared from Harmony: "
                        + record.Prefix.FullDescription());
            }
        }

        private static List<ProposalPrefixRecord> ReadProposalPrefixRecords(
            HarmonyLib.Harmony harmony)
        {
            lock (ProposalPrefixLock)
            {
                if (!ProposalPrefixRecords.TryGetValue(
                        harmony.Id,
                        out List<ProposalPrefixRecord> records))
                    throw new InvalidOperationException(
                        "Native proposal prefix installation was not started.");
                return records.ToList();
            }
        }

        private static List<ProposalPrefixRecord> ReadInstalledProposalPrefixes(
            HarmonyLib.Harmony harmony)
        {
            var records = new List<ProposalPrefixRecord>();
            foreach (MethodBase target in HarmonyLib.Harmony.GetAllPatchedMethods())
            {
                Patches patches = HarmonyLib.Harmony.GetPatchInfo(target);
                if (patches == null)
                    continue;
                foreach (Patch prefix in patches.Prefixes.Where(prefix =>
                    prefix.owner == harmony.Id && IsProposalPrefix(prefix.PatchMethod)))
                    records.Add(new ProposalPrefixRecord(target, prefix.PatchMethod));
            }
            return records;
        }

        private static void RequireSamePrefixSet(
            IEnumerable<ProposalPrefixRecord> expected,
            IEnumerable<ProposalPrefixRecord> actual,
            string expectedName,
            string actualName)
        {
            var expectedSet = expected.Select(Describe).ToHashSet(StringComparer.Ordinal);
            var actualSet = actual.Select(Describe).ToHashSet(StringComparer.Ordinal);
            string[] missing = expectedSet.Except(actualSet).OrderBy(
                value => value, StringComparer.Ordinal).ToArray();
            string[] extra = actualSet.Except(expectedSet).OrderBy(
                value => value, StringComparer.Ordinal).ToArray();
            if (missing.Length != 0 || extra.Length != 0)
                throw new InvalidOperationException(
                    "Native proposal prefix set differs between " + expectedName
                    + " and " + actualName + "; missing ["
                    + string.Join(", ", missing) + "]; extra ["
                    + string.Join(", ", extra) + "].");
        }

        private static ProposalPrefixRecord RequireOne(
            IEnumerable<ProposalPrefixRecord> records,
            MethodBase target,
            string targetId)
        {
            ProposalPrefixRecord[] matches = records.Where(record =>
                record.Target.Equals(target)).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException(
                    "Native proposal target '" + targetId
                    + "' has " + matches.Length
                    + " current proposal Prefixes; expected exactly one.");
            return matches[0];
        }

        private static bool IsProposalPrefix(MethodInfo prefix)
            => prefix?.DeclaringType == typeof(NativeToolProposalIngress)
                || prefix?.DeclaringType == typeof(NativeSocialProposalIngress)
                || prefix?.DeclaringType == typeof(NativeWorldSpeedProposalIngress);

        private static bool IsExpectedIngressType(
            string targetId,
            MethodInfo prefix)
        {
            bool social = targetId.StartsWith("social.", StringComparison.Ordinal);
            bool tool = targetId.StartsWith("tool.", StringComparison.Ordinal)
                || targetId.StartsWith("building.", StringComparison.Ordinal);
            bool worldSpeed = targetId == "world.speed.toggle-pause";
            return (social && prefix.DeclaringType == typeof(NativeSocialProposalIngress))
                || (tool && prefix.DeclaringType == typeof(NativeToolProposalIngress))
                || (worldSpeed && prefix.DeclaringType == typeof(NativeWorldSpeedProposalIngress));
        }

        private static string Describe(ProposalPrefixRecord record)
            => record.Target.Module.ModuleVersionId + ":"
                + record.Target.MetadataToken + ":"
                + record.Prefix.Module.ModuleVersionId + ":"
                + record.Prefix.MetadataToken;
    }
}
