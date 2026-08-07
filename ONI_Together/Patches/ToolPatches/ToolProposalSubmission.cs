using System;
using System.Globalization;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;

namespace ONI_Together.Patches.ToolPatches
{
    internal static class ToolProposalSubmission
    {
        private static long _nextCausalSequence;
        private static readonly ProposalRegistryId BuildProposalId =
            new(ToolContractIds.BuildProposal);
        private static readonly ProposalRegistryId CellRangeProposalId =
            new(ToolContractIds.CellRangeProposal);
        private static readonly ProposalRegistryId BuildingLifecycleProposalId =
            new(ToolContractIds.BuildingLifecycleProposal);
        private static readonly ProposalRegistryId CopySettingsProposalId =
            new(ToolContractIds.CopySettingsProposal);
        private static readonly ProposalRegistryId MoveProposalId =
            new(ToolContractIds.MoveProposal);
        private static readonly ProposalRegistryId EntityPriorityProposalId =
            new(ToolContractIds.EntityPriorityProposal);
        private static readonly BuildProposalCodec BuildCodec = new();
        private static readonly CellRangeToolProposalCodec CellRangeCodec = new();
        private static readonly BuildingLifecycleProposalCodec BuildingLifecycleCodec = new();
        private static readonly CopySettingsProposalCodec CopySettingsCodec = new();
        private static readonly MoveProposalCodec MoveCodec = new();
        private static readonly EntityPriorityProposalCodec EntityPriorityCodec = new();

        internal static bool ShouldRunOriginal(
            BuildProposal proposal,
            bool utilityBuild = false)
            => ShouldRunOriginal(() => proposal, utilityBuild);

        internal static bool ShouldRunOriginal(
            Func<BuildProposal> capture,
            bool utilityBuild = false)
            => Enter(
                bindings => utilityBuild ? bindings.UtilityBuild : bindings.Build,
                BuildProposalId,
                () => Native(
                    BuildProposalId,
                    ToolContractIds.BuildProposal,
                    BuildCodec.Encode(Capture(capture, "build"))));

        internal static bool ShouldRunOriginal(CellRangeToolProposal proposal)
        {
            if (!TryGetBindings(out ToolHarmonyIngressBindings bindings))
                return true;
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            return Enter(
                Ingress(bindings, proposal.Action),
                CellRangeProposalId,
                () => Native(
                    CellRangeProposalId,
                    ToolContractIds.CellRangeProposal,
                    CellRangeCodec.Encode(proposal)));
        }

        internal static bool ShouldRunOriginal(
            CellRangeToolAction action,
            Func<CellRangeToolProposal> capture)
            => Enter(
                bindings => Ingress(bindings, action),
                CellRangeProposalId,
                () =>
                {
                    CellRangeToolProposal proposal = Capture(capture, "cell-range");
                    if (proposal.Action != action)
                        throw new InvalidOperationException(
                            "Tool ingress action does not match its captured proposal.");
                    return Native(
                        CellRangeProposalId,
                        ToolContractIds.CellRangeProposal,
                        CellRangeCodec.Encode(proposal));
                });

        internal static bool ShouldRunOriginal(BuildingLifecycleProposal proposal)
        {
            if (!TryGetBindings(out ToolHarmonyIngressBindings bindings))
                return true;
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            return Enter(
                bindings.BuildingLifecycle(proposal.Action),
                BuildingLifecycleProposalId,
                () => Native(
                    BuildingLifecycleProposalId,
                    ToolContractIds.BuildingLifecycleProposal,
                    BuildingLifecycleCodec.Encode(proposal)));
        }

        internal static bool ShouldRunOriginal(
            BuildingLifecycleAction action,
            Func<BuildingLifecycleProposal> capture)
            => Enter(
                bindings => bindings.BuildingLifecycle(action),
                BuildingLifecycleProposalId,
                () =>
                {
                    BuildingLifecycleProposal proposal = Capture(capture, "lifecycle");
                    if (proposal.Action != action)
                        throw new InvalidOperationException(
                            "Tool ingress action does not match its captured proposal.");
                    return Native(
                        BuildingLifecycleProposalId,
                        ToolContractIds.BuildingLifecycleProposal,
                        BuildingLifecycleCodec.Encode(proposal));
                });

        internal static bool ShouldRunOriginal(CopySettingsProposal proposal)
            => ShouldRunOriginal(() => proposal);

        internal static bool ShouldRunOriginal(Func<CopySettingsProposal> capture)
            => Enter(
                bindings => bindings.CopySettings,
                CopySettingsProposalId,
                () => Native(
                    CopySettingsProposalId,
                    ToolContractIds.CopySettingsProposal,
                    CopySettingsCodec.Encode(Capture(capture, "copy-settings"))));

        internal static bool ShouldRunOriginal(MoveProposal proposal)
            => ShouldRunOriginal(() => proposal);

        internal static bool ShouldRunOriginal(Func<MoveProposal> capture)
            => Enter(
                bindings => bindings.Move,
                MoveProposalId,
                () => Native(
                    MoveProposalId,
                    ToolContractIds.MoveProposal,
                    MoveCodec.Encode(Capture(capture, "move"))));

        internal static bool ShouldRunOriginal(EntityPriorityProposal proposal)
            => ShouldRunOriginal(() => proposal);

        internal static bool ShouldRunOriginal(Func<EntityPriorityProposal> capture)
            => Enter(
                bindings => bindings.EntityPriority,
                EntityPriorityProposalId,
                () => Native(
                    EntityPriorityProposalId,
                    ToolContractIds.EntityPriorityProposal,
                    EntityPriorityCodec.Encode(Capture(capture, "entity-priority"))));

        internal static string NextCausalKey(string proposalFamily)
        {
            if (string.IsNullOrWhiteSpace(proposalFamily))
                throw new ArgumentException("Proposal family is required.", nameof(proposalFamily));

            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException("Tool proposal causal sequence overflowed.");

            return proposalFamily + ":" + sequence.ToString(CultureInfo.InvariantCulture);
        }

        private static bool Enter(
            Func<ToolHarmonyIngressBindings, HarmonyIngressBinding> selectIngress,
            ProposalRegistryId proposalId,
            Func<NativeProposal> capture)
        {
            if (selectIngress == null)
                throw new ArgumentNullException(nameof(selectIngress));
            if (!TryGetBindings(out ToolHarmonyIngressBindings bindings))
                return true;
            return Enter(selectIngress(bindings), proposalId, capture);
        }

        private static bool Enter(
            HarmonyIngressBinding ingress,
            ProposalRegistryId proposalId,
            Func<NativeProposal> capture)
        {
            if (!HasProposalRoute(ingress, proposalId))
                throw new InvalidOperationException(
                    "Tool ingress uses a different proposal registration.");
            return NativeHarmonyBootstrap.ShouldRunOriginal(ingress, capture);
        }

        private static TProposal Capture<TProposal>(
            Func<TProposal> capture,
            string proposalKind)
            where TProposal : class
        {
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            return capture() ?? throw new InvalidOperationException(
                "Tool ingress did not produce a typed " + proposalKind + "proposal.");
        }

        private static bool HasProposalRoute(
            HarmonyIngressBinding ingress,
            ProposalRegistryId proposalId)
        {
            if (ingress == null) throw new ArgumentNullException(nameof(ingress));
            foreach (HarmonyIngressRoute route in ingress.Routes)
                if (route.ProposalId.Equals(proposalId)) return true;
            return false;
        }

        private static NativeProposal Native(
            ProposalRegistryId proposalId,
            string proposalFamily,
            ImmutablePayload payload)
            => new(proposalId, NextCausalKey(proposalFamily), payload);

        private static HarmonyIngressBinding Ingress(
            ToolHarmonyIngressBindings bindings,
            CellRangeToolAction action)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            return action switch
            {
                CellRangeToolAction.Attack => bindings.Attack,
                CellRangeToolAction.Capture => bindings.Capture,
                CellRangeToolAction.Cancel => bindings.CellDrag(CellDragToolKind.Cancel),
                CellRangeToolAction.Clear => bindings.CellDrag(CellDragToolKind.Clear),
                CellRangeToolAction.Deconstruct =>
                    bindings.CellDrag(CellDragToolKind.Deconstruct),
                CellRangeToolAction.Disinfect =>
                    bindings.CellDrag(CellDragToolKind.Disinfect),
                CellRangeToolAction.EmptyPipe =>
                    bindings.CellDrag(CellDragToolKind.EmptyPipe),
                CellRangeToolAction.Harvest =>
                    bindings.CellDrag(CellDragToolKind.Harvest),
                CellRangeToolAction.Mop => bindings.CellDrag(CellDragToolKind.Mop),
                CellRangeToolAction.CellPriority =>
                    bindings.CellDrag(CellDragToolKind.Prioritize),
                CellRangeToolAction.Disconnect => bindings.Disconnect,
                CellRangeToolAction.Dig => bindings.Dig,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
        }

        private static bool TryGetBindings(out ToolHarmonyIngressBindings bindings)
            => NativeHarmonyBootstrap.TryGetToolIngressBindings(out bindings);
    }
}
