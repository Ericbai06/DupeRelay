using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal static class NativeToolRegistrationIds
    {
        internal static readonly ProposalRegistryId BuildProposal = new(
            ToolContractIds.BuildProposal);
        internal static readonly ProposalRegistryId CellRangeProposal = new(
            ToolContractIds.CellRangeProposal);
        internal static readonly ProposalRegistryId BuildingLifecycleProposal = new(
            ToolContractIds.BuildingLifecycleProposal);
        internal static readonly ProposalRegistryId CopySettingsProposal = new(
            ToolContractIds.CopySettingsProposal);
        internal static readonly ProposalRegistryId MoveProposal = new(
            ToolContractIds.MoveProposal);
        internal static readonly ProposalRegistryId EntityPriorityProposal = new(
            ToolContractIds.EntityPriorityProposal);

        internal static readonly RegistryId AreaAttackCommit = new(
            ToolContractIds.AreaAttackCommit);
        internal static readonly RegistryId AreaCaptureCommit = new(
            ToolContractIds.AreaCaptureCommit);
        internal static readonly RegistryId CellDragCancelCommit = new(
            ToolContractIds.CellDragCancelCommit);
        internal static readonly RegistryId CellDragClearCommit = new(
            ToolContractIds.CellDragClearCommit);
        internal static readonly RegistryId CellDragDeconstructCommit = new(
            ToolContractIds.CellDragDeconstructCommit);
        internal static readonly RegistryId CellDragDisinfectCommit = new(
            ToolContractIds.CellDragDisinfectCommit);
        internal static readonly RegistryId CellDragEmptyPipeCommit = new(
            ToolContractIds.CellDragEmptyPipeCommit);
        internal static readonly RegistryId CellDragHarvestCommit = new(
            ToolContractIds.CellDragHarvestCommit);
        internal static readonly RegistryId CellDragMopCommit = new(
            ToolContractIds.CellDragMopCommit);
        internal static readonly RegistryId CellDragPrioritizeCommit = new(
            ToolContractIds.CellDragPrioritizeCommit);
        internal static readonly RegistryId DisconnectCommit = new(
            ToolContractIds.DisconnectCommit);
        internal static readonly RegistryId DigCommit = new(
            ToolContractIds.DigCommit);
        internal static readonly RegistryId BuildingQueueDeconstructionCommit = new(
            ToolContractIds.BuildingQueueDeconstructionCommit);
        internal static readonly RegistryId BuildingCancelDeconstructionCommit = new(
            ToolContractIds.BuildingCancelDeconstructionCommit);
        internal static readonly RegistryId BuildingCancelConstructionCommit = new(
            ToolContractIds.BuildingCancelConstructionCommit);
        internal static readonly RegistryId CopySettingsCommit = new(
            ToolContractIds.CopySettingsCommit);
        internal static readonly RegistryId MoveMonitorCommit = new(
            ToolContractIds.MoveMonitorCommit);
        internal static readonly RegistryId MoveMovableCommit = new(
            ToolContractIds.MoveMovableCommit);
        internal static readonly RegistryId EntityPriorityCommit = new(
            ToolContractIds.EntityPriorityCommit);
        internal static readonly RegistryId BuildCommit = new(
            ToolContractIds.BuildCommit);
    }
}
