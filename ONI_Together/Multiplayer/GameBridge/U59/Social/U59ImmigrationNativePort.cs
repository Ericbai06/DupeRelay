using System;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.Multiplayer.GameBridge.U59.Social
{
    public sealed class U59ImmigrationNativePort : IImmigrationNativePort
    {
        private readonly U59NativeTargetHandlePort _targets;
        private readonly IImmigrationSelectionMaterializerPort _materializer;
        public U59ImmigrationNativePort(
            U59NativeTargetHandlePort targets,
            IImmigrationSelectionMaterializerPort materializer)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _materializer = materializer ?? throw new ArgumentNullException(nameof(materializer));
        }

        public void ApplySelection(ImmigrantSelectionCommit commit, ResolvedEntityTarget printingPod)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            if (printingPod == null)
                throw new ArgumentNullException(nameof(printingPod));
            if (!commit.Offer.PrintingPodTarget.Equals(printingPod.TargetId))
                throw new InvalidOperationException(
                    "U59 immigrant selection target differs from the resolved printing pod.");
            Telepad telepad = RequireTelepad(printingPod);
            if (commit.RejectAll)
            {
                telepad.RejectAll();
                return;
            }
            _materializer.MaterializeSelection(commit, printingPod);
        }

        public void ApplyOffer(ImmigrantOfferCommit commit, ResolvedEntityTarget printingPod)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            if (printingPod == null)
                throw new ArgumentNullException(nameof(printingPod));
            if (!commit.Identity.PrintingPodTarget.Equals(printingPod.TargetId))
                throw new InvalidOperationException(
                    "U59 immigrant offer target differs from the resolved printing pod.");
            RequireTelepad(printingPod);
            throw new InvalidOperationException(
                "U59 immigrant offer materialization has no current native GameBridge port.");
        }

        private Telepad RequireTelepad(ResolvedEntityTarget target)
            => _targets.Require(target).GetComponent<Telepad>()
                ?? throw new InvalidOperationException("U59 printing pod is unavailable.");

    }
}
