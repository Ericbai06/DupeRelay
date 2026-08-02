using System;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public sealed class NativeMutationCommandExecutor<TPayload, TTarget>
        : ITypedCommandExecutor<TPayload, TTarget>
        where TPayload : ICommandPayload
        where TTarget : IResolvedSyncTarget
    {
        private readonly NativeMutationGate _gate;
        private readonly ITypedCommandExecutor<TPayload, TTarget> _inner;

        public NativeMutationCommandExecutor(
            NativeMutationGate gate,
            ITypedCommandExecutor<TPayload, TTarget> inner)
        {
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public CommandExecutionResult Execute(
            TPayload payload,
            TTarget resolvedTarget,
            CommandExecutionContext context)
        {
            using (_gate.EnterExecution(
                context ?? throw new ArgumentNullException(nameof(context))))
            {
                return _inner.Execute(payload, resolvedTarget, context);
            }
        }
    }
}
