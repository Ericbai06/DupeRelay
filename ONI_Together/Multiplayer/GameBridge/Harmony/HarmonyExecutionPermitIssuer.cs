using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Harmony
{
    public interface IHarmonyExecutionPermitIssuer
    {
        IDisposable PermitExecution(HarmonyIngressBinding ingress);
        IDisposable PermitExecution(
            HarmonyIngressBinding ingress,
            IReadOnlyList<HarmonyIngressBinding> nestedIngresses);
    }

    public sealed class HarmonyExecutionPermitIssuer : IHarmonyExecutionPermitIssuer
    {
        private readonly HashSet<HarmonyIngressBinding> _bindings;
        private readonly NativeMutationGate _mutationGate;
        private HarmonyExecutionPermit _activePermit;

        public HarmonyExecutionPermitIssuer(
            IEnumerable<HarmonyIngressBinding> bindings,
            NativeMutationGate mutationGate)
        {
            if (bindings == null)
                throw new ArgumentNullException(nameof(bindings));
            _bindings = new HashSet<HarmonyIngressBinding>(bindings);
            if (_bindings.Count == 0 || _bindings.Contains(null))
                throw new ArgumentException(
                    "At least one exact Harmony ingress binding is required.",
                    nameof(bindings));
            _mutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        internal NativeMutationContext CurrentContext => _mutationGate.Current;
        internal bool HasExecutionPermitForIngress(string targetId)
            => _activePermit != null && _activePermit.TargetId == targetId;

        public IDisposable PermitExecution(HarmonyIngressBinding ingress)
            => PermitExecution(ingress, Array.Empty<HarmonyIngressBinding>());

        public IDisposable PermitExecution(
            HarmonyIngressBinding ingress,
            IReadOnlyList<HarmonyIngressBinding> nestedIngresses)
        {
            RequireKnown(ingress);
            if (nestedIngresses == null)
                throw new ArgumentNullException(nameof(nestedIngresses));
            var nestedBindings = new HashSet<HarmonyIngressBinding>();
            foreach (HarmonyIngressBinding nested in nestedIngresses)
            {
                RequireKnown(nested);
                if (ReferenceEquals(ingress, nested) || !nestedBindings.Add(nested))
                    throw new ArgumentException(
                        "Nested Harmony ingresses must be distinct from each other and the root.",
                        nameof(nestedIngresses));
            }
            if (_activePermit != null)
                throw new InvalidOperationException(
                    "A Harmony execution permit is already active.");
            if (_mutationGate.Current is not ExecutionMutationContext execution)
                throw new InvalidOperationException(
                    "Harmony execution permits require an active command execution context.");
            CommandExecutionContext context = execution.CommandContext;
            if (!ingress.AllowsExecution(context.Command.RegistryId))
                throw new InvalidOperationException(
                    "The active command cannot authorize this Harmony ingress route.");
            var permit = new HarmonyExecutionPermit(this, ingress, nestedBindings, context);
            _activePermit = permit;
            return permit;
        }

        internal void AuthorizeExecution(
            HarmonyIngressBinding ingress,
            CommandExecutionContext context)
        {
            RequireKnown(ingress);
            HarmonyExecutionPermit permit = _activePermit
                ?? throw new InvalidOperationException(
                    "Command execution entered Harmony without an exact ingress permit.");
            permit.Consume(ingress, context);
        }

        private void RequireKnown(HarmonyIngressBinding ingress)
        {
            if (ingress == null)
                throw new ArgumentNullException(nameof(ingress));
            if (!_bindings.Contains(ingress))
                throw new InvalidOperationException(
                    "Harmony ingress binding was not issued by the frozen Native catalog.");
        }

        private sealed class HarmonyExecutionPermit : IDisposable
        {
            private HarmonyExecutionPermitIssuer _owner;
            private readonly HarmonyIngressBinding _ingress;
            private readonly HashSet<HarmonyIngressBinding> _nestedIngresses;
            private readonly CommandExecutionContext _context;
            private readonly CanonicalEpochGeneration _generation;
            private readonly long _tick;
            private readonly long _sequence;
            private readonly int _threadId;
            private bool _consumed;

            internal HarmonyExecutionPermit(
                HarmonyExecutionPermitIssuer owner,
                HarmonyIngressBinding ingress,
                HashSet<HarmonyIngressBinding> nestedIngresses,
                CommandExecutionContext context)
            {
                _owner = owner;
                _ingress = ingress;
                _nestedIngresses = nestedIngresses;
                _context = context;
                _generation = context.Command.CanonicalGeneration;
                _tick = context.Tick;
                _sequence = context.Sequence;
                _threadId = Environment.CurrentManagedThreadId;
            }

            internal string TargetId => _ingress.TargetId;

            internal void Consume(
                HarmonyIngressBinding ingress,
                CommandExecutionContext context)
            {
                RequireThread();
                if (!ReferenceEquals(_context, context)
                    || _generation != context.Command.CanonicalGeneration
                    || _tick != context.Tick
                    || _sequence != context.Sequence
                    || !_ingress.AllowsExecution(context.Command.RegistryId))
                    throw new InvalidOperationException(
                        "Harmony execution permit does not match the active ingress context.");
                // A tool can synchronously trigger a building callback for every
                // matching object in the cell. These declared effects belong to
                // the already authorized root command and do not consume it again.
                if (_consumed && _nestedIngresses.Contains(ingress))
                    return;
                if (_consumed)
                    throw new InvalidOperationException(
                        "A Harmony execution permit can authorize only one root ingress call.");
                if (!ReferenceEquals(_ingress, ingress)
                    || _ingress.Descriptor.BindingKey != ingress.Descriptor.BindingKey)
                    throw new InvalidOperationException(
                        "Harmony execution permit must enter its exact root before nested ingresses.");
                _consumed = true;
            }

            public void Dispose()
            {
                RequireThread();
                if (_owner == null)
                    return;
                if (!ReferenceEquals(_owner._activePermit, this))
                    throw new InvalidOperationException(
                        "Harmony execution permits must exit in stack order.");
                _owner._activePermit = null;
                _owner = null;
                if (!_consumed)
                    throw new InvalidOperationException(
                        "Harmony execution permit exited without entering its exact target.");
            }

            private void RequireThread()
            {
                if (_threadId != Environment.CurrentManagedThreadId)
                    throw new InvalidOperationException(
                        "Harmony execution permits cannot move between threads.");
            }
        }
    }
}
