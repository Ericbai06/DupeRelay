using System;
using System.Collections.Generic;

namespace OniAgentMcp
{
    internal static class NativeInputDispatch
    {
        internal static (List<string> Bound, List<string> Unbound) Partition<TAction>(
            IReadOnlyDictionary<string, TAction> allowed, Func<TAction, bool> isBound)
        {
            var bound = new List<string>();
            var unbound = new List<string>();
            foreach (var action in allowed)
                (isBound(action.Value) ? bound : unbound).Add(action.Key);
            bound.Sort(StringComparer.Ordinal);
            unbound.Sort(StringComparer.Ordinal);
            return (bound, unbound);
        }

        internal static void Press<TAction>(TAction action, Func<TAction, bool> isBound,
            Func<TAction, bool> isActive, System.Action<TAction, bool> queue)
        {
            if (!isBound(action))
                throw new BridgeException("input_unbound", "The requested action has no current native keyboard binding; no input was queued or sent.", false, false);
            if (isActive(action))
                throw new BridgeException("input_busy", "The requested action is already held by another input source. Release it before issuing a shortcut.", false, false);
            queue(action, true);
            queue(action, false);
        }
    }
}
