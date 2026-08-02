using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public enum LifecycleState
    {
        Allocated = 1,
        Bound = 2,
        Retired = 3,
        Tombstoned = 4
    }

    public sealed class LifecycleRegistry
        : IIdentityLookup,
            IEntityLifecycleOperationLookup,
            IEntityIdentityReservationLifecycleObserver
    {
        private sealed class Entry
        {
            public EntityLifecycleIdentity Identity { get; }
            public ExpectedBindingDescriptor ExpectedBinding { get; }
            public LifecycleState State { get; set; }
            public bool RequiresNativeRestoreBinding { get; set; }

            public Entry(
                EntityLifecycleIdentity identity,
                ExpectedBindingDescriptor expectedBinding)
            {
                Identity = identity;
                ExpectedBinding = expectedBinding;
                State = LifecycleState.Allocated;
            }
        }

        private readonly EntityIdAllocator _allocator;
        private readonly ILifecycleEventSink _eventSink;
        private readonly Dictionary<long, Entry> _entries = new();
        private bool _poisoned;

        public LifecycleRegistry(
            EntityIdAllocator allocator,
            ILifecycleEventSink eventSink)
        {
            _allocator = allocator ?? throw new ArgumentNullException(nameof(allocator));
            _eventSink = eventSink ?? throw new ArgumentNullException(nameof(eventSink));
        }

        public IEntityIdentityReservationPort CreateIdentityReservationPort()
        {
            RequireOperational();
            return new EntityIdentityReservationPort(_allocator, this);
        }

        void IEntityIdentityReservationLifecycleObserver.OnAbortBeforePublication(
            IReadOnlyList<EntityLifecycleIdentity> identities)
        {
            try
            {
                RequireReservationIdentities(identities);
                foreach (EntityLifecycleIdentity identity in identities)
                {
                    if (_entries.ContainsKey(identity.NetId))
                        throw new InvalidOperationException(
                            "An unpublished identity was admitted before reservation abort.");
                }
            }
            catch
            {
                _poisoned = true;
                throw;
            }
        }

        void IEntityIdentityReservationLifecycleObserver.OnCommitAfterJournalAppend(
            IReadOnlyList<EntityLifecycleIdentity> identities)
        {
            try
            {
                RequireOperational();
                RequireReservationIdentities(identities);
                foreach (EntityLifecycleIdentity identity in identities)
                {
                    if (_entries.ContainsKey(identity.NetId))
                        throw new InvalidOperationException(
                            "A reserved identity conflicts with an admitted lifecycle.");
                }
                foreach (EntityLifecycleIdentity identity in identities)
                    AdmitCreation(identity);
            }
            catch
            {
                _poisoned = true;
                throw;
            }
        }

        void IEntityIdentityReservationLifecycleObserver.OnPoisonAfterPublicationFailure(
            IReadOnlyList<EntityLifecycleIdentity> identities)
        {
            _poisoned = true;
            RequireReservationIdentities(identities);
        }

        public bool Admit(EntityLifecycleIdentity identity)
        {
            RequireOperational();
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (_entries.TryGetValue(identity.NetId, out Entry existing))
            {
                if (!existing.Identity.Equals(identity))
                    throw new InvalidOperationException("Entity lifecycle identity conflicts with existing admission.");
                return false;
            }
            _entries.Add(identity.NetId, NewEntry(identity));
            try
            {
                _eventSink.Record(new LifecycleEvent(
                    LifecycleEventKind.Admitted, identity));
            }
            catch
            {
                _entries.Remove(identity.NetId);
                throw;
            }
            return true;
        }

        public bool AdmitCreation(EntityLifecycleIdentity identity)
        {
            bool admitted = Admit(identity);
            Entry entry = Require(identity);
            if (entry.State != LifecycleState.Allocated
                || entry.RequiresNativeRestoreBinding)
                throw new InvalidOperationException(
                    "Creation identity is not awaiting command-time materialization.");
            return admitted;
        }

        public void Bind(
            EntityLifecycleIdentity identity,
            ExpectedBindingDescriptor observedBinding)
        {
            RequireOperational();
            Entry entry = Require(identity);
            RequireExactBinding(entry, observedBinding);
            if (entry.State != LifecycleState.Allocated)
                throw new InvalidOperationException(
                    "Only an allocated lifecycle can be bound.");
            if (entry.RequiresNativeRestoreBinding)
                throw new InvalidOperationException(
                    "A restored lifecycle requires BindAfterNativeRestore.");
            entry.State = LifecycleState.Bound;
            _eventSink.Record(new LifecycleEvent(LifecycleEventKind.Bound, identity));
        }

        public void BindAfterNativeRestore(
            EntityLifecycleIdentity identity,
            ExpectedBindingDescriptor observedBinding)
        {
            RequireOperational();
            Entry entry = Require(identity);
            RequireExactBinding(entry, observedBinding);
            if (entry.State != LifecycleState.Allocated
                || !entry.RequiresNativeRestoreBinding)
                throw new InvalidOperationException(
                    "Lifecycle is not awaiting native restore binding.");
            entry.RequiresNativeRestoreBinding = false;
            entry.State = LifecycleState.Bound;
            _eventSink.Record(new LifecycleEvent(LifecycleEventKind.Bound, identity));
        }

        public void RollbackUnboundAdmission(EntityLifecycleIdentity identity)
        {
            RequireOperational();
            Entry entry = Require(identity);
            if (entry.State != LifecycleState.Allocated
                || entry.RequiresNativeRestoreBinding)
                throw new InvalidOperationException(
                    "Only a new unbound admission can be rolled back.");
            _entries.Remove(identity.NetId);
        }

        public bool BeginNativeCleanup(EntityLifecycleIdentity identity)
        {
            RequireOperational();
            Entry entry = Require(identity);
            if (entry.State == LifecycleState.Retired
                || entry.State == LifecycleState.Tombstoned)
                return false;
            if (entry.State != LifecycleState.Bound)
                throw new InvalidOperationException(
                    "Only a bound lifecycle can begin native cleanup.");
            entry.State = LifecycleState.Retired;
            _eventSink.Record(new LifecycleEvent(
                LifecycleEventKind.Retired, identity));
            return true;
        }

        public bool CompleteNativeCleanup(EntityLifecycleIdentity identity)
        {
            RequireOperational();
            Entry entry = Require(identity);
            if (entry.State == LifecycleState.Tombstoned)
                return false;
            if (entry.State != LifecycleState.Retired)
                throw new InvalidOperationException(
                    "Native cleanup must begin before it can complete.");
            entry.State = LifecycleState.Tombstoned;
            _eventSink.Record(new LifecycleEvent(
                LifecycleEventKind.Tombstoned, identity));
            return true;
        }

        public void Retire(EntityLifecycleIdentity identity)
        {
            RequireOperational();
            Entry entry = Require(identity);
            if (entry.State != LifecycleState.Bound)
                throw new InvalidOperationException(
                    "Only a bound lifecycle can be retired.");
            entry.State = LifecycleState.Retired;
            _eventSink.Record(new LifecycleEvent(LifecycleEventKind.Retired, identity));
        }

        public void Tombstone(EntityLifecycleIdentity identity)
        {
            RequireOperational();
            Entry entry = Require(identity);
            if (entry.State != LifecycleState.Retired)
                throw new InvalidOperationException("Lifecycle must be retired before tombstoning.");
            entry.State = LifecycleState.Tombstoned;
            _eventSink.Record(new LifecycleEvent(LifecycleEventKind.Tombstoned, identity));
        }

        public LifecycleRegistrySnapshot CaptureSnapshot()
        {
            RequireOperational();
            return new(
                LifecycleRegistrySnapshot.CurrentSchemaVersion,
                _allocator.Capture(),
                _entries.Values.Select(entry =>
                    new LifecycleSnapshotEntry(
                        entry.Identity, entry.State, entry.ExpectedBinding)));
        }

        public void RestoreSnapshot(LifecycleRegistrySnapshot snapshot)
        {
            RequireOperational();
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            _allocator.Restore(snapshot.Allocator);
            _entries.Clear();
            foreach (LifecycleSnapshotEntry item in snapshot.Entries)
            {
                var entry = new Entry(item.Identity, item.ExpectedBinding)
                {
                    State = item.State == LifecycleState.Bound
                        ? LifecycleState.Allocated
                        : item.State,
                    RequiresNativeRestoreBinding = item.State == LifecycleState.Bound
                };
                _entries.Add(item.Identity.NetId, entry);
            }
            _eventSink.Record(new LifecycleEvent(LifecycleEventKind.Reset, null));
        }

        public void Reset(EntityIdAllocatorSnapshot allocatorSnapshot)
        {
            if (allocatorSnapshot == null)
                throw new ArgumentNullException(nameof(allocatorSnapshot));
            _allocator.ResetAfterTerminal(allocatorSnapshot);
            _entries.Clear();
            _poisoned = false;
            _eventSink.Record(new LifecycleEvent(LifecycleEventKind.Reset, null));
        }

        internal void PoisonAfterNativeSideEffect(
            EntityLifecycleIdentity identity)
        {
            Require(identity);
            try
            {
                _allocator.PoisonAfterNativeSideEffect();
            }
            finally
            {
                _poisoned = true;
            }
        }

        public bool TryGetBindingExpectation(
            long netId,
            out EntityLifecycleIdentity identity,
            out ExpectedBindingDescriptor expectedBinding,
            out bool requiresNativeRestoreBinding)
        {
            RequireOperational();
            if (!_entries.TryGetValue(netId, out Entry entry))
            {
                identity = null;
                expectedBinding = null;
                requiresNativeRestoreBinding = false;
                return false;
            }
            identity = entry.Identity;
            expectedBinding = entry.ExpectedBinding;
            requiresNativeRestoreBinding = entry.RequiresNativeRestoreBinding;
            return true;
        }

        public IdentityLookupResult Lookup(SyncTargetId target)
        {
            RequireOperational();
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (target.Scope != CommandScope.Entity && target.Scope != CommandScope.Building)
                return IdentityLookupResult.Failure(IdentityLookupStatus.ScopeMismatch);
            if (!_entries.TryGetValue(target.NetId, out Entry entry))
                return IdentityLookupResult.Failure(IdentityLookupStatus.Missing);
            if (entry.Identity.Revision != target.LifecycleRevision
                || entry.Identity.Descriptor.WorldId != target.WorldId
                || entry.Identity.Descriptor.PrefabHash != target.PrefabHash)
                return IdentityLookupResult.Failure(
                    IdentityLookupStatus.RevisionMismatch, entry.Identity);
            if (entry.State == LifecycleState.Tombstoned)
                return IdentityLookupResult.Failure(IdentityLookupStatus.Tombstoned, entry.Identity);
            return entry.State == LifecycleState.Bound
                ? IdentityLookupResult.Found(entry.Identity)
                : IdentityLookupResult.Failure(IdentityLookupStatus.Missing, entry.Identity);
        }

        public IdentityLookupResult Lookup(
            EntityLifecycleOperation operation,
            SyncTargetId target)
        {
            RequireOperational();
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (target.Scope != CommandScope.Entity
                && target.Scope != CommandScope.Building)
                return IdentityLookupResult.Failure(IdentityLookupStatus.ScopeMismatch);
            if (!_entries.TryGetValue(target.NetId, out Entry entry))
                return IdentityLookupResult.Failure(IdentityLookupStatus.Missing);
            if (entry.Identity.Revision != target.LifecycleRevision
                || entry.Identity.Descriptor.WorldId != target.WorldId
                || entry.Identity.Descriptor.PrefabHash != target.PrefabHash)
                return IdentityLookupResult.Failure(
                    IdentityLookupStatus.RevisionMismatch, entry.Identity);
            if (entry.State == LifecycleState.Tombstoned)
                return IdentityLookupResult.Failure(
                    IdentityLookupStatus.Tombstoned, entry.Identity);
            if (operation == EntityLifecycleOperation.BindExisting)
            {
                if (!entry.RequiresNativeRestoreBinding
                    || entry.State != LifecycleState.Allocated)
                    return IdentityLookupResult.Failure(
                        IdentityLookupStatus.Missing, entry.Identity);
            }
            else if (operation == EntityLifecycleOperation.ApplyState
                || operation == EntityLifecycleOperation.Tombstone)
            {
                if (entry.State != LifecycleState.Bound)
                    return IdentityLookupResult.Failure(
                        IdentityLookupStatus.Missing, entry.Identity);
            }
            else
            {
                return IdentityLookupResult.Failure(
                    IdentityLookupStatus.Missing, entry.Identity);
            }
            return IdentityLookupResult.Found(entry.Identity);
        }

        private static Entry NewEntry(EntityLifecycleIdentity identity)
            => new(identity, new ExpectedBindingDescriptor(identity));

        private static void RequireReservationIdentities(
            IReadOnlyList<EntityLifecycleIdentity> identities)
        {
            if (identities == null)
                throw new ArgumentNullException(nameof(identities));
            if (identities.Count == 0)
                throw new InvalidOperationException(
                    "An entity identity reservation must contain at least one identity.");
            for (int index = 0; index < identities.Count; index++)
            {
                if (identities[index] == null)
                    throw new InvalidOperationException(
                        "An entity identity reservation contains a null identity.");
            }
        }

        private static void RequireExactBinding(
            Entry entry,
            ExpectedBindingDescriptor observedBinding)
        {
            if (observedBinding == null)
                throw new ArgumentNullException(nameof(observedBinding));
            if (!entry.ExpectedBinding.Equals(observedBinding))
                throw new InvalidOperationException(
                    "Native binding descriptor does not exactly match the admitted lifecycle.");
        }

        private Entry Require(EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (!_entries.TryGetValue(identity.NetId, out Entry entry)
                || !entry.Identity.Equals(identity))
                throw new InvalidOperationException("Entity lifecycle identity is not admitted.");
            return entry;
        }

        private void RequireOperational()
        {
            if (_poisoned)
                throw new InvalidOperationException(
                    "Entity lifecycle registry is poisoned for the active generation.");
        }
    }
}
