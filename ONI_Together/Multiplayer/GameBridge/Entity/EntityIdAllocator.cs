using System;
using System.Collections.Generic;
using System.Linq;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public sealed class EntityIdAllocatorSnapshot
    {
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion { get; }
        public long NextNetId { get; }

        public EntityIdAllocatorSnapshot(int schemaVersion, long nextNetId)
        {
            if (schemaVersion != CurrentSchemaVersion)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (nextNetId <= 0)
                throw new ArgumentOutOfRangeException(nameof(nextNetId));
            SchemaVersion = schemaVersion;
            NextNetId = nextNetId;
        }
    }

    public sealed class EntityIdAllocator
    {
        private long _nextNetId;
        private EntityIdentityReservation _activeReservation;
        private bool _poisoned;

        public EntityIdAllocator(long nextNetId = 1)
        {
            if (nextNetId <= 0)
                throw new ArgumentOutOfRangeException(nameof(nextNetId));
            _nextNetId = nextNetId;
        }

        internal EntityIdentityReservationResult Reserve(
            IEnumerable<EntityAllocationDescriptor> descriptors,
            IEntityIdentityReservationLifecycleObserver observer)
        {
            RequireOperational();
            if (_activeReservation != null)
                throw new InvalidOperationException(
                    "Only one entity identity reservation may be active.");
            EntityAllocationDescriptor[] requested = descriptors?.ToArray()
                ?? throw new ArgumentNullException(nameof(descriptors));
            if (requested.Length == 0 || requested.Any(item => item == null))
                throw new ArgumentException(
                    "At least one allocation descriptor is required.", nameof(descriptors));
            if (_nextNetId > long.MaxValue - requested.Length)
                throw new OverflowException("Entity id allocator is exhausted.");
            var identities = new EntityLifecycleIdentity[requested.Length];
            for (int index = 0; index < requested.Length; index++)
            {
                identities[index] = new EntityLifecycleIdentity(
                    _nextNetId + index, 1, requested[index]);
            }
            _activeReservation = new EntityIdentityReservation(
                this, _nextNetId, identities, observer);
            return new EntityIdentityReservationResult(
                _activeReservation, identities);
        }

        /// <summary>
        /// Moves the frontier past an id that was assigned elsewhere.
        /// </summary>
        /// <remarks>
        /// The frontier only ever advanced through Reserve/Commit, and only the
        /// host plans, so a client that executed a build created an entity the
        /// host had numbered while its own allocator stood still. The allocator
        /// is part of the hashed simulation state, so the two peers diverged --
        /// and the client's own snapshot invariant caught it as "allocator state
        /// must advance beyond every lifecycle entity id" and went terminal.
        ///
        /// Monotonic and idempotent, so it is a no-op on the host, where Commit
        /// has already moved past every id it handed out, and both peers end a
        /// creation with the same frontier. Callers must be outside a
        /// reservation; Commit's own guard enforces that.
        /// </remarks>
        internal void ObserveAssigned(long netId)
        {
            RequireOperational();
            if (netId <= 0)
                throw new ArgumentOutOfRangeException(nameof(netId));
            if (netId == long.MaxValue)
                throw new OverflowException("Entity id allocator is exhausted.");
            if (_nextNetId <= netId)
                _nextNetId = netId + 1;
        }

        public EntityIdAllocatorSnapshot Capture()
        {
            RequireOperational();
            RequireNoReservation();
            return new EntityIdAllocatorSnapshot(
                EntityIdAllocatorSnapshot.CurrentSchemaVersion, _nextNetId);
        }

        public void Restore(EntityIdAllocatorSnapshot snapshot)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            RequireOperational();
            RequireNoReservation();
            _nextNetId = snapshot.NextNetId;
        }

        internal void ResetAfterTerminal(EntityIdAllocatorSnapshot snapshot)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            RequireNoReservation();
            _nextNetId = snapshot.NextNetId;
            _poisoned = false;
        }

        internal void Abort(EntityIdentityReservation reservation)
        {
            RequireActive(reservation);
            _activeReservation = null;
        }

        internal void Commit(EntityIdentityReservation reservation, long nextNetId)
        {
            RequireActive(reservation);
            if (_nextNetId != reservation.ReservedFrontier)
                throw new InvalidOperationException(
                    "Entity allocator frontier changed during reservation.");
            _nextNetId = nextNetId;
            _activeReservation = null;
        }

        internal void Poison(EntityIdentityReservation reservation)
        {
            RequireActive(reservation);
            _activeReservation = null;
            _poisoned = true;
        }

        internal void PoisonCommitted(EntityIdentityReservation reservation)
        {
            RequireOperational();
            if (_activeReservation != null)
                throw new InvalidOperationException(
                    "A different entity reservation is still active.");
            _poisoned = true;
        }

        internal void PoisonAfterNativeSideEffect()
        {
            RequireOperational();
            if (_activeReservation != null)
                throw new InvalidOperationException(
                    "Native materialization cannot overlap an unpublished reservation.");
            _poisoned = true;
        }

        private void RequireOperational()
        {
            if (_poisoned)
                throw new InvalidOperationException("Entity id allocator is poisoned.");
        }

        private void RequireNoReservation()
        {
            if (_activeReservation != null)
                throw new InvalidOperationException(
                    "Allocator snapshot cannot cross an unpublished reservation.");
        }

        private void RequireActive(EntityIdentityReservation reservation)
        {
            RequireOperational();
            if (!ReferenceEquals(_activeReservation, reservation))
                throw new InvalidOperationException(
                    "Entity identity reservation is not the active allocator reservation.");
        }
    }
}
