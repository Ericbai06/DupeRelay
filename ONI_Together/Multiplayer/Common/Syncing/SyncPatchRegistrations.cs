using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public enum SyncPatchKind
    {
        Method = 1,
        Field = 2,
        Delegate = 3
    }

    public interface ISyncPatchRegistration
    {
        SyncPatchKind Kind { get; }
        SyncDescriptor Descriptor { get; }
        ImmutableDigest ContractFingerprint { get; }
        string CanonicalIdentity { get; }
    }

    public sealed class SyncMethodRoute
    {
        public ProposalRegistryId ProposalRegistryId { get; }
        public RegistryId ExecutionRegistrationId { get; }

        public SyncMethodRoute(
            ProposalRegistryId proposalRegistryId,
            RegistryId executionRegistrationId)
        {
            ProposalRegistryId = proposalRegistryId
                ?? throw new ArgumentNullException(nameof(proposalRegistryId));
            ExecutionRegistrationId = executionRegistrationId
                ?? throw new ArgumentNullException(nameof(executionRegistrationId));
            SyncProtocolLimits.RequireStableIdentity(
                ProposalRegistryId.Value, nameof(proposalRegistryId));
            SyncProtocolLimits.RequireStableIdentity(
                ExecutionRegistrationId.Value, nameof(executionRegistrationId));
        }

        internal string CanonicalIdentity
            => ProposalRegistryId.Value + "|" + ExecutionRegistrationId.Value;
    }

    public abstract class SyncMethodRegistrationMode
    {
        private SyncMethodRegistrationMode()
        {
        }

        internal abstract string CanonicalIdentity { get; }

        public sealed class ClientProposal : SyncMethodRegistrationMode
        {
            private readonly bool _requiresUniqueProposalRoutes;
            private readonly RegistryId[] _outputRegistryIds;
            private readonly SyncMethodRoute[] _routes;

            public IReadOnlyList<SyncMethodRoute> Routes
                => Array.AsReadOnly(_routes);
            public IReadOnlyList<RegistryId> OutputRegistryIds
                => Array.AsReadOnly(_outputRegistryIds);
            internal bool RequiresUniqueProposalRoutes => _requiresUniqueProposalRoutes;

            public ClientProposal(
                ProposalRegistryId proposalRegistryId,
                IEnumerable<RegistryId> outputRegistryIds)
            {
                if (proposalRegistryId == null)
                    throw new ArgumentNullException(nameof(proposalRegistryId));
                SyncProtocolLimits.RequireStableIdentity(
                    proposalRegistryId.Value, nameof(proposalRegistryId));
                _outputRegistryIds = CopyCanonicalOutputs(outputRegistryIds);
                _routes = _outputRegistryIds.Select(output => new SyncMethodRoute(
                    proposalRegistryId, output)).ToArray();
                _requiresUniqueProposalRoutes = false;
            }

            public ClientProposal(IEnumerable<SyncMethodRoute> routes)
            {
                _routes = CopyCanonicalRoutes(routes, true);
                _outputRegistryIds = CopyCanonicalOutputs(
                    _routes.Select(route => route.ExecutionRegistrationId));
                _requiresUniqueProposalRoutes = true;
            }

            internal override string CanonicalIdentity
                => "client-proposal|" + string.Join(",",
                    _routes.Select(route => route.CanonicalIdentity));

            private static SyncMethodRoute[] CopyCanonicalRoutes(
                IEnumerable<SyncMethodRoute> values,
                bool requireUniqueProposalRoutes)
            {
                if (values == null)
                    throw new ArgumentNullException(nameof(values));
                SyncMethodRoute[] routes = values.ToArray();
                if (routes.Length == 0 || Array.Exists(routes, route => route == null))
                    throw new ArgumentException(
                        "At least one non-null client proposal route is required.",
                        nameof(values));
                SyncMethodRoute[] ordered = routes
                    .OrderBy(route => route.ProposalRegistryId)
                    .ThenBy(route => route.ExecutionRegistrationId)
                    .ToArray();
                if (ordered.Select(route => route.CanonicalIdentity).Distinct(
                        StringComparer.Ordinal).Count() != ordered.Length)
                {
                    throw new ArgumentException(
                        "Client proposal routes must be unique.", nameof(values));
                }
                if (ordered.Select(route => route.ExecutionRegistrationId).Distinct().Count()
                    != ordered.Length)
                {
                    throw new ArgumentException(
                        "Client proposal execution routes must be unique.", nameof(values));
                }
                if (requireUniqueProposalRoutes
                    && ordered.Select(route => route.ProposalRegistryId).Distinct().Count()
                        != ordered.Length)
                {
                    throw new ArgumentException(
                        "Client proposal ids must be unique.", nameof(values));
                }
                return ordered;
            }

            private static RegistryId[] CopyCanonicalOutputs(IEnumerable<RegistryId> values)
            {
                if (values == null)
                    throw new ArgumentNullException(nameof(values));
                RegistryId[] source = values.ToArray();
                if (source.Length == 0 || Array.Exists(source, value => value == null))
                    throw new ArgumentException(
                        "At least one non-null output registry id is required.",
                        nameof(values));
                RegistryId[] outputs = source.OrderBy(value => value).ToArray();
                foreach (RegistryId output in outputs)
                    SyncProtocolLimits.RequireStableIdentity(output.Value, nameof(values));
                if (outputs.Distinct().Count() != outputs.Length)
                    throw new ArgumentException(
                        "Output registry ids must be unique.", nameof(values));
                return outputs;
            }
        }

        public sealed class HostNativeObservation : SyncMethodRegistrationMode
        {
            public RegistryId ExecutionRegistrationId { get; }

            public HostNativeObservation(RegistryId executionRegistrationId)
            {
                ExecutionRegistrationId = executionRegistrationId
                    ?? throw new ArgumentNullException(nameof(executionRegistrationId));
                SyncProtocolLimits.RequireStableIdentity(
                    ExecutionRegistrationId.Value, nameof(executionRegistrationId));
            }

            internal override string CanonicalIdentity
                => "host-native-observation|" + ExecutionRegistrationId.Value;
        }
    }

    public sealed class SyncMethodRegistration : ISyncPatchRegistration
    {
        public SyncPatchKind Kind => SyncPatchKind.Method;
        public SyncMethodDescriptor Descriptor { get; }
        SyncDescriptor ISyncPatchRegistration.Descriptor => Descriptor;
        public SyncMethodRegistrationMode Mode { get; }
        public ImmutableDigest ContractFingerprint { get; }
        public string CanonicalIdentity { get; }

        public SyncMethodRegistration(
            SyncMethodDescriptor descriptor,
            SyncMethodRegistrationMode mode)
        {
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            Mode = mode ?? throw new ArgumentNullException(nameof(mode));
            CanonicalIdentity = BuildCanonicalIdentity();
            ContractFingerprint = StableFingerprint.FromOrderedValues(new[] { CanonicalIdentity });
        }

        private string BuildCanonicalIdentity()
            => string.Join("|",
                ((int)Kind).ToString(CultureInfo.InvariantCulture),
                Descriptor.BindingKey,
                Descriptor.BindingFingerprint,
                Descriptor.ContractFingerprint.ToHex(),
                Mode.CanonicalIdentity);
    }

    public sealed class SyncFieldRegistration : ISyncPatchRegistration
    {
        public SyncPatchKind Kind => SyncPatchKind.Field;
        public SyncFieldDescriptor Descriptor { get; }
        SyncDescriptor ISyncPatchRegistration.Descriptor => Descriptor;
        public string ReadAdapterId { get; }
        public string ApplyAdapterId { get; }
        public ImmutableDigest ContractFingerprint { get; }
        public string CanonicalIdentity { get; }

        public SyncFieldRegistration(
            SyncFieldDescriptor descriptor,
            string readAdapterId,
            string applyAdapterId)
        {
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            ReadAdapterId = SyncProtocolLimits.RequireStableIdentity(
                readAdapterId, nameof(readAdapterId));
            ApplyAdapterId = SyncProtocolLimits.RequireStableIdentity(
                applyAdapterId, nameof(applyAdapterId));
            CanonicalIdentity = BuildCanonicalIdentity();
            ContractFingerprint = StableFingerprint.FromOrderedValues(new[] { CanonicalIdentity });
        }

        private string BuildCanonicalIdentity()
            => string.Join("|",
                ((int)Kind).ToString(CultureInfo.InvariantCulture),
                Descriptor.BindingKey,
                Descriptor.BindingFingerprint,
                Descriptor.ContractFingerprint.ToHex(),
                ReadAdapterId,
                ApplyAdapterId);
    }

    public sealed class SyncDelegateRegistration : ISyncPatchRegistration
    {
        public SyncPatchKind Kind => SyncPatchKind.Delegate;
        public SyncDelegateDescriptor Descriptor { get; }
        SyncDescriptor ISyncPatchRegistration.Descriptor => Descriptor;
        public string DelegateCodecId { get; }
        public ImmutableDigest ContractFingerprint { get; }
        public string CanonicalIdentity { get; }

        public SyncDelegateRegistration(
            SyncDelegateDescriptor descriptor,
            string delegateCodecId)
        {
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            DelegateCodecId = SyncProtocolLimits.RequireStableIdentity(
                delegateCodecId, nameof(delegateCodecId));
            CanonicalIdentity = BuildCanonicalIdentity();
            ContractFingerprint = StableFingerprint.FromOrderedValues(new[] { CanonicalIdentity });
        }

        private string BuildCanonicalIdentity()
            => string.Join("|",
                ((int)Kind).ToString(CultureInfo.InvariantCulture),
                Descriptor.BindingKey,
                Descriptor.BindingFingerprint,
                Descriptor.ContractFingerprint.ToHex(),
                DelegateCodecId);
    }
}
