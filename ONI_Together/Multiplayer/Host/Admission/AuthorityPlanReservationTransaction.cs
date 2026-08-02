using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Admission
{
    internal sealed class AuthorityPlanReservationTransaction
        : IAuthorityPlanReservationCollector
    {
        private readonly List<IAuthorityPlanReservationControl> _reservations = new();
        private readonly HashSet<IAuthorityPlanReservationHandle> _registered = new();
        private bool _terminal;

        public TResult ReserveAndRegister<TResult>(Func<TResult> reserve)
            where TResult : IAuthorityPlanReservationResult
        {
            if (_terminal) throw new InvalidOperationException("Reservation transaction is terminal.");
            if (reserve == null) throw new ArgumentNullException(nameof(reserve));
            TResult result = reserve();
            if (result == null || result.Reservation == null)
                throw new InvalidOperationException("Reservation factory returned no opaque handle.");
            if (!(result.Reservation is IAuthorityPlanReservationControl control))
                throw new InvalidOperationException("Opaque handle has no internal authority control contract.");
            if (_registered.Contains(result.Reservation))
                throw new InvalidOperationException("Reservation handle was registered more than once.");
            try
            {
                _registered.Add(result.Reservation);
                _reservations.Add(control);
                return result;
            }
            catch
            {
                control.AbortBeforePublication();
                throw;
            }
        }

        internal void AbortBeforePublication()
        {
            if (_terminal) return;
            _terminal = true;
            Exception firstFailure = null;
            for (int index = _reservations.Count - 1; index >= 0; index--)
            {
                try { _reservations[index].AbortBeforePublication(); }
                catch (Exception exception) { if (firstFailure == null) firstFailure = exception; }
            }
            if (firstFailure != null)
                throw new InvalidOperationException(
                    "One or more plan reservations failed to abort.", firstFailure);
        }

        internal void CommitAfterJournalAppend()
        {
            if (_terminal) throw new InvalidOperationException("Reservation transaction is terminal.");
            _terminal = true;
            foreach (IAuthorityPlanReservationControl reservation in _reservations)
                reservation.CommitAfterJournalAppend();
        }

        internal void PoisonAfterPublicationFailure()
        {
            _terminal = true;
            foreach (IAuthorityPlanReservationControl reservation in _reservations)
            {
                try { reservation.PoisonAfterPublicationFailure(); }
                catch { }
            }
        }
    }
}
