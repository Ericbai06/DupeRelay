using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    /// <summary>
    /// The contexts in which this process is allowed to mutate native game
    /// state.
    /// </summary>
    /// <remarks>
    /// There is exactly one, and it is deliberate. A second kind --
    /// <c>LoadApplication</c>, entered through a <c>NativeMutationGate.EnterLoad</c>
    /// -- was declared alongside it and never produced by anything, which left
    /// the <c>CommandExecution | LoadApplication</c> masks on the entity
    /// materializers half-dead and suggested a load-time mutation path that does
    /// not exist. It does not exist because a restore does not materialize
    /// anything: the joiner's world comes back through the game's own save
    /// loader, and ProductionLifecycleSnapshotRestorePort re-binds the
    /// identities that loader hands back. The entity materializers and the
    /// destruction coordinator are reachable only through
    /// <see cref="NativeMutationCommandExecutor"/>, which is command execution
    /// by construction -- the rwmt rule that native effects are a consequence
    /// of executing a canonical command and of nothing else.
    ///
    /// Reintroducing a load context means reintroducing its entry point in the
    /// same change. NativeMutationAdmissionContractTests refuses a kind that
    /// nothing can enter.
    /// </remarks>
    public enum NativeMutationContextKind
    {
        CommandExecution = 1
    }

    [Flags]
    public enum NativeMutationAdmission
    {
        None = 0,
        CommandExecution = 1
    }

    public abstract class NativeMutationContext
    {
        public NativeMutationContextKind Kind { get; }

        protected NativeMutationContext(NativeMutationContextKind kind)
        {
            Kind = kind;
        }
    }

    public sealed class ExecutionMutationContext : NativeMutationContext
    {
        public CommandExecutionContext CommandContext { get; }

        public ExecutionMutationContext(CommandExecutionContext commandContext)
            : base(NativeMutationContextKind.CommandExecution)
        {
            CommandContext = commandContext
                ?? throw new ArgumentNullException(nameof(commandContext));
        }
    }

    public sealed class NativeMutationGate
    {
        private readonly Stack<NativeMutationContext> _contexts = new();

        public NativeMutationContext Current
            => _contexts.Count == 0 ? null : _contexts.Peek();

        public IDisposable EnterExecution(CommandExecutionContext context)
            => Enter(new ExecutionMutationContext(context));

        public void Require(NativeMutationAdmission admission, string operation)
        {
            NativeMutationContext current = Current;
            NativeMutationAdmission actual = current?.Kind switch
            {
                NativeMutationContextKind.CommandExecution => NativeMutationAdmission.CommandExecution,
                _ => NativeMutationAdmission.None
            };
            if (actual == NativeMutationAdmission.None || (admission & actual) == 0)
                throw new InvalidOperationException(
                    $"Native mutation '{operation}' is not admitted in context "
                    + $"'{current?.Kind.ToString() ?? "none"}'.");
        }

        private IDisposable Enter(NativeMutationContext context)
        {
            _contexts.Push(context);
            return new Scope(this, context);
        }

        private sealed class Scope : IDisposable
        {
            private NativeMutationGate _owner;
            private readonly NativeMutationContext _context;

            public Scope(NativeMutationGate owner, NativeMutationContext context)
            {
                _owner = owner;
                _context = context;
            }

            public void Dispose()
            {
                if (_owner == null)
                    return;
                if (_owner._contexts.Count == 0 || !ReferenceEquals(_owner._contexts.Peek(), _context))
                    throw new InvalidOperationException("Native mutation contexts must exit in stack order.");
                _owner._contexts.Pop();
                _owner = null;
            }
        }
    }
}
