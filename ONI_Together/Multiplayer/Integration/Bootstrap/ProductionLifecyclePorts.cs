using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class ProductionLifecycleEventLedger : ILifecycleEventSink
    {
        private readonly object _gate = new object();
        private readonly Dictionary<long, LifecycleEvent> _states = new();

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
                    out LifecycleEvent prior);
                bool nextRevision = exists && prior.Kind == LifecycleEventKind.Tombstoned
                    && prior.Identity.Descriptor.Family == EntityFamily.Building
                    && identity.Descriptor.Family == EntityFamily.Building
                    && prior.Identity.Revision < long.MaxValue
                    && identity.Revision == prior.Identity.Revision + 1
                    && identity.Descriptor.WorldId == prior.Identity.Descriptor.WorldId
                    && identity.Descriptor.PrefabHash != prior.Identity.Descriptor.PrefabHash
                    && lifecycleEvent.Kind == LifecycleEventKind.Admitted;
                if (!nextRevision && (exists && !prior.Identity.Equals(identity)
                    || !IsNext(exists, prior?.Kind ?? default, lifecycleEvent.Kind)))
                    throw new InvalidOperationException(
                        "Lifecycle event order conflicts with the production ledger.");
                // Only the latest revision is retained; history does not grow per rebuild.
                _states[identity.NetId] = lifecycleEvent;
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
