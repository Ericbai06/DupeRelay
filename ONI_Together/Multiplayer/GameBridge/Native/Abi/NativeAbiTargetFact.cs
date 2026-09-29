using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.Native.Abi
{
    public sealed class NativeAbiTargetFact
    {
        private readonly string[] _parameterNames;
        private readonly string[] _parameterTypeIdentities;

        public string TargetId { get; }
        public NativeAbiTargetInventory Inventory { get; }
        public NativeAssemblyRole DeclaringAssemblyRole { get; }
        public NativeMethodMemberKind MemberKind { get; }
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

        internal NativeAbiTargetFact(
            KeyValuePair<string, MethodInfo> resolvedTarget,
            NativeAbiTargetInventory inventory,
            NativeAssemblyIdentity assemblyIdentity)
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
            Fingerprint = "native-abi-target-v1:"
                + NativeAbiFingerprint.Compute("native-abi-target-v1", new[]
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
            // instantiation of a generic type. Patching a "closed"instantiation
            // therefore rewrites the shared body for all of them, and the wrapper
            // MonoMod emits declares `this` as the instantiation we named, so any
            // other instantiation reaching it throws InvalidCastException before the
            // patch can filter. Observed for real on
            // StateMachine`4.GenericInstance<IncubationMonitor,...>.GoTo, which was
            // entered by SaveGame's state machine during OnPrefabInit.
            if (method.DeclaringType is { IsGenericType: true })
                return "generic-declaring-type-shares-native-code";
            // A generic *method* shares its code body the same way, and a
            // non-generic declaring type does not save it. This was tried:
            // SimAndRenderScheduler.Schedule<T> was patched for all five sim
            // interfaces via MakeGenericMethod, on the reasoning that `this` is
            // SimAndRenderScheduler in every instantiation so no wrapper could
            // declare a receiver another instantiation would fail to cast to.
            // The receiver was never the problem. Mono handed all five
            // instantiations to whichever body was patched, so the prefix ran
            // with its arguments bound at the wrong types: the live rig logged
            // "'ConversationManager SIM_200ms' updater 'Game' has no usable
            // KPrefabID.InstanceID" -- a bucket name and an updater that cannot
            // belong together, because UpdaterManager<T>.Add derives the name
            // from updater.GetType(). The cast then failed for real inside
            // KMonoBehaviour.Spawn at IL offset 0x0005d, the
            // SimAndRenderScheduler.instance.Add call:
            // "System.InvalidCastException: Specified cast is not valid".
            // Game.OnSpawn aborted, the world spawn never completed, and the
            // host sat in HostLoading emitting "[pre-generation] tick N ignored
            // in state Unarmed" forever. Refused here, offline, rather than
            // rediscovered on a two-machine rig.
            if (method.IsGenericMethod)
                return "generic-method-shares-native-code";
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

        private static NativeMethodMemberKind ResolveMemberKind(MethodInfo method)
        {
            if (!method.IsSpecialName)
                return NativeMethodMemberKind.Method;
            if (method.Name.StartsWith("get_", StringComparison.Ordinal))
                return NativeMethodMemberKind.PropertyGetter;
            if (method.Name.StartsWith("set_", StringComparison.Ordinal))
                return NativeMethodMemberKind.PropertySetter;
            return NativeMethodMemberKind.Method;
        }

        private static string TypeIdentity(Type type)
            => type.Assembly.GetName().FullName + ":" + type.FullName;
    }
}
