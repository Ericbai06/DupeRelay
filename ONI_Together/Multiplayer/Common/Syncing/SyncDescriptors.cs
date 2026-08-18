using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public enum ProposalReturnPolicy
    {
        Void = 1,
        ExplicitAdapter = 2
    }

    public abstract class SyncDescriptor
    {
        public string BindingKey { get; }
        public string BindingFingerprint { get; }
        public ImmutableDigest ContractFingerprint
            => StableFingerprint.FromOrderedValues(new[] { CanonicalIdentity });

        protected SyncDescriptor(string bindingKey, string bindingFingerprint)
        {
            BindingKey = SyncProtocolLimits.RequireStableIdentity(bindingKey, nameof(bindingKey));
            BindingFingerprint = SyncProtocolLimits.RequireStableIdentity(
                bindingFingerprint, nameof(bindingFingerprint));
        }

        internal abstract string CanonicalIdentity { get; }
    }

    public sealed class SyncCommandDescriptor : SyncDescriptor
    {
        public string HandlerId { get; }
        public string ExecutionSchemaId { get; }

        public SyncCommandDescriptor(
            string handlerId,
            string executionSchemaId,
            string bindingFingerprint)
            : base(BuildBindingKey(handlerId), bindingFingerprint)
        {
            HandlerId = RequireStableId(handlerId, nameof(handlerId));
            ExecutionSchemaId = RequireStableId(executionSchemaId, nameof(executionSchemaId));
        }

        internal override string CanonicalIdentity
            => "command|" + HandlerId + "|" + ExecutionSchemaId + "|" + BindingFingerprint;

        private static string BuildBindingKey(string handlerId)
            => "command::" + RequireStableId(handlerId, nameof(handlerId));

        private static string RequireStableId(string value, string parameterName)
            => SyncProtocolLimits.RequireStableIdentity(value, parameterName);
    }

    public sealed class SyncMethodDescriptor : SyncDescriptor
    {
        private readonly string[] _parameterTypeNames;

        public string DeclaringTypeName { get; }
        public string MethodName { get; }
        public string ReturnTypeName { get; }
        public ProposalReturnPolicy ReturnPolicy { get; }
        public string ProposalReturnAdapterId { get; }
        public IReadOnlyList<string> ParameterTypeNames => Array.AsReadOnly(_parameterTypeNames);

        public SyncMethodDescriptor(
            string declaringTypeName,
            string methodName,
            IEnumerable<string> parameterTypeNames,
            string returnTypeName,
            ProposalReturnPolicy returnPolicy,
            string proposalReturnAdapterId,
            string bindingFingerprint)
            : this(
                declaringTypeName,
                methodName,
                new StableNameList(parameterTypeNames, nameof(parameterTypeNames)),
                returnTypeName,
                returnPolicy,
                proposalReturnAdapterId,
                bindingFingerprint)
        {
        }

        private SyncMethodDescriptor(
            string declaringTypeName,
            string methodName,
            StableNameList parameters,
            string returnTypeName,
            ProposalReturnPolicy returnPolicy,
            string proposalReturnAdapterId,
            string bindingFingerprint)
            : base(BuildKey(declaringTypeName, methodName, parameters.Values), bindingFingerprint)
        {
            DeclaringTypeName = Require(declaringTypeName, nameof(declaringTypeName));
            MethodName = Require(methodName, nameof(methodName));
            ReturnTypeName = Require(returnTypeName, nameof(returnTypeName));
            if (!Enum.IsDefined(typeof(ProposalReturnPolicy), returnPolicy))
                throw new ArgumentOutOfRangeException(nameof(returnPolicy));
            bool hasReturnAdapter = !string.IsNullOrWhiteSpace(proposalReturnAdapterId);
            if ((returnPolicy == ProposalReturnPolicy.ExplicitAdapter) != hasReturnAdapter)
                throw new ArgumentException(
                    "An explicit return policy requires exactly one stable adapter id.",
                    nameof(proposalReturnAdapterId));
            ReturnPolicy = returnPolicy;
            ProposalReturnAdapterId = hasReturnAdapter
                ? Require(proposalReturnAdapterId, nameof(proposalReturnAdapterId))
                : string.Empty;
            _parameterTypeNames = (string[])parameters.Values.Clone();
        }

        internal override string CanonicalIdentity
            => "method|" + BindingKey + "|" + ReturnTypeName + "|"
                + ((int)ReturnPolicy).ToString(CultureInfo.InvariantCulture)
                + "|" + ProposalReturnAdapterId + "|" + BindingFingerprint;

        private static string BuildKey(
            string declaringTypeName,
            string methodName,
            IEnumerable<string> parameterTypeNames)
        {
            string[] parameters = CopyNames(parameterTypeNames, nameof(parameterTypeNames));
            return Require(declaringTypeName, nameof(declaringTypeName)) + "::"
                + Require(methodName, nameof(methodName)) + "(" + string.Join(",", parameters) + ")";
        }

        internal static string Require(string value, string parameterName)
        {
            return SyncProtocolLimits.RequireStableIdentity(value, parameterName);
        }

        internal static string[] CopyNames(IEnumerable<string> values, string parameterName)
        {
            if (values == null)
                throw new ArgumentNullException(parameterName);
            return values.Select(value => Require(value, parameterName)).ToArray();
        }

        private sealed class StableNameList
        {
            internal string[] Values { get; }

            internal StableNameList(IEnumerable<string> values, string parameterName)
            {
                Values = CopyNames(values, parameterName);
            }
        }
    }
}
