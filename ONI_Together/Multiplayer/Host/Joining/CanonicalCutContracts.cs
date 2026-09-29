using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public enum CanonicalCutState
    {
        Idle = 1,
        AwaitingExecution = 2,
        CutExecuting = 3,
        CutCompleted = 4,
        Capturing = 5,
        Published = 6,
        RestoreScheduled = 7,
        RestoreExecuting = 8,
        Live = 9,
        Terminal = 10,

        // The join point: the one canonical instant at which every peer --
        // the host included -- round-trips the same save bytes, so that the
        // peer that simulated into tick T and the peer that loaded tick T stop
        // being distinguishable. All three are reachable only from Live and
        // all three return to Live.
        JoinPointScheduled = 11,
        JoinPointExecuting = 12,
        AwaitingReloadQuorum = 13
    }

    public sealed class CanonicalControlExecutionIdentity
        : IEquatable<CanonicalControlExecutionIdentity>
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        public long Sequence { get; }
        public CommandKind Kind { get; }

        public CanonicalControlExecutionIdentity(
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long sequence,
            CommandKind kind)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            if (sequence <= 0) throw new ArgumentOutOfRangeException(nameof(sequence));
            if (kind != CommandKind.ControlCut
                && kind != CommandKind.ControlRestore
                && kind != CommandKind.ControlJoinPoint)
                throw new ArgumentOutOfRangeException(nameof(kind));
            CanonicalGeneration = canonicalGeneration;
            Tick = tick;
            Sequence = sequence;
            Kind = kind;
        }

        public bool Equals(CanonicalControlExecutionIdentity other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && Tick == other.Tick
                && Sequence == other.Sequence
                && Kind == other.Kind;
        public override bool Equals(object obj)
            => Equals(obj as CanonicalControlExecutionIdentity);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ Tick.GetHashCode();
                hash = hash * 397 ^ Sequence.GetHashCode();
                return hash * 397 ^ Kind.GetHashCode();
            }
        }
    }

    public sealed class CanonicalCutCoordinatorProgress
    {
        public CanonicalCutState State { get; }
        public CoordinatorProgressRevision Revision { get; }
        public CanonicalCutIdentity CutIdentity { get; }
        public CommandPrefixAnchor PrefixAnchor { get; }
        public CanonicalControlExecutionIdentity CutExecution { get; }
        public CanonicalControlExecutionIdentity RestoreExecution { get; }
        public CanonicalControlExecutionIdentity JoinPointExecution { get; }

        /// <summary>
        /// The tick of the most recent join point this session scheduled, or 0.
        /// </summary>
        /// <remarks>
        /// Session state, on the session's own coordinator, deliberately not in
        /// a process static: every second-session failure this project has
        /// recorded came from session state living in a process slot, and a
        /// rate limiter that remembered the previous session's join point would
        /// refuse the next session's first one.
        /// </remarks>
        public long LastJoinPointTick { get; }

        internal CanonicalCutCoordinatorProgress(
            CanonicalCutState state,
            CoordinatorProgressRevision revision,
            CanonicalCutIdentity cutIdentity,
            CommandPrefixAnchor prefixAnchor,
            CanonicalControlExecutionIdentity cutExecution,
            CanonicalControlExecutionIdentity restoreExecution,
            CanonicalControlExecutionIdentity joinPointExecution,
            long lastJoinPointTick)
        {
            State = state;
            Revision = revision;
            CutIdentity = cutIdentity;
            PrefixAnchor = prefixAnchor;
            CutExecution = cutExecution;
            RestoreExecution = restoreExecution;
            JoinPointExecution = joinPointExecution;
            LastJoinPointTick = lastJoinPointTick;
        }
    }

    public sealed class CanonicalCutPlan
    {
        public CanonicalCutIdentity Identity { get; }
        public CommandPrefixAnchor PrefixAnchor { get; }
        public IReadOnlyList<HostPeerAuthorityLease> FrozenPeers { get; }
        public CanonicalSnapshotCaptureRequest CaptureRequest { get; }

        internal CanonicalCutPlan(
            CanonicalCutIdentity identity,
            CommandPrefixAnchor prefixAnchor,
            IReadOnlyList<HostPeerAuthorityLease> frozenPeers,
            CanonicalSnapshotCaptureRequest captureRequest)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            PrefixAnchor = prefixAnchor
                ?? throw new ArgumentNullException(nameof(prefixAnchor));
            FrozenPeers = frozenPeers
                ?? throw new ArgumentNullException(nameof(frozenPeers));
            CaptureRequest = captureRequest
                ?? throw new ArgumentNullException(nameof(captureRequest));
        }
    }
}
