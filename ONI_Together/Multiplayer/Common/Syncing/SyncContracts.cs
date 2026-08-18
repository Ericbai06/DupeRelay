using System;
using System.Text;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public static class SyncProtocolLimits
    {
        public const int MaximumPayloadBytes = 262144;
        public const int MaximumSchemaVersion = 65535;
        public const int MaximumStableIdentityBytes = 1024;

        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public static string RequireStableIdentity(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("A stable  identity is required.", parameterName);
            if (value.IndexOf('|') >= 0 || Utf8.GetByteCount(value) > MaximumStableIdentityBytes)
                throw new ArgumentException("A stable  identity is malformed or oversized.", parameterName);
            foreach (char character in value)
                if (char.IsControl(character))
                    throw new ArgumentException("A stable  identity cannot contain controls.", parameterName);
            return value;
        }

        public static void RequireCodecBounds(
            int schemaVersion,
            int maximumPayloadBytes,
            string parameterName)
        {
            if (schemaVersion <= 0 || schemaVersion > MaximumSchemaVersion)
                throw new ArgumentOutOfRangeException(parameterName);
            if (maximumPayloadBytes <= 0 || maximumPayloadBytes > MaximumPayloadBytes)
                throw new ArgumentOutOfRangeException(parameterName);
        }
    }
    public enum AuthorityPolicy
    {
        HostOnly = 1,
        AnyReadyPeer = 2,

        // 3 was OwningPeer: "only the peer that owns this target may command
        // it". Nothing ever registered it and nothing could decide it -- the
        // admission seam sees a proposal and a peer, not per-target ownership --
        // so it could only ever be refused, which made it a trap for anyone who
        // reached for it. Reintroducing per-target ownership means building that
        // projection first and giving it a fresh value; 3 stays retired so no
        // recorded registry fingerprint can be confused with the old meaning.
        ControlPlane = 4
    }

    public enum CommandExecutionMode
    {
        Live = 1,
        TailReplay = 2,
        BaselineLoad = 3,
        NativeLoad = 4
    }

    public enum TargetResolutionFailure
    {
        None = 0,
        Missing = 1,
        RevisionMismatch = 2,
        Tombstoned = 3,
        ScopeMismatch = 4
    }

    public interface ICommandPayload { }
    public interface ICommandProposal { }

    public interface ICommandRandomScope
    {
        RandomStreamId StreamId { get; }
        ulong NextUInt64();
    }

    public interface IResolvedSyncTarget
    {
        SyncTargetId TargetId { get; }
    }

    public interface IProposalDecoder<TProposal> where TProposal : ICommandProposal
    {
        bool TryDecode(ImmutablePayload proposal, out TProposal decoded, out string error);
    }

    public interface ICommandPayloadCodec<TPayload> where TPayload : ICommandPayload
    {
        int SchemaVersion { get; }
        int MaximumPayloadBytes { get; }
        ImmutablePayload Encode(TPayload payload);
        bool TryDecode(ImmutablePayload encoded, out TPayload payload, out string error);
    }

    public interface ISyncTargetResolver<TPayload, TTarget>
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        bool TryResolve(
            TPayload payload,
            SyncTargetId target,
            out TTarget resolvedTarget,
            out TargetResolutionFailure failure);
    }

    public interface ITypedCommandExecutor<TPayload, TTarget>
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        CommandExecutionResult Execute(
            TPayload payload,
            TTarget resolvedTarget,
            CommandExecutionContext context);
    }

    public interface ISyncRegistration
    {
        RegistryId Id { get; }
        CommandKind Kind { get; }
        CommandScope Scope { get; }
        SyncCommandDescriptor Descriptor { get; }
        AuthorityPolicy AuthorityPolicy { get; }
        int PayloadSchemaVersion { get; }
        int MaximumPayloadBytes { get; }
        ImmutableDigest ContractFingerprint { get; }
        string CanonicalIdentity { get; }
        bool DecodePayload(ImmutablePayload encoded, out ICommandPayload payload, out string error);
        ImmutablePayload EncodePayload(ICommandPayload payload);
        bool ResolveTarget(
            ICommandPayload payload,
            SyncTargetId target,
            out IResolvedSyncTarget resolvedTarget,
            out TargetResolutionFailure failure);
        CommandExecutionResult Execute(
            CommandExecutionContext context,
            ICommandPayload payload,
            IResolvedSyncTarget resolvedTarget);
    }

    public sealed class CommandExecutionResult
    {
        public static CommandExecutionResult Success { get; }
            = new CommandExecutionResult(true, string.Empty);

        public bool Succeeded { get; }
        public string FailureDetail { get; }

        private CommandExecutionResult(bool succeeded, string failureDetail)
        {
            Succeeded = succeeded;
            FailureDetail = failureDetail;
        }

        public static CommandExecutionResult Failure(string detail)
            => new CommandExecutionResult(false, detail ?? string.Empty);
    }

    public sealed class RegistrationValidationResult
    {
        public static RegistrationValidationResult Valid { get; }
            = new RegistrationValidationResult(true, string.Empty);

        public bool IsValid { get; }
        public string FailureDetail { get; }

        private RegistrationValidationResult(bool isValid, string failureDetail)
        {
            IsValid = isValid;
            FailureDetail = failureDetail;
        }

        public static RegistrationValidationResult Invalid(string detail)
            => new RegistrationValidationResult(false, detail ?? string.Empty);
    }
}
