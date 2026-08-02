using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public sealed class PendingIncubationTransition
    {
        public SyncTargetId IncubatorTarget { get; }
        public string CreatureTemplateId { get; }
        public int CreaturePrefabHash { get; }

        public PendingIncubationTransition(
            SyncTargetId incubatorTarget,
            string creatureTemplateId,
            int creaturePrefabHash)
        {
            if (incubatorTarget?.Scope is not (
                    CommandScope.Entity or CommandScope.Building))
            {
                throw new ArgumentException(
                    "Incubator target must be lifecycle-bound.",
                    nameof(incubatorTarget));
            }
            if (string.IsNullOrWhiteSpace(creatureTemplateId))
                throw new ArgumentException(
                    "Creature template id is required.", nameof(creatureTemplateId));
            if (creaturePrefabHash == 0)
                throw new ArgumentOutOfRangeException(nameof(creaturePrefabHash));

            IncubatorTarget = incubatorTarget;
            CreatureTemplateId = creatureTemplateId;
            CreaturePrefabHash = creaturePrefabHash;
        }
    }

    public sealed class PendingIncubationRecord
    {
        public SyncTargetId IncubatorTarget { get; }
        public string CreatureTemplateId { get; }
        public int CreaturePrefabHash { get; }
        public EntityLifecycleIdentity Identity { get; }

        public PendingIncubationRecord(
            PendingIncubationTransition transition,
            EntityLifecycleIdentity identity)
        {
            if (transition == null)
                throw new ArgumentNullException(nameof(transition));
            if (identity?.Descriptor.Family != EntityFamily.Creature
                || identity.Descriptor.PrefabHash != transition.CreaturePrefabHash
                || identity.Descriptor.WorldId != transition.IncubatorTarget.WorldId)
            {
                throw new ArgumentException(
                    "Creature identity does not match the incubation transition.",
                    nameof(identity));
            }

            IncubatorTarget = transition.IncubatorTarget;
            CreatureTemplateId = transition.CreatureTemplateId;
            CreaturePrefabHash = transition.CreaturePrefabHash;
            Identity = identity;
        }

        public bool Matches(PendingIncubationTransition transition)
            => transition != null
               && IncubatorTarget.Equals(transition.IncubatorTarget)
               && string.Equals(
                   CreatureTemplateId,
                   transition.CreatureTemplateId,
                   StringComparison.Ordinal)
               && CreaturePrefabHash == transition.CreaturePrefabHash;
    }

    public interface IIncubationPendingLifecyclePort :
        IPendingCommandSnapshotPort,
        IReadOnlyStateHashContributor
    {
        PendingIncubationRecord ReserveStart(
            PendingIncubationTransition transition,
            EntityLifecycleIdentity identity,
            IAuthorityPlanReservationCollector reservations);

        PendingIncubationRecord ReserveComplete(
            PendingIncubationTransition transition,
            IAuthorityPlanReservationCollector reservations);
    }

    public sealed partial class IncubationPendingLifecyclePort :
        IIncubationPendingLifecyclePort
    {
        private const int SchemaVersion = 1;
        private const int MaximumEntries = 1_000_000;
        private const int MaximumTemplateIdBytes = 16_384;
        private static readonly Encoding CanonicalUtf8 = new UTF8Encoding(false, true);
        private readonly object _gate = new();
        private readonly Dictionary<SyncTargetId, PendingIncubationRecord> _committed = new();
        private readonly HashSet<SyncTargetId> _held = new();

        public string ContributorId => "world.incubation.pending.v1";

        public PendingIncubationRecord ReserveStart(
            PendingIncubationTransition transition,
            EntityLifecycleIdentity identity,
            IAuthorityPlanReservationCollector reservations)
        {
            if (transition == null) throw new ArgumentNullException(nameof(transition));
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            if (reservations == null) throw new ArgumentNullException(nameof(reservations));
            ValidateTemplateId(transition.CreatureTemplateId);
            var pending = new PendingIncubationRecord(transition, identity);
            reservations.ReserveAndRegister(() => Reserve(pending, LedgerOperation.Start));
            return pending;
        }

        public PendingIncubationRecord ReserveComplete(
            PendingIncubationTransition transition,
            IAuthorityPlanReservationCollector reservations)
        {
            if (transition == null) throw new ArgumentNullException(nameof(transition));
            if (reservations == null) throw new ArgumentNullException(nameof(reservations));
            LedgerReservationResult result = reservations.ReserveAndRegister(
                () => ReserveCompleteCore(transition));
            return result.Pending;
        }

        public ImmutablePayload CapturePendingCommands()
        {
            lock (_gate)
            {
                RequireNoReservations();
                return Encode(_committed.Values);
            }
        }

        public ImmutablePayload CaptureCanonicalState() => CapturePendingCommands();

        public void ValidatePendingCommands(ImmutablePayload payload) => Decode(payload);

        public void RestorePendingCommands(ImmutablePayload payload)
        {
            IReadOnlyList<PendingIncubationRecord> restored = Decode(payload);
            var replacement = new Dictionary<SyncTargetId, PendingIncubationRecord>();
            foreach (PendingIncubationRecord pending in restored)
            {
                if (!replacement.TryAdd(pending.IncubatorTarget, pending))
                    throw new InvalidDataException("Pending incubation target is duplicated.");
            }
            lock (_gate)
            {
                RequireNoReservations();
                _committed.Clear();
                foreach (KeyValuePair<SyncTargetId, PendingIncubationRecord> item
                         in replacement)
                {
                    _committed.Add(item.Key, item.Value);
                }
            }
        }

        private LedgerReservationResult Reserve(
            PendingIncubationRecord pending,
            LedgerOperation operation)
        {
            lock (_gate)
            {
                SyncTargetId target = pending.IncubatorTarget;
                if (_committed.ContainsKey(target) || !_held.Add(target))
                    throw new InvalidOperationException(
                        "Incubator already has a pending authority transition.");
                return new LedgerReservationResult(
                    new LedgerReservation(this, pending, operation), pending);
            }
        }

        private LedgerReservationResult ReserveCompleteCore(
            PendingIncubationTransition transition)
        {
            lock (_gate)
            {
                if (_held.Contains(transition.IncubatorTarget)
                    || !_committed.TryGetValue(
                        transition.IncubatorTarget,
                        out PendingIncubationRecord pending))
                {
                    throw new InvalidOperationException(
                        "Incubation completion has no committed Start transition.");
                }
                if (!pending.Matches(transition))
                    throw new InvalidOperationException(
                        "Incubation completion does not match its committed Start transition.");
                _committed.Remove(transition.IncubatorTarget);
                _held.Add(transition.IncubatorTarget);
                return new LedgerReservationResult(
                    new LedgerReservation(this, pending, LedgerOperation.Complete),
                    pending);
            }
        }

        private void Abort(LedgerReservation reservation)
        {
            lock (_gate)
            {
                RequireHeld(reservation);
                if (reservation.Operation == LedgerOperation.Complete)
                    _committed.Add(
                        reservation.Pending.IncubatorTarget,
                        reservation.Pending);
            }
        }

        private void Commit(LedgerReservation reservation)
        {
            lock (_gate)
            {
                RequireHeld(reservation);
                if (reservation.Operation == LedgerOperation.Start)
                    _committed.Add(
                        reservation.Pending.IncubatorTarget,
                        reservation.Pending);
            }
        }

        private void Poison(LedgerReservation reservation)
        {
            lock (_gate)
            {
                _held.Remove(reservation.Pending.IncubatorTarget);
                _committed.Remove(reservation.Pending.IncubatorTarget);
            }
        }

        private void RequireHeld(LedgerReservation reservation)
        {
            if (!_held.Remove(reservation.Pending.IncubatorTarget))
                throw new InvalidOperationException(
                    "Incubation ledger reservation is not pending.");
        }

        private void RequireNoReservations()
        {
            if (_held.Count != 0)
            {
                throw new InvalidOperationException(
                    "Pending incubation state cannot be captured or restored during authority planning.");
            }
        }

    }
}
