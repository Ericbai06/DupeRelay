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
            if (!Enum.IsDefined(typeof(AdmissionMode), plan.AdmissionMode))
                throw new ArgumentOutOfRangeException(nameof(plan));
            if (plan.Admission == null
                || plan.Admission.Mode != plan.AdmissionMode
                || plan.Admission.RestoreDescriptor.Mode != plan.AdmissionMode)
                throw new InvalidOperationException(
                    "Restore plan admission mode is not exact.");
            ClientAppliedCheckpoint checkpoint = plan.InitialCheckpoint
                ?? throw new InvalidOperationException(
                    "Client restore plan has no initial checkpoint.");
            var epoch = new ClientEpochTransaction();
            ClientStepResult prepared = epoch.Prepare(
                start.Epoch.Lease,
                start.Epoch.Snapshot);
            if (prepared.Status != ClientStepStatus.Accepted)
                throw new InvalidOperationException(
                    "Client restore epoch could not be prepared.");
            ClientCheckpointRestoreValidator.ValidateForAdmission(
                checkpoint,
                epoch.Binding,
                plan.TailReplayTarget);
            ClientSessionStart initialized = start.WithCheckpoint(
                checkpoint, plan);
            runtimeFactory.CreateCursors(initialized);
            return runtimeFactory.CreateColdStart(initialized);
        }

    }
}
