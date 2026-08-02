using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public enum NativeMutationContextKind
    {
        CommandExecution = 1,
        LoadApplication = 2,
        Presentation = 3
    }

    [Flags]
    public enum NativeMutationAdmission
    {
        None = 0,
        CommandExecution = 1,
        LoadApplication = 2,
        Presentation = 4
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

    public sealed class LoadApplicationContext : NativeMutationContext
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public string LoadId { get; }

        public LoadApplicationContext(
            CanonicalEpochGeneration canonicalGeneration,
            string loadId)
            : base(NativeMutationContextKind.LoadApplication)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (string.IsNullOrWhiteSpace(loadId))
                throw new ArgumentException("Load id is required.", nameof(loadId));
            CanonicalGeneration = canonicalGeneration;
            LoadId = loadId;
        }
    }

    public sealed class PresentationMutationContext : NativeMutationContext
    {
        public string OperationId { get; }

        public PresentationMutationContext(string operationId)
            : base(NativeMutationContextKind.Presentation)
        {
            if (string.IsNullOrWhiteSpace(operationId))
                throw new ArgumentException("Presentation operation id is required.", nameof(operationId));
            OperationId = operationId;
        }
    }

    public sealed class NativeMutationGate
    {
        private readonly Stack<NativeMutationContext> _contexts = new();

        public NativeMutationContext Current
            => _contexts.Count == 0 ? null : _contexts.Peek();

        public IDisposable EnterExecution(CommandExecutionContext context)
            => Enter(new ExecutionMutationContext(context));

        public IDisposable EnterLoad(LoadApplicationContext context)
            => Enter(context ?? throw new ArgumentNullException(nameof(context)));

        public IDisposable EnterPresentation(PresentationMutationContext context)
            => Enter(context ?? throw new ArgumentNullException(nameof(context)));

        public void Require(NativeMutationAdmission admission, string operation)
        {
            NativeMutationContext current = Current;
            NativeMutationAdmission actual = current?.Kind switch
            {
                NativeMutationContextKind.CommandExecution => NativeMutationAdmission.CommandExecution,
                NativeMutationContextKind.LoadApplication => NativeMutationAdmission.LoadApplication,
                NativeMutationContextKind.Presentation => NativeMutationAdmission.Presentation,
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
