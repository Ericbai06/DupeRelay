using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public sealed class AuthoritativeWorldRevisionPlanningPort
        : IWorldRevisionPlanningPort
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, long> _revisions = new(StringComparer.Ordinal);
        private readonly HashSet<string> _pending = new(StringComparer.Ordinal);

        public StateRevisionTransition Reserve(
            string stateKey,
            IAuthorityPlanReservationCollector reservations)
        {
            if (string.IsNullOrWhiteSpace(stateKey))
                throw new ArgumentException("State key is required.", nameof(stateKey));
            if (reservations == null)
                throw new ArgumentNullException(nameof(reservations));
            RevisionReservationResult result = reservations.ReserveAndRegister(
                () => ReserveCore(stateKey));
            return result.Transition;
        }

        private RevisionReservationResult ReserveCore(string stateKey)
        {
            lock (_gate)
            {
                long current = _revisions.TryGetValue(stateKey, out long value) ? value : 0;
                if (!_pending.Add(stateKey))
                    throw new InvalidOperationException(
                        $"State key '{stateKey}' already has a pending authority plan.");
                var reservation = new Reservation(
                    this,
                    stateKey,
                    new StateRevisionTransition(current, checked(current + 1)));
                return new RevisionReservationResult(reservation, reservation.Transition);
            }
        }

        private void Abort(Reservation reservation)
        {
            lock (_gate)
                RequirePending(reservation);
        }

        private void Commit(Reservation reservation)
        {
            lock (_gate)
            {
                RequirePending(reservation);
                _revisions[reservation.StateKey] = reservation.Transition.CommittedRevision;
            }
        }

        private void Poison(Reservation reservation)
        {
            lock (_gate)
            {
                if (!_pending.Remove(reservation.StateKey))
                    throw new InvalidOperationException("Revision reservation is not pending.");
                _revisions[reservation.StateKey] = reservation.Transition.CommittedRevision;
            }
        }

        private void RequirePending(Reservation reservation)
        {
            if (!_pending.Remove(reservation.StateKey))
                throw new InvalidOperationException("Revision reservation is not pending.");
        }

        private sealed class Reservation : IAuthorityPlanReservationControl
        {
            private enum ReservationState { Pending = 1, Committed = 2, Complete = 3 }
            private readonly AuthoritativeWorldRevisionPlanningPort _owner;
            private ReservationState _state = ReservationState.Pending;
            internal string StateKey { get; }
            public StateRevisionTransition Transition { get; }

            internal Reservation(
                AuthoritativeWorldRevisionPlanningPort owner,
                string stateKey,
                StateRevisionTransition transition)
            {
                _owner = owner;
                StateKey = stateKey;
                Transition = transition;
            }

            public void AbortBeforePublication()
            {
                if (_state != ReservationState.Pending)
                    throw new InvalidOperationException("Only a pending revision reservation can abort.");
                _owner.Abort(this);
                _state = ReservationState.Complete;
            }

            public void CommitAfterJournalAppend()
            {
                if (_state != ReservationState.Pending)
                    throw new InvalidOperationException("Only a pending revision reservation can commit.");
                _owner.Commit(this);
                _state = ReservationState.Committed;
            }

            public void PoisonAfterPublicationFailure()
            {
                if (_state == ReservationState.Pending)
                    _owner.Poison(this);
                else if (_state != ReservationState.Committed)
                    throw new InvalidOperationException("Revision reservation cannot be poisoned.");
                _state = ReservationState.Complete;
            }
        }

        private sealed class RevisionReservationResult
            : IAuthorityPlanReservationResult
        {
            public IAuthorityPlanReservationHandle Reservation { get; }
            internal StateRevisionTransition Transition { get; }

            internal RevisionReservationResult(
                IAuthorityPlanReservationHandle reservation,
                StateRevisionTransition transition)
            {
                Reservation = reservation
                    ?? throw new ArgumentNullException(nameof(reservation));
                Transition = transition
                    ?? throw new ArgumentNullException(nameof(transition));
            }
        }
    }
}
