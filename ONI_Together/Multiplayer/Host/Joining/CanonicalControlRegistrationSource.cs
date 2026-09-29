using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Joining
{
    /// <summary>
    /// Whatever executes a canonical control command on this peer.
    /// </summary>
    /// <remarks>
    /// It was <c>IHostCanonicalControlExecutionSink</c>, and the <c>Host</c> in
    /// the name is the reason nobody ever looked for a client binding: the
    /// registry a client uses is the same frozen instance the host uses, so a
    /// client already holds every control registration and only ever had
    /// nothing bound behind it. A join point is the first control command a
    /// client must execute rather than refuse, and RequireBound's throw is what
    /// stood in the way.
    /// </remarks>
    public interface ICanonicalControlExecutionSink
    {
        CommandExecutionResult ExecuteCut(
            CanonicalCutPayload payload,
            CommandExecutionContext context);

        CommandExecutionResult ExecuteRestore(
            CanonicalRestorePayload payload,
            CommandExecutionContext context);

        CommandExecutionResult ExecuteJoinPoint(
            CanonicalJoinPointPayload payload,
            CommandExecutionContext context);
    }

    public sealed class CanonicalControlExecutionSlot
    {
        private readonly object _gate = new object();
        private ICanonicalControlExecutionSink _sink;

        public void Bind(ICanonicalControlExecutionSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            lock (_gate)
            {
                if (_sink != null)
                    throw new InvalidOperationException(
                        "Canonical control execution is already bound.");
                _sink = sink;
            }
        }

        public IDisposable BindTemporary(
            ICanonicalControlExecutionSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            lock (_gate)
            {
                if (_sink != null)
                    throw new InvalidOperationException(
                        "Canonical control execution is already bound.");
                _sink = sink;
                return new TemporaryBinding(this, sink);
            }
        }

        internal CommandExecutionResult ExecuteCut(
            CanonicalCutPayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
                return RequireBound().ExecuteCut(payload, context);
        }

        internal CommandExecutionResult ExecuteRestore(
            CanonicalRestorePayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
                return RequireBound().ExecuteRestore(payload, context);
        }

        internal CommandExecutionResult ExecuteJoinPoint(
            CanonicalJoinPointPayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
                return RequireBound().ExecuteJoinPoint(payload, context);
        }

        /// <summary>
        /// Unbinds the permanent sink installed by <see cref="Bind"/>, which
        /// otherwise outlived its session: the next host's authority coordinator
        /// found the slot still bound and its assembly failed closed.
        /// </summary>
        public void ReleaseExact(ICanonicalControlExecutionSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            lock (_gate)
            {
                // A temporary binding may already have taken and returned the
                // slot; only the sink that still owns it clears it.
                if (!ReferenceEquals(_sink, sink)) return;
                _sink = null;
            }
        }

        private ICanonicalControlExecutionSink RequireBound()
            => _sink ?? throw new InvalidOperationException(
                "Canonical control execution is not bound to the host coordinator.");

        private void ReleaseTemporary(
            ICanonicalControlExecutionSink sink)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_sink, sink))
                    throw new InvalidOperationException(
                        "Only the exact temporary control sink may be released.");
                _sink = null;
            }
        }

        private sealed class TemporaryBinding : IDisposable
        {
            private CanonicalControlExecutionSlot _owner;
            private ICanonicalControlExecutionSink _sink;

            internal TemporaryBinding(
                CanonicalControlExecutionSlot owner,
                ICanonicalControlExecutionSink sink)
            {
                _owner = owner;
                _sink = sink;
            }

            public void Dispose()
            {
                CanonicalControlExecutionSlot owner = _owner;
                if (owner == null) return;
                ICanonicalControlExecutionSink sink = _sink;
                owner.ReleaseTemporary(sink);
                _owner = null;
                _sink = null;
            }
        }
    }

    public sealed class CanonicalControlRegistrationSource
    {
        private readonly CanonicalControlExecutionSlot _slot;

        public CanonicalControlRegistrationSource(
            CanonicalControlExecutionSlot slot)
            => _slot = slot ?? throw new ArgumentNullException(nameof(slot));

        public void Register(SyncRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.Add(Create(
                ControlCommandContracts.CutRegistrationId,
                ControlCommandContracts.CutKind,
                ControlCommandContracts.CutHandlerId,
                ControlCommandContracts.CutExecutionSchemaId,
                new CanonicalCutPayloadCodec(),
                new CutExecutor(_slot)));
            builder.Add(Create(
                ControlCommandContracts.RestoreRegistrationId,
                ControlCommandContracts.RestoreKind,
                ControlCommandContracts.RestoreHandlerId,
                ControlCommandContracts.RestoreExecutionSchemaId,
                new CanonicalRestorePayloadCodec(),
                new RestoreExecutor(_slot)));
            builder.Add(Create(
                ControlCommandContracts.JoinPointRegistrationId,
                ControlCommandContracts.JoinPointKind,
                ControlCommandContracts.JoinPointHandlerId,
                ControlCommandContracts.JoinPointExecutionSchemaId,
                new CanonicalJoinPointPayloadCodec(),
                new JoinPointExecutor(_slot)));
        }

        private static ISyncRegistration Create<TPayload>(
            RegistryId id,
            CommandKind kind,
            string handlerId,
            string executionSchemaId,
            ICommandPayloadCodec<TPayload> codec,
            ITypedCommandExecutor<TPayload, CanonicalControlTarget> executor)
            where TPayload : ICommandPayload
        {
            var descriptor = new SyncCommandDescriptor(
                handlerId,
                executionSchemaId,
                "control.binding.p13.v1/" + handlerId);
            var binding = new SyncHandlerBinding<TPayload, CanonicalControlTarget>(
                AuthorityPolicy.ControlPlane,
                new SyncPayloadBinding<TPayload>(
                    new SyncCodecBinding<TPayload>(
                        "control.payload.p13.v1/" + handlerId,
                        codec)),
                new SyncExecutionBinding<TPayload, CanonicalControlTarget>(
                    new SyncTargetBinding<TPayload, CanonicalControlTarget>(
                        "control.target.global.p13.v1/" + handlerId,
                        new GlobalResolver<TPayload>()),
                    new SyncExecutorBinding<TPayload, CanonicalControlTarget>(
                        "control.executor.p13.v1/" + handlerId,
                        executor)));
            return new SyncRegistration<TPayload, CanonicalControlTarget>(
                new SyncRegistrationIdentity(id, kind, CommandScope.Global),
                descriptor,
                binding);
        }

        private sealed class CanonicalControlTarget : IResolvedSyncTarget
        {
            public SyncTargetId TargetId { get; }

            internal CanonicalControlTarget(SyncTargetId targetId)
                => TargetId = targetId;
        }

        private sealed class GlobalResolver<TPayload>
            : ISyncTargetResolver<TPayload, CanonicalControlTarget>
            where TPayload : ICommandPayload
        {
            public bool TryResolve(
                TPayload payload,
                SyncTargetId target,
                out CanonicalControlTarget resolvedTarget,
                out TargetResolutionFailure failure)
            {
                if (target == null || !target.Equals(SyncTargetId.Global()))
                {
                    resolvedTarget = null;
                    failure = TargetResolutionFailure.ScopeMismatch;
                    return false;
                }
                resolvedTarget = new CanonicalControlTarget(target);
                failure = TargetResolutionFailure.None;
                return true;
            }
        }

        private sealed class CutExecutor
            : ITypedCommandExecutor<CanonicalCutPayload, CanonicalControlTarget>
        {
            private readonly CanonicalControlExecutionSlot _slot;
            internal CutExecutor(CanonicalControlExecutionSlot slot) => _slot = slot;

            public CommandExecutionResult Execute(
                CanonicalCutPayload payload,
                CanonicalControlTarget resolvedTarget,
                CommandExecutionContext context)
                => _slot.ExecuteCut(payload, context);
        }

        private sealed class RestoreExecutor
            : ITypedCommandExecutor<CanonicalRestorePayload, CanonicalControlTarget>
        {
            private readonly CanonicalControlExecutionSlot _slot;
            internal RestoreExecutor(CanonicalControlExecutionSlot slot) => _slot = slot;

            public CommandExecutionResult Execute(
                CanonicalRestorePayload payload,
                CanonicalControlTarget resolvedTarget,
                CommandExecutionContext context)
                => _slot.ExecuteRestore(payload, context);
        }

        private sealed class JoinPointExecutor
            : ITypedCommandExecutor<CanonicalJoinPointPayload, CanonicalControlTarget>
        {
            private readonly CanonicalControlExecutionSlot _slot;
            internal JoinPointExecutor(CanonicalControlExecutionSlot slot)
                => _slot = slot;

            public CommandExecutionResult Execute(
                CanonicalJoinPointPayload payload,
                CanonicalControlTarget resolvedTarget,
                CommandExecutionContext context)
                => _slot.ExecuteJoinPoint(payload, context);
        }
    }
}
