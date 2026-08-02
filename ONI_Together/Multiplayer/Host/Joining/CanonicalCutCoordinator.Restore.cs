using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed class CanonicalCutCoordinatorRestoreInputs
    {
        internal CanonicalSnapshot Snapshot { get; }
        internal IReadOnlyList<HostPeerAuthorityLease> FrozenPeers { get; }
        internal ProposalRegistryFingerprint Proposals { get; }
        internal SyncRegistryFingerprint Registry { get; }

        internal CanonicalCutCoordinatorRestoreInputs(
            CanonicalSnapshot snapshot,
            IReadOnlyList<HostPeerAuthorityLease> frozenPeers,
            ProposalRegistryFingerprint proposals,
            SyncRegistryFingerprint registry)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            FrozenPeers = frozenPeers
                ?? throw new ArgumentNullException(nameof(frozenPeers));
            Proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }
    }

    internal sealed partial class CanonicalCutCoordinator
    {
        internal CanonicalCutCoordinator(
            HostCutCoordinatorRestoreState restore,
            CanonicalCutCoordinatorRestoreInputs inputs)
        {
            if (restore == null) throw new ArgumentNullException(nameof(restore));
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            _state = restore.Stage.State;
            _revision = restore.Stage.Revision;
            _cutExecution = restore.Executions.CutExecution;
            _restoreExecution = restore.Executions.RestoreExecution;
            if (restore.Plan.IsPresent)
                _plan = RestorePlan(restore, inputs);
            if (RequiresPublishedSnapshot(_state))
                _snapshot = RequirePublishedSnapshot(restore, inputs);
            _captureResumptionPending = _state == CanonicalCutState.Capturing;
        }

        internal HostCutCoordinatorRestoreState CaptureRestoreState()
        {
            lock (_gate)
            {
                return new HostCutCoordinatorRestoreState(
                    new HostCutCoordinatorStageRestoreState(
                        _state,
                        _revision),
                    new HostCutCoordinatorPlanRestoreState(
                        _plan?.Identity,
                        _plan?.PrefixAnchor),
                    new HostCutCoordinatorExecutionRestoreState(
                        _cutExecution,
                        _restoreExecution));
            }
        }

        private static CanonicalCutPlan RestorePlan(
            HostCutCoordinatorRestoreState restore,
            CanonicalCutCoordinatorRestoreInputs inputs)
        {
            var capture = new CanonicalSnapshotCaptureRequest(
                restore.Plan.CutIdentity.SnapshotId,
                restore.Plan.CutIdentity.GameBuildId,
                restore.Plan.PrefixAnchor,
                inputs.Proposals,
                inputs.Registry);
            return new CanonicalCutPlan(
                restore.Plan.CutIdentity,
                restore.Plan.PrefixAnchor,
                FreezePeers(inputs.FrozenPeers),
                capture);
        }

        private static bool RequiresPublishedSnapshot(CanonicalCutState state)
            => state == CanonicalCutState.Published
                || state == CanonicalCutState.RestoreScheduled
                || state == CanonicalCutState.RestoreExecuting
                || state == CanonicalCutState.Live;

        private static CanonicalSnapshot RequirePublishedSnapshot(
            HostCutCoordinatorRestoreState restore,
            CanonicalCutCoordinatorRestoreInputs inputs)
        {
            CanonicalSnapshot snapshot = inputs.Snapshot;
            if (!snapshot.Manifest.PrefixAnchor.Equals(
                    restore.Plan.PrefixAnchor)
                || !string.Equals(
                    snapshot.Manifest.SnapshotId,
                    restore.Plan.CutIdentity.SnapshotId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    snapshot.Manifest.GameBuildId,
                    restore.Plan.CutIdentity.GameBuildId,
                    StringComparison.Ordinal)
                || !snapshot.Manifest.ProposalRegistryFingerprint.Equals(
                    inputs.Proposals)
                || !snapshot.Manifest.RegistryFingerprint.Equals(
                    inputs.Registry))
                throw new ArgumentException(
                    "Persisted CUT state does not bind the canonical snapshot.",
                    nameof(snapshot));
            return snapshot;
        }
    }
}
