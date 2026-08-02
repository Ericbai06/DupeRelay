using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public interface IEntityIdentityReservationPort
    {
        EntityIdentityReservationResult Reserve(
            IEnumerable<EntityAllocationDescriptor> descriptors,
            IAuthorityPlanReservationCollector reservations);
    }

    public interface IEntityIdentityReservationLifecycleObserver
    {
        void OnAbortBeforePublication(
            IReadOnlyList<EntityLifecycleIdentity> identities);
        void OnCommitAfterJournalAppend(
            IReadOnlyList<EntityLifecycleIdentity> identities);
        void OnPoisonAfterPublicationFailure(
            IReadOnlyList<EntityLifecycleIdentity> identities);
    }

    public sealed class EntityIdentityReservationPort
        : IEntityIdentityReservationPort
    {
        private readonly EntityIdAllocator _allocator;
        private readonly IEntityIdentityReservationLifecycleObserver _observer;

        internal EntityIdentityReservationPort(
            EntityIdAllocator allocator,
            IEntityIdentityReservationLifecycleObserver observer)
        {
            _allocator = allocator ?? throw new ArgumentNullException(nameof(allocator));
            _observer = observer ?? throw new ArgumentNullException(nameof(observer));
        }

        public EntityIdentityReservationResult Reserve(
            IEnumerable<EntityAllocationDescriptor> descriptors,
            IAuthorityPlanReservationCollector reservations)
        {
            if (reservations == null)
                throw new ArgumentNullException(nameof(reservations));
            return reservations.ReserveAndRegister(
                () => _allocator.Reserve(descriptors, _observer));
        }
    }

    public sealed class EntityIdentityReservationResult
        : IAuthorityPlanReservationResult
    {
        private readonly EntityLifecycleIdentity[] _identities;

        public IAuthorityPlanReservationHandle Reservation { get; }
        public IReadOnlyList<EntityLifecycleIdentity> Identities
            => Array.AsReadOnly(_identities);

        internal EntityIdentityReservationResult(
            IAuthorityPlanReservationHandle handle,
            EntityLifecycleIdentity[] identities)
        {
            Reservation = handle ?? throw new ArgumentNullException(nameof(handle));
            _identities = identities != null
                ? (EntityLifecycleIdentity[])identities.Clone()
                : throw new ArgumentNullException(nameof(identities));
        }
    }

    internal sealed class EntityIdentityReservation
        : IAuthorityPlanReservationControl
    {
        private enum ReservationState
        {
            Pending = 1,
            Aborted = 2,
            Committed = 3,
            Poisoned = 4
        }

        private readonly EntityIdAllocator _allocator;
        private readonly EntityLifecycleIdentity[] _identities;
        private readonly IEntityIdentityReservationLifecycleObserver _observer;
        private ReservationState _state;

        public long ReservedFrontier { get; }
        internal IReadOnlyList<EntityLifecycleIdentity> Identities
            => Array.AsReadOnly(_identities);

        internal EntityIdentityReservation(
            EntityIdAllocator allocator,
            long reservedFrontier,
            EntityLifecycleIdentity[] identities,
            IEntityIdentityReservationLifecycleObserver observer)
        {
            _allocator = allocator ?? throw new ArgumentNullException(nameof(allocator));
            ReservedFrontier = reservedFrontier;
            _identities = identities != null
                ? (EntityLifecycleIdentity[])identities.Clone()
                : throw new ArgumentNullException(nameof(identities));
            _observer = observer ?? throw new ArgumentNullException(nameof(observer));
            _state = ReservationState.Pending;
        }

        void IAuthorityPlanReservationControl.AbortBeforePublication()
        {
            RequirePending();
            _allocator.Abort(this);
            _state = ReservationState.Aborted;
            _observer.OnAbortBeforePublication(Identities);
        }

        void IAuthorityPlanReservationControl.CommitAfterJournalAppend()
        {
            RequirePending();
            _allocator.Commit(this, checked(ReservedFrontier + _identities.Length));
            _state = ReservationState.Committed;
            _observer.OnCommitAfterJournalAppend(Identities);
        }

        void IAuthorityPlanReservationControl.PoisonAfterPublicationFailure()
        {
            if (_state == ReservationState.Pending)
                _allocator.Poison(this);
            else if (_state == ReservationState.Committed)
                _allocator.PoisonCommitted(this);
            else
                throw new InvalidOperationException(
                    "Only a pending or committed reservation can be poisoned.");
            _state = ReservationState.Poisoned;
            _observer.OnPoisonAfterPublicationFailure(Identities);
        }

        private void RequirePending()
        {
            if (_state != ReservationState.Pending)
                throw new InvalidOperationException(
                    "Entity identity reservation is no longer pending.");
        }
    }
}
