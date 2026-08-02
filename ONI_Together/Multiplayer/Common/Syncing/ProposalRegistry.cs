using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public interface IProposalRegistration
    {
        ProposalRegistryId Id { get; }
        CommandScope Scope { get; }
        AuthorityPolicy AuthorityPolicy { get; }
        string ProposalContractIdentity { get; }
        string CodecId { get; }
        int ProposalSchemaVersion { get; }
        int MaximumProposalBytes { get; }
        ImmutableDigest ContractFingerprint { get; }
        IReadOnlyList<RegistryId> AllowedOutputRegistrations { get; }
        string CanonicalIdentity { get; }
        bool Decode(ImmutablePayload bytes, out ICommandProposal proposal, out string error);
    }

    public sealed class ProposalCodecBinding<TProposal>
        where TProposal : ICommandProposal
    {
        public string CodecId { get; }
        public int SchemaVersion { get; }
        public int MaximumProposalBytes { get; }
        public IProposalDecoder<TProposal> Decoder { get; }

        public ProposalCodecBinding(
            string codecId,
            int schemaVersion,
            int maximumProposalBytes,
            IProposalDecoder<TProposal> decoder)
        {
            CodecId = SyncProtocolLimits.RequireStableIdentity(codecId, nameof(codecId));
            SyncProtocolLimits.RequireCodecBounds(
                schemaVersion, maximumProposalBytes, nameof(maximumProposalBytes));
            SchemaVersion = schemaVersion;
            MaximumProposalBytes = maximumProposalBytes;
            Decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
        }
    }

    public sealed class ProposalRegistration<TProposal> : IProposalRegistration
        where TProposal : ICommandProposal
    {
        private readonly RegistryId[] _allowedOutputs;
        private readonly ProposalCodecBinding<TProposal> _codec;

        public ProposalRegistryId Id { get; }
        public CommandScope Scope { get; }
        public AuthorityPolicy AuthorityPolicy { get; }
        public string ProposalContractIdentity { get; }
        public string CodecId => _codec.CodecId;
        public int ProposalSchemaVersion => _codec.SchemaVersion;
        public int MaximumProposalBytes => _codec.MaximumProposalBytes;
        public IProposalDecoder<TProposal> Decoder => _codec.Decoder;
        public ImmutableDigest ContractFingerprint { get; }
        public IReadOnlyList<RegistryId> AllowedOutputRegistrations => Array.AsReadOnly(_allowedOutputs);

        public ProposalRegistration(
            ProposalRegistryId id,
            CommandScope scope,
            AuthorityPolicy authorityPolicy,
            ProposalCodecBinding<TProposal> codec,
            IEnumerable<RegistryId> allowedOutputRegistrations)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            SyncProtocolLimits.RequireStableIdentity(Id.Value, nameof(id));
            if (!Enum.IsDefined(typeof(CommandScope), scope))
                throw new ArgumentOutOfRangeException(nameof(scope));
            if (!Enum.IsDefined(typeof(AuthorityPolicy), authorityPolicy))
                throw new ArgumentOutOfRangeException(nameof(authorityPolicy));
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
            if (typeof(ICommandPayload).IsAssignableFrom(typeof(TProposal)))
                throw new ArgumentException(
                    "A proposal type cannot also implement ICommandPayload.", nameof(codec));
            if (allowedOutputRegistrations == null)
                throw new ArgumentNullException(nameof(allowedOutputRegistrations));
            _allowedOutputs = allowedOutputRegistrations.OrderBy(value => value).ToArray();
            if (_allowedOutputs.Length == 0 || Array.Exists(_allowedOutputs, value => value == null))
                throw new ArgumentException(
                    "At least one allowed output registration is required.",
                    nameof(allowedOutputRegistrations));
            if (_allowedOutputs.Distinct().Count() != _allowedOutputs.Length)
                throw new ArgumentException(
                    "Allowed output registrations must be unique.",
                    nameof(allowedOutputRegistrations));
            Scope = scope;
            AuthorityPolicy = authorityPolicy;
            ProposalContractIdentity = SyncProtocolLimits.RequireStableIdentity(
                typeof(TProposal).FullName ?? typeof(TProposal).Name,
                nameof(TProposal));
            ContractFingerprint = StableFingerprint.FromOrderedValues(
                new[] { CanonicalIdentity });
        }

        public bool Decode(ImmutablePayload bytes, out ICommandProposal proposal, out string error)
        {
            proposal = null;
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumProposalBytes)
            {
                error = "Proposal bytes are absent or oversized.";
                return false;
            }
            bool result = Decoder.TryDecode(bytes, out TProposal typed, out error);
            if (!result || typed == null)
            {
                proposal = null;
                if (result && string.IsNullOrWhiteSpace(error))
                    error = "Proposal decoder returned no value.";
                return false;
            }
            proposal = typed;
            return true;
        }

        public string CanonicalIdentity => string.Join("|",
            Id.Value,
            ((int)Scope).ToString(CultureInfo.InvariantCulture),
            ((int)AuthorityPolicy).ToString(CultureInfo.InvariantCulture),
            ProposalContractIdentity,
            CodecId,
            ProposalSchemaVersion.ToString(CultureInfo.InvariantCulture),
            MaximumProposalBytes.ToString(CultureInfo.InvariantCulture),
            string.Join(",", _allowedOutputs.Select(value => value.Value)));
    }

    public sealed class ProposalRegistryBuilder
    {
        private readonly Dictionary<ProposalRegistryId, IProposalRegistration> _registrations = new();
        private readonly HashSet<ImmutableDigest> _contractFingerprints = new();
        private readonly object _gate = new();
        private bool _frozen;

        public ProposalRegistryBuilder Add(IProposalRegistration registration)
        {
            lock (_gate)
            {
                RequireMutable();
                ValidateBasicRegistration(registration);
                if (_registrations.ContainsKey(registration.Id))
                    throw new InvalidOperationException(
                        "Duplicate proposal registration: " + registration.Id);
                if (_contractFingerprints.Contains(registration.ContractFingerprint))
                    throw new InvalidOperationException(
                        "Duplicate proposal contract fingerprint: " + registration.Id);
                _registrations.Add(registration.Id, registration);
                _contractFingerprints.Add(registration.ContractFingerprint);
                return this;
            }
        }

        public ProposalRegistry Freeze(SyncRegistry executionRegistry)
        {
            if (executionRegistry == null) throw new ArgumentNullException(nameof(executionRegistry));
            lock (_gate)
            {
                RequireMutable();
                if (_registrations.Count == 0)
                    throw new InvalidOperationException(
                        "At least one proposal registration is required.");
                IProposalRegistration[] registrations = _registrations.Values
                    .OrderBy(value => value.Id).ToArray();
                foreach (IProposalRegistration registration in registrations)
                {
                    ValidateRegistration(registration, executionRegistry);
                }
                var frozen = new ProposalRegistry(
                    registrations,
                    executionRegistry.Fingerprint);
                _frozen = true;
                return frozen;
            }
        }

        private void RequireMutable()
        {
            if (_frozen)
                throw new InvalidOperationException(
                    "Proposal registry builder was already frozen.");
        }

        private static void ValidateRegistration(
            IProposalRegistration registration,
            SyncRegistry executionRegistry)
        {
            ValidateBasicRegistration(registration);
            SyncProtocolLimits.RequireCodecBounds(
                registration.ProposalSchemaVersion,
                registration.MaximumProposalBytes,
                nameof(registration));
            foreach (RegistryId output in registration.AllowedOutputRegistrations)
            {
                if (!executionRegistry.TryGet(output, out ISyncRegistration outputRegistration))
                    throw new InvalidOperationException(
                        "Unknown allowed execution registration: " + output);
                if (outputRegistration.AuthorityPolicy != registration.AuthorityPolicy)
                    throw new InvalidOperationException(
                        "Proposal and execution authority policy must match: " + output);
            }
        }

        private static void ValidateBasicRegistration(IProposalRegistration registration)
        {
            if (registration == null)
                throw new ArgumentNullException(nameof(registration));
            if (registration.Id == null)
                throw new ArgumentException("Proposal registration id is required.", nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(registration.Id.Value, nameof(registration));
            if (!Enum.IsDefined(typeof(CommandScope), registration.Scope))
                throw new ArgumentException("Proposal scope is not defined.", nameof(registration));
            if (!Enum.IsDefined(typeof(AuthorityPolicy), registration.AuthorityPolicy))
                throw new ArgumentException("Proposal authority policy is not defined.", nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(
                registration.ProposalContractIdentity, nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(registration.CodecId, nameof(registration));
            if (registration.AllowedOutputRegistrations == null
                || registration.AllowedOutputRegistrations.Count == 0)
            {
                throw new ArgumentException(
                    "At least one allowed execution registration is required.",
                    nameof(registration));
            }
            RegistryId previous = null;
            HashSet<RegistryId> seen = new HashSet<RegistryId>();
            foreach (RegistryId output in registration.AllowedOutputRegistrations)
            {
                if (output == null)
                    throw new ArgumentException(
                        "Allowed execution registrations cannot contain null.",
                        nameof(registration));
                SyncProtocolLimits.RequireStableIdentity(output.Value, nameof(registration));
                if (!seen.Add(output))
                    throw new ArgumentException(
                        "Allowed execution registrations must be unique.",
                        nameof(registration));
                if (previous != null && previous.CompareTo(output) >= 0)
                    throw new ArgumentException(
                        "Allowed execution registrations must be sorted canonically.",
                        nameof(registration));
                previous = output;
            }
            SyncProtocolLimits.RequireCodecBounds(
                registration.ProposalSchemaVersion,
                registration.MaximumProposalBytes,
                nameof(registration));
            if (registration.ContractFingerprint == null)
                throw new ArgumentException(
                    "Proposal registration contract fingerprint is required.",
                    nameof(registration));
            if (string.IsNullOrWhiteSpace(registration.CanonicalIdentity))
                throw new ArgumentException(
                    "Proposal registration canonical identity is required.",
                    nameof(registration));
            ImmutableDigest expected = StableFingerprint.FromOrderedValues(
                new[] { registration.CanonicalIdentity });
            if (!expected.Equals(registration.ContractFingerprint))
                throw new ArgumentException(
                    "Proposal registration fingerprint does not match its canonical identity.",
                    nameof(registration));
        }
    }

    public sealed class ProposalRegistry
    {
        private readonly Dictionary<ProposalRegistryId, IProposalRegistration> _byId;
        private readonly IProposalRegistration[] _registrations;
        public IReadOnlyList<IProposalRegistration> Registrations => Array.AsReadOnly(_registrations);
        public ProposalRegistryFingerprint Fingerprint { get; }
        public SyncRegistryFingerprint ExecutionRegistryFingerprint { get; }

        internal ProposalRegistry(
            IEnumerable<IProposalRegistration> registrations,
            SyncRegistryFingerprint executionRegistryFingerprint)
        {
            if (registrations == null)
                throw new ArgumentNullException(nameof(registrations));
            _registrations = registrations
                .OrderBy(value => value.Id)
                .ToArray();
            if (_registrations.Length == 0)
                throw new ArgumentException(
                    "At least one proposal registration is required.", nameof(registrations));
            _byId = _registrations.ToDictionary(value => value.Id);
            ExecutionRegistryFingerprint = executionRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(executionRegistryFingerprint));
            Fingerprint = new ProposalRegistryFingerprint(StableFingerprint.FromOrderedValues(
                _registrations.Select(value => value.CanonicalIdentity)));
        }

        public bool TryGet(ProposalRegistryId id, out IProposalRegistration registration)
        {
            if (id == null)
            {
                registration = null;
                return false;
            }
            return _byId.TryGetValue(id, out registration);
        }

        public bool TryDecode(
            ProposalRegistryId id,
            ImmutablePayload bytes,
            out ICommandProposal proposal,
            out string error)
        {
            proposal = null;
            if (!TryGet(id, out IProposalRegistration registration))
            {
                error = "Proposal registry id is absent from the frozen registry.";
                return false;
            }
            return registration.Decode(bytes, out proposal, out error);
        }
    }
}
