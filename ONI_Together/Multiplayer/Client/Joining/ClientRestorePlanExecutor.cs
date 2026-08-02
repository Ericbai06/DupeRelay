using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client.Joining
{
    public sealed class ClientRestorePlanExecutor
    {
        public ClientSessionRuntime Execute(
            ClientRestorePlan plan,
            ClientSessionStart start,
            ClientSessionRuntimeFactory runtimeFactory,
            IClientAppliedCheckpointStore checkpointStore)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (start == null) throw new ArgumentNullException(nameof(start));
            if (runtimeFactory == null)
                throw new ArgumentNullException(nameof(runtimeFactory));
            if (!Enum.IsDefined(typeof(P13AdmissionMode), plan.AdmissionMode))
                throw new ArgumentOutOfRangeException(nameof(plan));
            if (plan.Admission == null
                || plan.Admission.Mode != plan.AdmissionMode
                || plan.Admission.RestoreDescriptor.Mode != plan.AdmissionMode)
                throw new InvalidOperationException(
                    "Restore plan admission mode is not exact.");

            ClientRestorePlan resolved = ResolveCheckpoint(plan, checkpointStore);

            ClientAppliedCheckpoint checkpoint = resolved.InitialCheckpoint
                ?? throw new InvalidOperationException(
                    "Client restore plan has no initial checkpoint.");
            var epoch = new ClientEpochTransaction();
            ClientStepResult prepared = epoch.Prepare(
                start.Epoch.Lease,
                start.Epoch.Snapshot);
            if (prepared.Status != ClientStepStatus.Accepted)
                throw new InvalidOperationException(
                    "Client restore epoch could not be prepared.");
            if (resolved.SourceKind == ClientRestoreSourceKind.AdmissionSnapshot)
                ClientCheckpointRestoreValidator.ValidateForAdmission(
                    checkpoint,
                    epoch.Binding,
                    resolved.TailReplayTarget);
            else
                ClientCheckpointRestoreValidator.ValidateForPlan(
                    checkpoint,
                    epoch.Binding,
                    resolved.TailReplayTarget,
                    resolved.SourceKind,
                    resolved.ExecutionKind);
            ClientSessionStart initialized = start.WithCheckpoint(
                checkpoint, resolved);
            runtimeFactory.CreateCursors(initialized);
            switch (plan.ExecutionKind)
            {
                case ClientRestoreExecutionKind.ColdNativeSnapshot:
                    return runtimeFactory.CreateColdStart(initialized);
                case ClientRestoreExecutionKind.LiveNativeRebind:
                    return runtimeFactory.CreateLiveRebind(initialized);
            }
            throw new InvalidOperationException(
                "Client restore execution kind is not supported.");
        }

        private static ClientRestorePlan ResolveCheckpoint(
            ClientRestorePlan plan,
            IClientAppliedCheckpointStore checkpointStore)
        {
            if (plan.SourceKind != ClientRestoreSourceKind.AppliedCheckpointStore)
                return plan;
            ClientAppliedCheckpoint checkpoint = plan.InitialCheckpoint;
            if (checkpoint != null)
            {
                if (!checkpoint.Identity.ExactlyEquals(
                        plan.ExpectedCheckpointIdentity))
                {
                    throw new InvalidOperationException(
                        "Reconnect restore plan checkpoint identity is not exact.");
                }
                return plan;
            }
            if (checkpointStore == null)
                throw new ArgumentNullException(nameof(checkpointStore));
            ClientCheckpointReadResult read = checkpointStore.Read(
                plan.ExpectedCheckpointIdentity);
            if (read == null || !read.Found || read.Checkpoint == null)
                throw new InvalidOperationException(
                    "The admitted client checkpoint is not available.");
            if (!read.Checkpoint.Identity.ExactlyEquals(
                    plan.ExpectedCheckpointIdentity))
            {
                throw new InvalidOperationException(
                    "Stored reconnect checkpoint identity is not exact.");
            }
            return plan.WithCheckpoint(read.Checkpoint);
        }
    }
}
