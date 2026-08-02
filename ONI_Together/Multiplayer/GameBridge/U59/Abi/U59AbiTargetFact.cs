using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.U59.Abi
{
    public sealed class U59AbiTargetFact
    {
        private readonly string[] _parameterNames;
        private readonly string[] _parameterTypeIdentities;

        public string TargetId { get; }
        public U59AbiTargetInventory Inventory { get; }
        public U59AssemblyRole DeclaringAssemblyRole { get; }
        public U59MethodMemberKind MemberKind { get; }
        public bool IsStatic { get; }
        public MethodInfo Method { get; }

        /// <summary>
        /// Why this target cannot carry a Harmony patch, or <c>null</c> when it can.
        ///
        /// Reflection resolves abstract declarations, interface declarations and
        /// native/internal-call methods just as happily as ordinary ones, so an
        /// exact-resolve count says nothing about patchability. Harmony needs IL to
        /// rewrite; patching a body-less method throws
        /// <c>BadImageFormatException: Method has no body</c> at install time, which
        /// is only observable inside a running game. Capturing it here keeps the
        /// failure offline and names the exact target.
        /// </summary>
        public string UnpatchableReason { get; }
        public bool IsPatchable => UnpatchableReason == null;

        public IReadOnlyList<string> ParameterNames
            => Array.AsReadOnly(_parameterNames);
        public IReadOnlyList<string> ParameterTypeIdentities
            => Array.AsReadOnly(_parameterTypeIdentities);
        public string Fingerprint { get; }

        internal U59AbiTargetFact(
            KeyValuePair<string, MethodInfo> resolvedTarget,
            U59AbiTargetInventory inventory,
            U59AssemblyIdentity assemblyIdentity)
        {
            string targetId = resolvedTarget.Key;
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Target id is required.", nameof(targetId));
            TargetId = targetId;
            Inventory = inventory;
            Method = resolvedTarget.Value
                ?? throw new ArgumentNullException(nameof(resolvedTarget));
            if (assemblyIdentity == null)
                throw new ArgumentNullException(nameof(assemblyIdentity));
            DeclaringAssemblyRole = assemblyIdentity.Role;
            MemberKind = ResolveMemberKind(Method);
            IsStatic = Method.IsStatic;
            UnpatchableReason = ResolveUnpatchableReason(Method);
            ParameterInfo[] parameters = Method.GetParameters();
            _parameterNames = parameters.Select(parameter => parameter.Name).ToArray();
            _parameterTypeIdentities = parameters
                .Select(parameter => TypeIdentity(parameter.ParameterType))
                .ToArray();
            Fingerprint = "u59-abi-target-v1:"
                + U59AbiFingerprint.Compute("u59-abi-target-v1", new[]
                {
                    assemblyIdentity.CanonicalIdentity(),
                    CanonicalMethod()
                });
        }

        private static string ResolveUnpatchableReason(MethodInfo method)
        {
            if (method.IsAbstract)
                return "abstract";
            if (method.DeclaringType != null && method.DeclaringType.IsInterface)
                return "interface-declaration";
            const MethodImplAttributes Bodyless =
                MethodImplAttributes.InternalCall
                | MethodImplAttributes.Native
                | MethodImplAttributes.Runtime;
            if ((method.GetMethodImplementationFlags() & Bodyless) != 0)
                return "native-or-internal-call";
            if (method.ContainsGenericParameters)
                return "open-generic";
            // Mono shares one native code body across every reference-type
            // instantiation of a generic type. Patching a "closed" instantiation
            // therefore rewrites the shared body for all of them, and the wrapper
            // MonoMod emits declares `this` as the instantiation we named, so any
            // other instantiation reaching it throws InvalidCastException before the
            // patch can filter. Observed for real on
            // StateMachine`4.GenericInstance<IncubationMonitor,...>.GoTo, which was
            // entered by SaveGame's state machine during OnPrefabInit.
            if (method.DeclaringType is { IsGenericType: true })
                return "generic-declaring-type-shares-native-code";
            try
            {
                if (method.GetMethodBody() == null)
                    return "no-il-body";
            }
            catch (Exception error)
            {
                return "il-body-unavailable:" + error.GetType().Name;
            }
            return null;
        }

        internal string CanonicalManifestEntry()
            => TargetId + "|" + ((int)Inventory).ToString(
                    System.Globalization.CultureInfo.InvariantCulture)
                + "|" + Fingerprint;

        private string CanonicalMethod()
            => TargetId
                + "|" + Method.DeclaringType.FullName
                + "|" + Method.Name
                + "|" + ((int)MemberKind).ToString(
                    System.Globalization.CultureInfo.InvariantCulture)
                + "|" + (IsStatic ? "static" : "instance")
                + "|" + TypeIdentity(Method.ReturnType)
                + "|" + string.Join(",", _parameterNames.Zip(
                    _parameterTypeIdentities,
                    (name, type) => name + ":" + type));

        private static U59MethodMemberKind ResolveMemberKind(MethodInfo method)
        {
            if (!method.IsSpecialName)
                return U59MethodMemberKind.Method;
            if (method.Name.StartsWith("get_", StringComparison.Ordinal))
                return U59MethodMemberKind.PropertyGetter;
            if (method.Name.StartsWith("set_", StringComparison.Ordinal))
                return U59MethodMemberKind.PropertySetter;
            return U59MethodMemberKind.Method;
        }

        private static string TypeIdentity(Type type)
            => type.Assembly.GetName().FullName + ":" + type.FullName;
    }
}
