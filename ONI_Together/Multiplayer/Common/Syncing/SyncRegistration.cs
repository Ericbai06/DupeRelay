using System;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public sealed class SyncRegistrationIdentity
    {
        public RegistryId Id { get; }
        public CommandKind Kind { get; }
        public CommandScope Scope { get; }

        public SyncRegistrationIdentity(RegistryId id, CommandKind kind, CommandScope scope)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            SyncProtocolLimits.RequireStableIdentity(Id.Value, nameof(id));
            if (!kind.IsValid) throw new ArgumentOutOfRangeException(nameof(kind));
            if (!Enum.IsDefined(typeof(CommandScope), scope)) throw new ArgumentOutOfRangeException(nameof(scope));
            Kind = kind;
            Scope = scope;
        }
    }

    public sealed class SyncCodecBinding<TPayload> where TPayload : ICommandPayload
    {
        public string Id { get; }
        public ICommandPayloadCodec<TPayload> Codec { get; }

        public SyncCodecBinding(string id, ICommandPayloadCodec<TPayload> codec)
        {
            Id = SyncProtocolLimits.RequireStableIdentity(id, nameof(id));
            Codec = codec ?? throw new ArgumentNullException(nameof(codec));
            SyncProtocolLimits.RequireCodecBounds(
                Codec.SchemaVersion, Codec.MaximumPayloadBytes, nameof(codec));
        }
    }

    public sealed class SyncPayloadBinding<TPayload> where TPayload : ICommandPayload
    {
        public SyncCodecBinding<TPayload> Command { get; }

        public SyncPayloadBinding(SyncCodecBinding<TPayload> command)
        {
            Command = command ?? throw new ArgumentNullException(nameof(command));
        }
    }

    public sealed class SyncTargetBinding<TPayload, TTarget>
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        public string Id { get; }
        public ISyncTargetResolver<TPayload, TTarget> Resolver { get; }

        public SyncTargetBinding(string id, ISyncTargetResolver<TPayload, TTarget> resolver)
        {
            Id = SyncProtocolLimits.RequireStableIdentity(id, nameof(id));
            Resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        }
    }

    public sealed class SyncExecutorBinding<TPayload, TTarget>
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        public string Id { get; }
        public ITypedCommandExecutor<TPayload, TTarget> Executor { get; }

        public SyncExecutorBinding(string id, ITypedCommandExecutor<TPayload, TTarget> executor)
        {
            Id = SyncProtocolLimits.RequireStableIdentity(id, nameof(id));
            Executor = executor ?? throw new ArgumentNullException(nameof(executor));
        }
    }

    public sealed class SyncExecutionBinding<TPayload, TTarget>
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        public SyncTargetBinding<TPayload, TTarget> Target { get; }
        public SyncExecutorBinding<TPayload, TTarget> Executor { get; }

        public SyncExecutionBinding(
            SyncTargetBinding<TPayload, TTarget> target,
            SyncExecutorBinding<TPayload, TTarget> executor)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
            Executor = executor ?? throw new ArgumentNullException(nameof(executor));
        }
    }

    public sealed class SyncHandlerBinding<TPayload, TTarget>
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        public AuthorityPolicy AuthorityPolicy { get; }
        public SyncPayloadBinding<TPayload> Payload { get; }
        public SyncExecutionBinding<TPayload, TTarget> Execution { get; }

        public SyncHandlerBinding(
            AuthorityPolicy authorityPolicy,
            SyncPayloadBinding<TPayload> payload,
            SyncExecutionBinding<TPayload, TTarget> execution)
        {
            if (!Enum.IsDefined(typeof(AuthorityPolicy), authorityPolicy))
                throw new ArgumentOutOfRangeException(nameof(authorityPolicy));
            AuthorityPolicy = authorityPolicy;
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            Execution = execution ?? throw new ArgumentNullException(nameof(execution));
        }
    }

    public sealed class SyncRegistration<TPayload, TTarget> : ISyncRegistration
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        private readonly SyncRegistrationIdentity _identity;
        private readonly SyncHandlerBinding<TPayload, TTarget> _binding;

        public RegistryId Id => _identity.Id;
        public CommandKind Kind => _identity.Kind;
        public CommandScope Scope => _identity.Scope;
        public SyncCommandDescriptor Descriptor { get; }
        public AuthorityPolicy AuthorityPolicy => _binding.AuthorityPolicy;
        public int PayloadSchemaVersion => _binding.Payload.Command.Codec.SchemaVersion;
        public int MaximumPayloadBytes => _binding.Payload.Command.Codec.MaximumPayloadBytes;
        public ImmutableDigest ContractFingerprint { get; }

        public SyncRegistration(
            SyncRegistrationIdentity identity,
            SyncCommandDescriptor descriptor,
            SyncHandlerBinding<TPayload, TTarget> binding)
        {
            _identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (typeof(ICommandProposal).IsAssignableFrom(typeof(TPayload)))
                throw new ArgumentException("A command payload type cannot also implement ICommandProposal.", nameof(binding));
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _binding = binding ?? throw new ArgumentNullException(nameof(binding));
            SyncProtocolLimits.RequireCodecBounds(
                PayloadSchemaVersion, MaximumPayloadBytes, nameof(binding));
            ContractFingerprint = StableFingerprint.FromOrderedValues(
                new[] { CanonicalIdentity });
        }

        public bool DecodePayload(ImmutablePayload encoded, out ICommandPayload payload, out string error)
        {
            if (encoded == null || encoded.Length > MaximumPayloadBytes)
            {
                payload = null;
                error = "Command payload is absent or oversized.";
                return false;
            }
            bool decoded = _binding.Payload.Command.Codec.TryDecode(encoded, out TPayload typed, out error);
            if (!decoded || typed == null)
            {
                payload = null;
                if (decoded && string.IsNullOrWhiteSpace(error))
                    error = "Command payload codec returned no value.";
                return false;
            }
            payload = typed;
            return true;
        }

        public ImmutablePayload EncodePayload(ICommandPayload payload)
        {
            if (!(payload is TPayload typed))
                throw new ArgumentException("Payload type does not match the closed registration.", nameof(payload));
            ImmutablePayload encoded = _binding.Payload.Command.Codec.Encode(typed);
            if (encoded == null)
                throw new InvalidOperationException("Command payload codec returned no bytes.");
            if (encoded.Length > MaximumPayloadBytes)
                throw new ArgumentException(
                    "Command payload exceeds the closed registration size limit.", nameof(payload));
            return encoded;
        }

        public bool ResolveTarget(
            ICommandPayload payload,
            SyncTargetId target,
            out IResolvedSyncTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (!(payload is TPayload typedPayload)
                || target == null
                || target.Scope != Scope)
            {
                resolvedTarget = null;
                failure = TargetResolutionFailure.ScopeMismatch;
                return false;
            }
            bool resolved = _binding.Execution.Target.Resolver.TryResolve(
                typedPayload, target, out TTarget typed, out failure);
            if (!Enum.IsDefined(typeof(TargetResolutionFailure), failure))
            {
                resolvedTarget = null;
                failure = TargetResolutionFailure.ScopeMismatch;
                return false;
            }
            if (resolved && failure != TargetResolutionFailure.None)
            {
                resolvedTarget = null;
                return false;
            }
            if (!resolved && failure == TargetResolutionFailure.None)
                failure = TargetResolutionFailure.Missing;
            resolvedTarget = typed;
            if (resolved && (typed == null || typed.TargetId == null
                || !typed.TargetId.Equals(target)))
            {
                resolvedTarget = null;
                failure = TargetResolutionFailure.ScopeMismatch;
                return false;
            }
            return resolved;
        }

        public CommandExecutionResult Execute(
            CommandExecutionContext context,
            ICommandPayload payload,
            IResolvedSyncTarget resolvedTarget)
        {
            if (context == null)
                return CommandExecutionResult.Failure("Command execution context is required.");
            if (!(payload is TPayload typedPayload) || !(resolvedTarget is TTarget typedTarget))
                return CommandExecutionResult.Failure("Payload or target type does not match the closed registration.");
            if (context.Command.RegistryId == null
                || !context.Command.RegistryId.Equals(Id)
                || context.Command.Kind != Kind
                || context.Command.Scope != Scope)
            {
                return CommandExecutionResult.Failure(
                    "Execution context does not match the closed registration.");
            }
            if (typedTarget.TargetId == null
                || !typedTarget.TargetId.Equals(context.Command.Target))
                return CommandExecutionResult.Failure("Resolved target identity conflicts with the command.");
            CommandExecutionResult result = _binding.Execution.Executor.Executor.Execute(
                typedPayload, typedTarget, context);
            return result ?? CommandExecutionResult.Failure(
                "Typed command executor returned no result.");
        }

        public string CanonicalIdentity => string.Join("|",
            Id.Value,
            Kind.Value.ToString(CultureInfo.InvariantCulture),
            ((int)Scope).ToString(CultureInfo.InvariantCulture),
            Descriptor.CanonicalIdentity,
            ((int)AuthorityPolicy).ToString(CultureInfo.InvariantCulture),
            _binding.Payload.Command.Id,
            PayloadSchemaVersion.ToString(CultureInfo.InvariantCulture),
            MaximumPayloadBytes.ToString(CultureInfo.InvariantCulture),
            _binding.Execution.Target.Id,
            _binding.Execution.Executor.Id);
    }
}
