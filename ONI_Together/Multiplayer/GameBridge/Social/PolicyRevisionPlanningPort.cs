using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    internal static class SocialRevisionKeys
    {
        internal static string ForEntity(string prefix, SyncTargetId target)
        {
            if (string.IsNullOrWhiteSpace(prefix))
                throw new ArgumentException("Revision key prefix is required.", nameof(prefix));
            if (target?.Scope != CommandScope.Entity)
                throw new ArgumentException("Entity revision key requires an entity target.", nameof(target));
            return string.Join("/",
                prefix,
                target.WorldId.ToString(CultureInfo.InvariantCulture),
                target.NetId.ToString(CultureInfo.InvariantCulture),
                target.LifecycleRevision.ToString(CultureInfo.InvariantCulture),
                target.PrefabHash.ToString(CultureInfo.InvariantCulture));
        }
    }

    public sealed class AuthoritativePolicyRevisionPlanningPort
        : IPolicyRevisionPlanningPort
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, long> _revisions = new(StringComparer.Ordinal);
        private readonly HashSet<string> _pending = new(StringComparer.Ordinal);

        public AuthoritativePolicyRevisionPlanningPort(long initialRevision = 0)
        {
            if (initialRevision < 0)
                throw new ArgumentOutOfRangeException(nameof(initialRevision));
            if (initialRevision != 0)
                _revisions.Add("schedule", initialRevision);
        }

        public PolicyRevisionTransition Reserve(
            string stateKey,
            IAuthorityPlanReservationCollector reservations)
        {
            if (string.IsNullOrWhiteSpace(stateKey))
                throw new ArgumentException("State key is required.", nameof(stateKey));
            if (reservations == null)
                throw new ArgumentNullException(nameof(reservations));
            Result result = reservations.ReserveAndRegister(
                () => ReserveCore(stateKey));
            return result.Transition;
        }

        private Result ReserveCore(string stateKey)
        {
            lock (_gate)
            {
                if (!_pending.Add(stateKey))
                    throw new InvalidOperationException(
                        "A policy revision reservation is already pending for '" + stateKey + "'.");
                long revision = _revisions.TryGetValue(stateKey, out long current)
                    ? current
                    : 0;
                var transition = new PolicyRevisionTransition(
                    revision, checked(revision + 1));
                return new Result(
                    new Reservation(this, stateKey, transition), transition);
            }
        }

        private void Abort(string stateKey)
        {
            lock (_gate)
                RequirePending(stateKey);
        }

        private void Commit(string stateKey, PolicyRevisionTransition transition)
        {
            lock (_gate)
            {
                RequirePending(stateKey);
                _revisions[stateKey] = transition.CommittedRevision;
            }
        }

        private void Poison(string stateKey, PolicyRevisionTransition transition)
        {
            lock (_gate)
            {
                RequirePending(stateKey);
                _revisions[stateKey] = transition.CommittedRevision;
            }
        }

        private void RequirePending(string stateKey)
        {
            if (!_pending.Remove(stateKey))
                throw new InvalidOperationException("Policy reservation is not pending.");
        }

        private sealed class Result : IAuthorityPlanReservationResult
        {
            public IAuthorityPlanReservationHandle Reservation { get; }
            internal PolicyRevisionTransition Transition { get; }
            internal Result(IAuthorityPlanReservationHandle reservation, PolicyRevisionTransition transition)
            {
                Reservation = reservation; Transition = transition;
            }
        }

        private sealed class Reservation : IAuthorityPlanReservationControl
        {
            private readonly AuthoritativePolicyRevisionPlanningPort _owner;
            private readonly string _stateKey;
            private readonly PolicyRevisionTransition _transition;
            private int _state;
            internal Reservation(
                AuthoritativePolicyRevisionPlanningPort owner,
                string stateKey,
                PolicyRevisionTransition transition)
            {
                _owner = owner;
                _stateKey = stateKey;
                _transition = transition;
            }
            public void AbortBeforePublication()
            {
                if (_state != 0) throw new InvalidOperationException("Policy reservation is terminal.");
                _owner.Abort(_stateKey); _state = 2;
            }
            public void CommitAfterJournalAppend()
            {
                if (_state != 0) throw new InvalidOperationException("Policy reservation is terminal.");
                _owner.Commit(_stateKey, _transition); _state = 1;
            }
            public void PoisonAfterPublicationFailure()
            {
                if (_state == 0) _owner.Poison(_stateKey, _transition);
                else if (_state != 1) throw new InvalidOperationException("Policy reservation is terminal.");
                _state = 2;
            }
        }
    }
}
