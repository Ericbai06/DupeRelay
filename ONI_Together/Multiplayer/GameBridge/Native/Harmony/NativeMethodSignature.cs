using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.GameBridge.Native.Abi;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal sealed class NativeMethodContract
    {
        internal Type DeclaringType { get; set; }
        internal string MethodName { get; set; }
        internal IEnumerable<Type> ParameterTypes { get; set; }
        internal Type ReturnType { get; set; }
        internal bool IsStatic { get; set; }
    }

    public sealed class NativeMethodSignature : IEquatable<NativeMethodSignature>
    {
        private readonly Type[] _parameterTypes;
        private readonly string[] _parameterNames;

        public Type DeclaringType { get; }
        public string MethodName { get; }
        public IReadOnlyList<Type> ParameterTypes => Array.AsReadOnly(_parameterTypes);
        public IReadOnlyList<string> ParameterNames => _parameterNames == null
            ? Array.Empty<string>()
            : Array.AsReadOnly(_parameterNames);
        public Type ReturnType { get; }
        public bool IsStatic { get; }
        public NativeMethodMemberKind MemberKind { get; }

        internal NativeMethodSignature(NativeMethodContract contract)
        {
            if (contract == null)
                throw new ArgumentNullException(nameof(contract));
            DeclaringType = contract.DeclaringType
                ?? throw new ArgumentException(
                    "Declaring type is required.", nameof(contract));
            if (string.IsNullOrWhiteSpace(contract.MethodName))
                throw new ArgumentException("Method name is required.", nameof(contract));
            _parameterTypes = contract.ParameterTypes?.ToArray()
                ?? throw new ArgumentException(
                    "Parameter types are required.", nameof(contract));
            if (_parameterTypes.Any(type => type == null))
                throw new ArgumentException(
                    "Parameter types cannot contain null.", nameof(contract));
            MethodName = contract.MethodName;
            ReturnType = contract.ReturnType
                ?? throw new ArgumentException("Return type is required.", nameof(contract));
            IsStatic = contract.IsStatic;
            MemberKind = NativeMethodMemberKind.Method;
        }

        public NativeMethodSignature WithParameterNames(params string[] parameterNames)
        {
            if (parameterNames == null)
                throw new ArgumentNullException(nameof(parameterNames));
            if (parameterNames.Length != _parameterTypes.Length
                || parameterNames.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException(
                    "Parameter names must cover the exact signature.",
                    nameof(parameterNames));
            return new NativeMethodSignature(
                this,
                MemberKind,
                parameterNames);
        }

        /// <summary>
        /// Declares this signature as a property getter, so an exact resolve
        /// accepts the compiler's `get_` accessor.
        /// </summary>
        /// <remarks>
        /// The mirror of <see cref="AsPropertySetter"/>, and needed for the
        /// same reason: <see cref="Matches"/> compares the member kind, and a
        /// getter is IsSpecialName, so a signature left as a plain method never
        /// matches one. Registered targets that are getters are otherwise
        /// unreachable through the catalog.
        /// </remarks>
        public NativeMethodSignature AsPropertyGetter()
        {
            if (!MethodName.StartsWith("get_", StringComparison.Ordinal)
                || ReturnType == typeof(void)
                || _parameterTypes.Length != 0)
                throw new InvalidOperationException(
                    "Only a nullary non-void get_ method can be declared as a "
                    + "property getter.");
            return new NativeMethodSignature(
                this,
                NativeMethodMemberKind.PropertyGetter,
                _parameterNames);
        }

        public NativeMethodSignature AsPropertySetter()
        {
            if (!MethodName.StartsWith("set_", StringComparison.Ordinal)
                || ReturnType != typeof(void))
                throw new InvalidOperationException(
                    "Only a void set_ method can be declared as a property setter.");
            return new NativeMethodSignature(
                this,
                NativeMethodMemberKind.PropertySetter,
                _parameterNames);
        }

        private NativeMethodSignature(
            NativeMethodSignature source,
            NativeMethodMemberKind memberKind,
            IEnumerable<string> parameterNames)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            DeclaringType = source.DeclaringType;
            MethodName = source.MethodName;
            _parameterTypes = source._parameterTypes.ToArray();
            ReturnType = source.ReturnType;
            IsStatic = source.IsStatic;
            MemberKind = memberKind;
            _parameterNames = parameterNames?.ToArray();
        }

        public bool Matches(MethodInfo method)
        {
            if (method == null || method.DeclaringType != DeclaringType
                || method.Name != MethodName || method.ReturnType != ReturnType
                || method.IsStatic != IsStatic || method.ContainsGenericParameters
                || ResolveMemberKind(method) != MemberKind)
                return false;
            ParameterInfo[] parameters = method.GetParameters();
            return parameters.Select(parameter => parameter.ParameterType)
                    .SequenceEqual(_parameterTypes)
                && (_parameterNames == null || parameters.Select(parameter => parameter.Name)
                    .SequenceEqual(_parameterNames));
        }

        public bool Equals(NativeMethodSignature other)
            => other != null && DeclaringType == other.DeclaringType
                && MethodName == other.MethodName && ReturnType == other.ReturnType
                && IsStatic == other.IsStatic && MemberKind == other.MemberKind
                && _parameterTypes.SequenceEqual(other._parameterTypes)
                && ParameterNames.SequenceEqual(other.ParameterNames);

        public override bool Equals(object obj) => Equals(obj as NativeMethodSignature);

        public override int GetHashCode()
        {
            int hash = HashCode.Combine(
                DeclaringType, MethodName, ReturnType, IsStatic, MemberKind);
            foreach (Type parameterType in _parameterTypes)
                hash = HashCode.Combine(hash, parameterType);
            foreach (string parameterName in ParameterNames)
                hash = HashCode.Combine(hash, parameterName);
            return hash;
        }

        public override string ToString()
            => $"{DeclaringType.FullName}.{MethodName}("
                + $"{string.Join(", ", _parameterTypes.Select(FormatParameter))})"
                + $" -> {ReturnType.FullName}";

        private string FormatParameter(Type type, int index)
            => (_parameterNames == null ? string.Empty : _parameterNames[index] + ":")
                + type.FullName;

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
    }
}
