using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public sealed class SyncRegistryBuilder
    {
        private readonly Dictionary<RegistryId, ISyncRegistration> _byId = new();
        private readonly Dictionary<CommandKind, ISyncRegistration> _byKind = new();
        private readonly HashSet<string> _bindingKeys = new(StringComparer.Ordinal);
        private readonly HashSet<string> _bindingFingerprints = new(StringComparer.Ordinal);
        private readonly HashSet<ImmutableDigest> _contractFingerprints = new();
        private readonly object _gate = new();
        private bool _frozen;

        public SyncRegistryBuilder Add(ISyncRegistration registration)
        {
            lock (_gate)
            {
                RequireMutable();
                ValidateNew(registration);
                _byId.Add(registration.Id, registration);
                _byKind.Add(registration.Kind, registration);
                _bindingKeys.Add(registration.Descriptor.BindingKey);
                _bindingFingerprints.Add(registration.Descriptor.BindingFingerprint);
                _contractFingerprints.Add(registration.ContractFingerprint);
                return this;
            }
        }

        public SyncRegistry Freeze()
        {
            lock (_gate)
            {
                RequireMutable();
                if (_byId.Count == 0)
                    throw new InvalidOperationException(
                        "At least one synchronization registration is required.");
                ISyncRegistration[] registrations = _byId.Values
                    .OrderBy(value => value.Id).ToArray();
                SyncCommandDescriptorValidator.ValidateAll(registrations);
                var frozen = new SyncRegistry(registrations);
                _frozen = true;
                return frozen;
            }
        }

        private void RequireMutable()
        {
            if (_frozen)
                throw new InvalidOperationException("Registry builder was already frozen.");
        }

        private void ValidateNew(ISyncRegistration registration)
        {
            SyncCommandDescriptorValidator.ValidateBasic(registration);
            if (_byId.ContainsKey(registration.Id))
                throw new InvalidOperationException("Duplicate registry id: " + registration.Id);
            if (_byKind.ContainsKey(registration.Kind))
                throw new InvalidOperationException("Duplicate command kind: " + registration.Kind);
            if (_bindingKeys.Contains(registration.Descriptor.BindingKey))
                throw new InvalidOperationException(
                    "Duplicate synchronization binding: " + registration.Descriptor.BindingKey);
            if (_bindingFingerprints.Contains(registration.Descriptor.BindingFingerprint))
                throw new InvalidOperationException(
                    "Duplicate synchronization binding fingerprint: "
                    + registration.Descriptor.BindingFingerprint);
            if (_contractFingerprints.Contains(registration.ContractFingerprint))
                throw new InvalidOperationException(
                    "Duplicate synchronization contract fingerprint: " + registration.Id);
        }
    }

    public sealed class SyncRegistry
    {
        private readonly Dictionary<RegistryId, ISyncRegistration> _byId;
        private readonly Dictionary<CommandKind, ISyncRegistration> _byKind;
        private readonly ISyncRegistration[] _registrations;

        public IReadOnlyList<ISyncRegistration> Registrations => Array.AsReadOnly(_registrations);
        public SyncRegistryFingerprint Fingerprint { get; }

        internal SyncRegistry(IEnumerable<ISyncRegistration> registrations)
        {
            if (registrations == null)
                throw new ArgumentNullException(nameof(registrations));
            _registrations = registrations
                .OrderBy(value => value.Id)
                .ToArray();
            if (_registrations.Length == 0)
                throw new ArgumentException(
                    "At least one synchronization registration is required.", nameof(registrations));
            _byId = _registrations.ToDictionary(value => value.Id);
            _byKind = _registrations.ToDictionary(value => value.Kind);
            Fingerprint = ComputeFingerprint(_registrations);
        }

        public bool TryGet(RegistryId id, out ISyncRegistration registration)
        {
            if (id == null)
            {
                registration = null;
                return false;
            }
            return _byId.TryGetValue(id, out registration);
        }

        public bool TryGet(CommandKind kind, out ISyncRegistration registration)
        {
            if (!kind.IsValid)
            {
                registration = null;
                return false;
            }
            return _byKind.TryGetValue(kind, out registration);
        }

        public bool TryDecode(
            RegistryId id,
            ImmutablePayload encoded,
            out ICommandPayload payload,
            out string error)
        {
            payload = null;
            if (!TryGet(id, out ISyncRegistration registration))
            {
                error = "Command registry id is absent from the frozen registry.";
                return false;
            }
            return registration.DecodePayload(encoded, out payload, out error);
        }

        private static SyncRegistryFingerprint ComputeFingerprint(
            IEnumerable<ISyncRegistration> registrations)
        {
            return new SyncRegistryFingerprint(
                StableFingerprint.FromOrderedValues(
                    registrations.Select(registration => registration.CanonicalIdentity)));
        }
    }

    public static class SyncCommandDescriptorValidator
    {
        internal static void ValidateBasic(ISyncRegistration registration)
        {
            if (registration == null)
                throw new ArgumentNullException(nameof(registration));
            if (registration.Id == null)
                throw new ArgumentException("Registration id is required.", nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(registration.Id.Value, nameof(registration));
            if (!registration.Kind.IsValid)
                throw new ArgumentException("Registration command kind is invalid.", nameof(registration));
            if (!Enum.IsDefined(typeof(CommandScope), registration.Scope))
                throw new ArgumentException("Registration command scope is invalid.", nameof(registration));
            if (!Enum.IsDefined(typeof(AuthorityPolicy), registration.AuthorityPolicy))
                throw new ArgumentException("Registration authority policy is invalid.", nameof(registration));
            if (registration.Descriptor == null)
                throw new ArgumentException("A command descriptor is required.", nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(
                registration.Descriptor.HandlerId, nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(
                registration.Descriptor.ExecutionSchemaId, nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(
                registration.Descriptor.BindingFingerprint, nameof(registration));
            SyncProtocolLimits.RequireCodecBounds(
                registration.PayloadSchemaVersion,
                registration.MaximumPayloadBytes,
                nameof(registration));
            if (registration.ContractFingerprint == null)
                throw new ArgumentException(
                    "Registration contract fingerprint is required.", nameof(registration));
            if (string.IsNullOrWhiteSpace(registration.CanonicalIdentity))
                throw new ArgumentException(
                    "Registration canonical identity is required.", nameof(registration));
            ImmutableDigest expected = StableFingerprint.FromOrderedValues(
                new[] { registration.CanonicalIdentity });
            if (!expected.Equals(registration.ContractFingerprint))
                throw new ArgumentException(
                    "Registration fingerprint does not match its canonical identity.",
                    nameof(registration));
        }

        internal static void ValidateAll(IEnumerable<ISyncRegistration> registrations)
        {
            if (registrations == null)
                throw new ArgumentNullException(nameof(registrations));
            var handlerIds = new HashSet<string>(StringComparer.Ordinal);
            var bindingFingerprints = new HashSet<string>(StringComparer.Ordinal);
            var contractFingerprints = new HashSet<ImmutableDigest>();
            foreach (ISyncRegistration registration in registrations)
            {
                RegistrationValidationResult result = Validate(
                    registration, handlerIds, bindingFingerprints, contractFingerprints);
                if (!result.IsValid)
                    throw new InvalidOperationException(
                        "Registration " + registration?.Id + " failed validation: "
                        + result.FailureDetail);
            }
        }

        public static RegistrationValidationResult Validate(ISyncRegistration registration)
            => Validate(
                registration,
                new HashSet<string>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal),
                new HashSet<ImmutableDigest>());

        private static RegistrationValidationResult Validate(
            ISyncRegistration registration,
            ISet<string> handlerIds,
            ISet<string> bindingFingerprints,
            ISet<ImmutableDigest> contractFingerprints)
        {
            try
            {
                ValidateBasic(registration);
            }
            catch (ArgumentException exception)
            {
                return RegistrationValidationResult.Invalid(exception.Message);
            }
            SyncCommandDescriptor descriptor = registration.Descriptor;
            if (!string.Equals(descriptor.BindingKey, "command::" + descriptor.HandlerId,
                    StringComparison.Ordinal))
                return RegistrationValidationResult.Invalid("Command binding key is not canonical.");
            if (!handlerIds.Add(descriptor.HandlerId))
                return RegistrationValidationResult.Invalid(
                    "Command handler id is already registered: " + descriptor.HandlerId);
            if (!bindingFingerprints.Add(descriptor.BindingFingerprint))
                return RegistrationValidationResult.Invalid(
                    "Command binding fingerprint is already registered: "
                    + descriptor.BindingFingerprint);
            if (!contractFingerprints.Add(registration.ContractFingerprint))
                return RegistrationValidationResult.Invalid(
                    "Command registration contract fingerprint is already registered.");
            try
            {
                SyncProtocolLimits.RequireCodecBounds(
                    registration.PayloadSchemaVersion,
                    registration.MaximumPayloadBytes,
                    nameof(registration));
                SyncProtocolLimits.RequireStableIdentity(
                    descriptor.HandlerId, nameof(descriptor.HandlerId));
                SyncProtocolLimits.RequireStableIdentity(
                    descriptor.ExecutionSchemaId, nameof(descriptor.ExecutionSchemaId));
            }
            catch (ArgumentException exception)
            {
                return RegistrationValidationResult.Invalid(exception.Message);
            }
            return RegistrationValidationResult.Valid;
        }
    }
}
