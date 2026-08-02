using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public sealed class SyncPatchRegistryBuilder
    {
        private readonly Dictionary<string, ISyncPatchRegistration> _byBindingKey
            = new(StringComparer.Ordinal);
        private readonly HashSet<string> _bindingFingerprints = new(StringComparer.Ordinal);
        private readonly HashSet<ImmutableDigest> _contractFingerprints = new();
        private readonly object _gate = new();
        private bool _frozen;

        public SyncPatchRegistryBuilder AddMethod(SyncMethodRegistration registration)
            => Add(registration);

        public SyncPatchRegistryBuilder AddField(SyncFieldRegistration registration)
            => Add(registration);

        public SyncPatchRegistryBuilder AddDelegate(SyncDelegateRegistration registration)
            => Add(registration);

        public SyncPatchRegistry Freeze()
        {
            lock (_gate)
            {
                RequireMutable();
                if (_byBindingKey.Count == 0)
                    throw new InvalidOperationException(
                        "At least one synchronization patch registration is required.");
                ISyncPatchRegistration[] registrations = _byBindingKey.Values
                    .OrderBy(value => value.CanonicalIdentity, StringComparer.Ordinal).ToArray();
                SyncPatchRegistrationValidator.ValidateAll(registrations);
                var registry = new SyncPatchRegistry(registrations);
                _frozen = true;
                return registry;
            }
        }

        private SyncPatchRegistryBuilder Add(ISyncPatchRegistration registration)
        {
            lock (_gate)
            {
                RequireMutable();
                SyncPatchRegistrationValidator.ValidateOrThrow(registration);
                RejectDuplicate(registration);
                _byBindingKey.Add(registration.Descriptor.BindingKey, registration);
                _bindingFingerprints.Add(registration.Descriptor.BindingFingerprint);
                _contractFingerprints.Add(registration.ContractFingerprint);
                return this;
            }
        }

        private void RejectDuplicate(ISyncPatchRegistration registration)
        {
            if (_byBindingKey.ContainsKey(registration.Descriptor.BindingKey))
                throw new InvalidOperationException(
                    "Duplicate synchronization patch binding: " + registration.Descriptor.BindingKey);
            if (_bindingFingerprints.Contains(registration.Descriptor.BindingFingerprint))
                throw new InvalidOperationException(
                    "Duplicate synchronization patch binding fingerprint: "
                    + registration.Descriptor.BindingFingerprint);
            if (_contractFingerprints.Contains(registration.ContractFingerprint))
                throw new InvalidOperationException(
                    "Duplicate synchronization patch contract fingerprint: "
                    + registration.Descriptor.BindingKey);
        }

        private void RequireMutable()
        {
            if (_frozen)
                throw new InvalidOperationException(
                    "Synchronization patch registry builder was already frozen.");
        }
    }

    public sealed class SyncPatchRegistry
    {
        private readonly Dictionary<string, ISyncPatchRegistration> _byBindingKey;
        private readonly Dictionary<SyncPatchKind, ISyncPatchRegistration[]> _byKind;
        private readonly ISyncPatchRegistration[] _registrations;

        public IReadOnlyList<ISyncPatchRegistration> Registrations
            => Array.AsReadOnly(_registrations);
        public SyncRegistryFingerprint Fingerprint { get; }

        internal SyncPatchRegistry(IEnumerable<ISyncPatchRegistration> registrations)
        {
            if (registrations == null)
                throw new ArgumentNullException(nameof(registrations));
            _registrations = registrations
                .OrderBy(value => value.CanonicalIdentity, StringComparer.Ordinal).ToArray();
            if (_registrations.Length == 0)
                throw new ArgumentException(
                    "At least one synchronization patch registration is required.",
                    nameof(registrations));
            SyncPatchRegistrationValidator.ValidateAll(_registrations);
            _byBindingKey = _registrations.ToDictionary(
                value => value.Descriptor.BindingKey, StringComparer.Ordinal);
            _byKind = _registrations.GroupBy(value => value.Kind)
                .ToDictionary(group => group.Key, group => group.ToArray());
            Fingerprint = new SyncRegistryFingerprint(StableFingerprint.FromOrderedValues(
                _registrations.Select(value => value.CanonicalIdentity)));
        }

        public bool TryGet(string bindingKey, out ISyncPatchRegistration registration)
        {
            if (string.IsNullOrWhiteSpace(bindingKey))
            {
                registration = null;
                return false;
            }
            return _byBindingKey.TryGetValue(bindingKey, out registration);
        }

        public IReadOnlyList<ISyncPatchRegistration> GetByKind(SyncPatchKind kind)
        {
            if (!_byKind.TryGetValue(kind, out ISyncPatchRegistration[] registrations))
                return Array.AsReadOnly(Array.Empty<ISyncPatchRegistration>());
            return Array.AsReadOnly(registrations);
        }
    }

    public static class SyncPatchRegistrationValidator
    {
        public static RegistrationValidationResult Validate(ISyncPatchRegistration registration)
        {
            try
            {
                ValidateOrThrow(registration);
                return RegistrationValidationResult.Valid;
            }
            catch (ArgumentException exception)
            {
                return RegistrationValidationResult.Invalid(exception.Message);
            }
        }

        internal static void ValidateAll(IEnumerable<ISyncPatchRegistration> registrations)
        {
            if (registrations == null)
                throw new ArgumentNullException(nameof(registrations));
            var bindings = new HashSet<string>(StringComparer.Ordinal);
            var bindingFingerprints = new HashSet<string>(StringComparer.Ordinal);
            var contractFingerprints = new HashSet<ImmutableDigest>();
            foreach (ISyncPatchRegistration registration in registrations)
            {
                ValidateOrThrow(registration);
                RequireUnique(registration, bindings, bindingFingerprints, contractFingerprints);
            }
        }

        internal static void ValidateOrThrow(ISyncPatchRegistration registration)
        {
            if (registration == null)
                throw new ArgumentNullException(nameof(registration));
            if (!Enum.IsDefined(typeof(SyncPatchKind), registration.Kind))
                throw new ArgumentException("Synchronization patch kind is invalid.", nameof(registration));
            if (registration.Descriptor == null)
                throw new ArgumentException("Synchronization patch descriptor is required.", nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(
                registration.Descriptor.BindingKey, nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(
                registration.Descriptor.BindingFingerprint, nameof(registration));
            string expectedIdentity = ValidateTypedRegistration(registration);
            if (!string.Equals(expectedIdentity, registration.CanonicalIdentity, StringComparison.Ordinal))
                throw new ArgumentException(
                    "Synchronization patch canonical identity is not canonical.", nameof(registration));
            ImmutableDigest expected = StableFingerprint.FromOrderedValues(new[] { expectedIdentity });
            if (registration.ContractFingerprint == null
                || !expected.Equals(registration.ContractFingerprint))
                throw new ArgumentException(
                    "Synchronization patch fingerprint does not match its canonical identity.",
                    nameof(registration));
        }

        private static string ValidateTypedRegistration(ISyncPatchRegistration registration)
        {
            switch (registration)
            {
                case SyncMethodRegistration method when registration.Kind == SyncPatchKind.Method:
                    ValidateMethod(method);
                    return method.CanonicalIdentity;
                case SyncFieldRegistration field when registration.Kind == SyncPatchKind.Field:
                    ValidateField(field);
                    return field.CanonicalIdentity;
                case SyncDelegateRegistration callback when registration.Kind == SyncPatchKind.Delegate:
                    ValidateDelegate(callback);
                    return callback.CanonicalIdentity;
                default:
                    throw new ArgumentException(
                        "Synchronization patch descriptor kind does not match its registration.",
                        nameof(registration));
            }
        }

        private static void ValidateMethod(SyncMethodRegistration registration)
        {
            switch (registration.Mode)
            {
                case SyncMethodRegistrationMode.ClientProposal clientProposal:
                    ValidateClientProposalRoutes(clientProposal, registration);
                    return;
                case SyncMethodRegistrationMode.HostNativeObservation hostNativeObservation:
                    ValidateHostNativeObservation(
                        hostNativeObservation, registration);
                    return;
                default:
                    throw new ArgumentException(
                        "Method registration mode is invalid.", nameof(registration));
            }
        }

        private static void ValidateClientProposalRoutes(
            SyncMethodRegistrationMode.ClientProposal clientProposal,
            SyncMethodRegistration registration)
        {
            if (clientProposal.Routes == null || clientProposal.Routes.Count == 0)
                throw new ArgumentException(
                    "Client proposal routes are required.", nameof(registration));
            var routeIdentities = new HashSet<string>(StringComparer.Ordinal);
            var routeExecutions = new HashSet<RegistryId>();
            var routeProposals = new HashSet<ProposalRegistryId>();
            SyncMethodRoute previousRoute = null;
            foreach (SyncMethodRoute route in clientProposal.Routes)
            {
                if (route == null
                    || (previousRoute != null
                        && string.CompareOrdinal(
                            previousRoute.CanonicalIdentity,
                            route.CanonicalIdentity) >= 0)
                    || !routeIdentities.Add(route.CanonicalIdentity)
                    || !routeExecutions.Add(route.ExecutionRegistrationId)
                    || (clientProposal.RequiresUniqueProposalRoutes
                        && !routeProposals.Add(route.ProposalRegistryId)))
                {
                    throw new ArgumentException(
                        "Client proposal routes must be non-null, unique, and sorted.",
                        nameof(registration));
                }
                SyncProtocolLimits.RequireStableIdentity(
                    route.ProposalRegistryId.Value, nameof(registration));
                SyncProtocolLimits.RequireStableIdentity(
                    route.ExecutionRegistrationId.Value, nameof(registration));
                previousRoute = route;
            }
            if (!clientProposal.OutputRegistryIds.SequenceEqual(
                    clientProposal.Routes
                        .Select(route => route.ExecutionRegistrationId)
                        .OrderBy(value => value)))
            {
                throw new ArgumentException(
                    "Client proposal output registry ids must match its routes.",
                    nameof(registration));
            }
        }

        private static void ValidateHostNativeObservation(
            SyncMethodRegistrationMode.HostNativeObservation hostNativeObservation,
            SyncMethodRegistration registration)
        {
            if (hostNativeObservation.ExecutionRegistrationId == null)
                throw new ArgumentException(
                    "Host-native observation execution registration id is required.",
                    nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(
                hostNativeObservation.ExecutionRegistrationId.Value, nameof(registration));
        }

        private static void ValidateField(SyncFieldRegistration registration)
        {
            SyncProtocolLimits.RequireStableIdentity(registration.ReadAdapterId, nameof(registration));
            SyncProtocolLimits.RequireStableIdentity(registration.ApplyAdapterId, nameof(registration));
            if (!string.Equals(registration.ReadAdapterId, registration.Descriptor.ReadAdapterId,
                    StringComparison.Ordinal)
                || !string.Equals(registration.ApplyAdapterId, registration.Descriptor.ApplyAdapterId,
                    StringComparison.Ordinal))
                throw new ArgumentException(
                    "Field adapter ids do not match the descriptor.", nameof(registration));
        }

        private static void ValidateDelegate(SyncDelegateRegistration registration)
        {
            SyncProtocolLimits.RequireStableIdentity(registration.DelegateCodecId, nameof(registration));
            if (!string.Equals(registration.DelegateCodecId, registration.Descriptor.CaptureCodecId,
                    StringComparison.Ordinal))
                throw new ArgumentException(
                    "Delegate codec id does not match the descriptor.", nameof(registration));
        }

        private static void RequireUnique(
            ISyncPatchRegistration registration,
            ISet<string> bindings,
            ISet<string> bindingFingerprints,
            ISet<ImmutableDigest> contractFingerprints)
        {
            if (!bindings.Add(registration.Descriptor.BindingKey))
                throw new InvalidOperationException(
                    "Duplicate synchronization patch binding: " + registration.Descriptor.BindingKey);
            if (!bindingFingerprints.Add(registration.Descriptor.BindingFingerprint))
                throw new InvalidOperationException(
                    "Duplicate synchronization patch binding fingerprint: "
                    + registration.Descriptor.BindingFingerprint);
            if (!contractFingerprints.Add(registration.ContractFingerprint))
                throw new InvalidOperationException(
                    "Duplicate synchronization patch contract fingerprint: "
                    + registration.Descriptor.BindingKey);
        }
    }
}
