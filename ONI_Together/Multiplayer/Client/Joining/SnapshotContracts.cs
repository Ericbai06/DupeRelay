using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Client.Joining
{
    public interface ISnapshotLoader
    {
        SnapshotLoadResult LoadNative(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding,
            SnapshotGeneration snapshotGeneration,
            WorldLoadCapability capability);
        SnapshotLoadResult RestoreDeterministicState(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding,
            NativeWorldLoadCompletion completion);
    }

    public interface ISnapshotValidator
    {
        SnapshotValidationResult Validate(
            CanonicalSnapshotManifest manifest,
            IReadOnlySnapshotState observedState);
    }

    public interface IReadOnlySnapshotState
    {
        ImmutableDigest NativeSaveDigest { get; }
        ImmutableDigest GridDigest { get; }
        ImmutableDigest LifecycleDigest { get; }
        ImmutableDigest ProposalRegistryDigest { get; }
        ImmutableDigest RegistryDigest { get; }
        ImmutableDigest SchedulerDigest { get; }
        ImmutableDigest RandomStateDigest { get; }
        ImmutableDigest EntityAllocatorDigest { get; }
        ImmutableDigest PendingCommandsDigest { get; }
        ImmutableDigest SemanticSealsDigest { get; }
    }

    public interface IReadOnlySnapshotStateProvider
    {
        IReadOnlySnapshotState Observe();
    }

    public sealed class SnapshotLoadResult
    {
        public static SnapshotLoadResult Success { get; } = new SnapshotLoadResult(true, string.Empty);
        public bool Succeeded { get; }
        public string Detail { get; }

        private SnapshotLoadResult(bool succeeded, string detail)
        {
            Succeeded = succeeded;
            Detail = detail;
        }

        public static SnapshotLoadResult Failure(string detail)
            => new SnapshotLoadResult(false, RequireDetail(detail));

        private static string RequireDetail(string detail)
            => string.IsNullOrWhiteSpace(detail)
                ? throw new ArgumentException("Failure detail is required.", nameof(detail))
                : detail;
    }

    public sealed class SnapshotValidationResult
    {
        public static SnapshotValidationResult Valid { get; }
            = new SnapshotValidationResult(true, string.Empty);
        public bool IsValid { get; }
        public string Detail { get; }

        private SnapshotValidationResult(bool isValid, string detail)
        {
            IsValid = isValid;
            Detail = detail;
        }

        public static SnapshotValidationResult Invalid(string detail)
            => new SnapshotValidationResult(false, string.IsNullOrWhiteSpace(detail)
                ? "Snapshot semantic validation failed."
                : detail);
    }

    public sealed class SnapshotLoadPorts
    {
        public ISnapshotLoader Loader { get; }
        public ISnapshotValidator Validator { get; }
        public IReadOnlySnapshotStateProvider StateProvider { get; }

        public SnapshotLoadPorts(
            ISnapshotLoader loader,
            ISnapshotValidator validator,
            IReadOnlySnapshotStateProvider stateProvider)
        {
            Loader = loader ?? throw new ArgumentNullException(nameof(loader));
            Validator = validator ?? throw new ArgumentNullException(nameof(validator));
            StateProvider = stateProvider ?? throw new ArgumentNullException(nameof(stateProvider));
        }
    }

    public sealed class SnapshotLoadCoordinator
    {
        private readonly SyncRegistry _registry;
        private readonly ProposalRegistry _proposals;
        private readonly ISnapshotLoader _loader;
        private readonly ISnapshotValidator _validator;
        private readonly IReadOnlySnapshotStateProvider _stateProvider;

        public SnapshotLoadCoordinator(
            SyncRegistry registry,
            ProposalRegistry proposals,
            SnapshotLoadPorts ports)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
            if (ports == null)
                throw new ArgumentNullException(nameof(ports));
            _loader = ports.Loader;
            _validator = ports.Validator;
            _stateProvider = ports.StateProvider;
        }

        public ClientStepResult BeginNativeLoad(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding,
            SnapshotGeneration snapshotGeneration,
            WorldLoadCapability capability)
        {
            ClientStepResult identity = ValidateIdentity(snapshot, binding);
            if (identity.IsFailure)
                return identity;
            if (capability == null
                || !capability.SnapshotGeneration.HasValue
                || capability.SnapshotGeneration.Value != snapshotGeneration)
            {
                return ClientStepResult.Terminal(
                    ClientFailureCode.SnapshotLoadFailed,
                    "Native snapshot load capability does not match the client epoch.");
            }
            try
            {
                SnapshotLoadResult native = _loader.LoadNative(
                    snapshot, binding, snapshotGeneration, capability);
                return native != null && native.Succeeded
                    ? ClientStepResult.Of(ClientStepStatus.Accepted)
                    : LoadFailure(native, "Native snapshot load returned no result.");
            }
            catch (Exception exception)
            {
                return BoundaryFailure(exception);
            }
        }

        public ClientStepResult CompleteAfterNativeSpawn(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding,
            SnapshotGeneration snapshotGeneration,
            NativeWorldLoadCompletion completion)
        {
            ClientStepResult identity = ValidateIdentity(snapshot, binding);
            if (identity.IsFailure)
                return identity;
            if (completion == null
                || !completion.Capability.SnapshotGeneration.HasValue
                || completion.Capability.SnapshotGeneration.Value
                    != snapshotGeneration)
            {
                return ClientStepResult.Terminal(
                    ClientFailureCode.SnapshotLoadFailed,
                    "Deterministic restore requires the exact native world-load completion.");
            }
            try
            {
                SnapshotLoadResult restore = _loader.RestoreDeterministicState(
                    snapshot, binding, completion);
                if (restore == null || !restore.Succeeded)
                    return LoadFailure(
                        restore,
                        "Deterministic state restore returned no result.");
                return ValidateObserved(snapshot);
            }
            catch (Exception exception)
            {
                return BoundaryFailure(exception);
            }
        }

        private ClientStepResult ValidateIdentity(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (binding == null)
                throw new ArgumentNullException(nameof(binding));
            if (!binding.Matches(snapshot.Manifest))
                return ClientStepResult.Terminal(
                    ClientFailureCode.SnapshotValidationFailed,
                    "Snapshot identity does not match the generation-bound client epoch.");
            if (!_registry.Fingerprint.Equals(snapshot.Manifest.RegistryFingerprint))
                return ClientStepResult.Terminal(
                    ClientFailureCode.SnapshotValidationFailed,
                    "Snapshot registry fingerprint does not match the frozen client registry.");
            if (!_proposals.Fingerprint.Equals(
                    snapshot.Manifest.ProposalRegistryFingerprint))
                return ClientStepResult.Terminal(
                    ClientFailureCode.SnapshotValidationFailed,
                    "Snapshot proposal fingerprint does not match the frozen client registry.");
            return ClientStepResult.Of(ClientStepStatus.Ready);
        }

        private ClientStepResult ValidateObserved(CanonicalSnapshot snapshot)
        {
            IReadOnlySnapshotState observed = _stateProvider.Observe();
            if (observed == null)
                return ClientStepResult.Terminal(
                    ClientFailureCode.SnapshotValidationFailed,
                    "Snapshot state provider returned no read-only observation.");
            SnapshotValidationResult validation = _validator.Validate(
                snapshot.Manifest, observed);
            return validation != null && validation.IsValid
                ? ClientStepResult.Of(ClientStepStatus.Applied)
                : ClientStepResult.Terminal(
                    ClientFailureCode.SnapshotValidationFailed,
                    validation == null
                        ? "Snapshot validator returned no result."
                        : validation.Detail);
        }

        private static ClientStepResult LoadFailure(SnapshotLoadResult result, string fallback)
            => ClientStepResult.Terminal(
                ClientFailureCode.SnapshotLoadFailed,
                result == null || string.IsNullOrWhiteSpace(result.Detail) ? fallback : result.Detail);

        private static ClientStepResult BoundaryFailure(Exception exception)
            => ClientStepResult.Terminal(
                ClientFailureCode.SnapshotLoadFailed,
                "Snapshot load boundary threw "
                + exception.GetType().FullName + ".");
    }
}
