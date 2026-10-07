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
        private bool _snapshotAuthority;

        /// <summary>
        /// True while a canonical snapshot is the only word on which ids exist.
        /// </summary>
        /// <remarks>
        /// The two loads a session performs read the same kind of bytes and
        /// mean opposite things by an id they find in them. A joiner restores
        /// this registry from the host's snapshot before the world loads, so
        /// the snapshot is the whole truth and an id it does not list is scrap.
        /// A host opening a colony has an empty registry and only the save to
        /// go on, so the same id is the colony's own history and taking it back
        /// is what keeps an entity addressable across sessions.
        /// </remarks>
        public bool IsSnapshotAuthoritative
        {
            get { return _snapshotAuthority; }
        }

        public void BeginSnapshotAuthority()
        {
            if (_snapshotAuthority)
                throw new InvalidOperationException(
                    "Snapshot authority over the lifecycle registry is already held.");
            _snapshotAuthority = true;
        }

        public void EndSnapshotAuthority() => _snapshotAuthority = false;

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
                // Every entity enters here, whether this peer numbered it or
                // read the number off an authority command. The frontier has to
                // pass it either way: it is hashed state, and a client that
                // executed a host-numbered build used to leave its allocator
                // behind the entity it had just created.
                _allocator.ObserveAssigned(identity.NetId);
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

        /// <summary>The native construction replaces a blueprint with its completed prefab.</summary>
        public void CompleteBuildingConstruction(
            EntityLifecycleIdentity blueprint,
            EntityLifecycleIdentity completed,
            System.Action bindCompleted)
        {
            RequireOperational();
            Entry prior = Require(blueprint);
            if (completed == null || bindCompleted == null || prior.State != LifecycleState.Bound
                || prior.RequiresNativeRestoreBinding
                || blueprint.Descriptor.Family != EntityFamily.Building
                || completed.Descriptor.Family != EntityFamily.Building
                || completed.NetId != blueprint.NetId
                || blueprint.Revision == long.MaxValue
                || completed.Revision != blueprint.Revision + 1
                || completed.Descriptor.WorldId != blueprint.Descriptor.WorldId
                || completed.Descriptor.PrefabHash == blueprint.Descriptor.PrefabHash)
                throw new InvalidOperationException("Construction requires an exact bound blueprint and its next completed building revision.");
            // Keep the same reserved number. Allocating during natural simulation
            // would race the host's unpublished future command reservations.
            try
            {
                BeginNativeCleanup(blueprint);
                CompleteNativeCleanup(blueprint);
                _entries[blueprint.NetId] = NewEntry(completed);
                _eventSink.Record(new LifecycleEvent(LifecycleEventKind.Admitted, completed));
                Bind(completed, new ExpectedBindingDescriptor(completed));
                bindCompleted();
            }
            catch
            {
                // A native completion already exists. No later command may
                // proceed with a partially transitioned registry or handle.
                _poisoned = true;
                throw;
            }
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
            // The reset empties the event ledger, so without this the registry
            // and the ledger disagree about every entry that survived: the
            // ledger believes nothing has ever been admitted, and the first
            // thing a restored entry does -- a spawn re-binding it -- is a Bound
            // with no Admitted before it, which the ledger refuses. The state
            // change lands first and the throw escapes the spawn callback, so
            // it cost an exception per re-bound entity out of KMonoBehaviour's
            // own OnSpawn while looking like it had worked.
            foreach (LifecycleSnapshotEntry item in snapshot.Entries)
                ReplayRestoredLifecycle(item);
        }

        /// <summary>
        /// Walks one restored entry back through the transitions that reach its
        /// state, so the ledger reads the same history the registry does.
        /// </summary>
        private void ReplayRestoredLifecycle(LifecycleSnapshotEntry item)
        {
            _eventSink.Record(new LifecycleEvent(
                LifecycleEventKind.Admitted, item.Identity));
            // A Bound entry comes back awaiting its native re-bind, so the
            // ledger must stop at Admitted and let that re-bind supply Bound.
            if (item.State == LifecycleState.Allocated
                || item.State == LifecycleState.Bound)
                return;
            _eventSink.Record(new LifecycleEvent(
                LifecycleEventKind.Bound, item.Identity));
            _eventSink.Record(new LifecycleEvent(
                LifecycleEventKind.Retired, item.Identity));
            if (item.State == LifecycleState.Retired)
                return;
            _eventSink.Record(new LifecycleEvent(
                LifecycleEventKind.Tombstoned, item.Identity));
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

        /// <summary>
        /// Discards a retired generation's possibly poisoned registry without
        /// observing it. The recovery loader must release any interrupted
        /// snapshot authority before the trusted checkpoint replaces it.
        /// </summary>
        internal void ResetForCanonicalRecovery(EntityIdAllocatorSnapshot allocatorSnapshot)
        {
            if (_snapshotAuthority)
                throw new InvalidOperationException(
                    "Canonical recovery must release the exact interrupted snapshot authority before resetting lifecycles.");
            Reset(allocatorSnapshot);
            _snapshotAuthority = false;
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
