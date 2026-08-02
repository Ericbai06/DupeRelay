using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class ProductionLifecycleEventLedger : ILifecycleEventSink
    {
        private readonly object _gate = new object();
        private readonly Dictionary<long, LifecycleEventKind> _states = new();

        public void Record(LifecycleEvent lifecycleEvent)
        {
            if (lifecycleEvent == null)
                throw new ArgumentNullException(nameof(lifecycleEvent));
            lock (_gate)
            {
                if (lifecycleEvent.Kind == LifecycleEventKind.Reset)
                {
                    _states.Clear();
                    return;
                }
                EntityLifecycleIdentity identity = lifecycleEvent.Identity;
                bool exists = _states.TryGetValue(
                    identity.NetId,
                    out LifecycleEventKind current);
                if (!IsNext(exists, current, lifecycleEvent.Kind))
                    throw new InvalidOperationException(
                        "Lifecycle event order conflicts with the production ledger.");
                _states[identity.NetId] = lifecycleEvent.Kind;
            }
        }

        private static bool IsNext(
            bool exists,
            LifecycleEventKind current,
            LifecycleEventKind next)
            => !exists && (next is LifecycleEventKind.Allocated
                    or LifecycleEventKind.Admitted)
                || exists && (current is LifecycleEventKind.Allocated
                    or LifecycleEventKind.Admitted)
                    && next == LifecycleEventKind.Bound
                || exists && current == LifecycleEventKind.Bound
                    && next == LifecycleEventKind.Retired
                || exists && current == LifecycleEventKind.Retired
                    && next == LifecycleEventKind.Tombstoned;
    }

    public sealed class ProductionNativeLifecycleObservationSink
        : INativeLifecycleObservationSink
    {
        private readonly object _gate = new object();
        private readonly LifecycleRegistry _lifecycles;

        public ProductionNativeLifecycleObservationSink(
            LifecycleRegistry lifecycles)
        {
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
        }

        public void Record(NativeLifecycleObservation observation)
        {
            if (observation == null)
                throw new ArgumentNullException(nameof(observation));
            lock (_gate)
            {
                if (!_lifecycles.TryGetBindingExpectation(
                        observation.NetId,
                        out EntityLifecycleIdentity identity,
                        out ExpectedBindingDescriptor expected,
                        out _)
                    || identity.Revision != observation.Revision
                    || expected.WorldId != observation.WorldId
                    || expected.PrefabHash != observation.PrefabHash)
                    throw new InvalidOperationException(
                        "Native lifecycle observation is not an exact admitted identity.");
            }
        }
    }
}
