using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.Integration.Modules.Tools
{
    internal static class ToolsExecutionContracts
    {
        internal static SyncCommandDescriptor Require(RegistryId registrationId)
        {
            if (registrationId == null)
                throw new ArgumentNullException(nameof(registrationId));

            string handlerId = registrationId.Value switch
            {
                ToolContractIds.AreaAttackCommit => ToolContractIds.AreaAttackCommit,
                ToolContractIds.AreaCaptureCommit => ToolContractIds.AreaCaptureCommit,
                ToolContractIds.CellDragCancelCommit => ToolContractIds.CellDragCancelCommit,
                ToolContractIds.CellDragClearCommit => ToolContractIds.CellDragClearCommit,
                ToolContractIds.CellDragDeconstructCommit =>
                    ToolContractIds.CellDragDeconstructCommit,
                ToolContractIds.CellDragDisinfectCommit =>
                    ToolContractIds.CellDragDisinfectCommit,
                ToolContractIds.CellDragEmptyPipeCommit =>
                    ToolContractIds.CellDragEmptyPipeCommit,
                ToolContractIds.CellDragHarvestCommit =>
                    ToolContractIds.CellDragHarvestCommit,
                ToolContractIds.CellDragMopCommit => ToolContractIds.CellDragMopCommit,
                ToolContractIds.CellDragPrioritizeCommit =>
                    ToolContractIds.CellDragPrioritizeCommit,
                ToolContractIds.DisconnectCommit => ToolContractIds.DisconnectCommit,
                ToolContractIds.DigCommit => ToolContractIds.DigCommit,
                ToolContractIds.BuildingQueueDeconstructionCommit =>
                    ToolContractIds.BuildingQueueDeconstructionCommit,
                ToolContractIds.BuildingCancelDeconstructionCommit =>
                    ToolContractIds.BuildingCancelDeconstructionCommit,
                ToolContractIds.BuildingCancelConstructionCommit =>
                    ToolContractIds.BuildingCancelConstructionCommit,
                ToolContractIds.CopySettingsCommit => ToolContractIds.CopySettingsCommit,
                ToolContractIds.MoveMonitorCommit => ToolContractIds.MoveMonitorCommit,
                ToolContractIds.MoveMovableCommit => ToolContractIds.MoveMovableCommit,
                ToolContractIds.EntityPriorityCommit => ToolContractIds.EntityPriorityCommit,
                ToolContractIds.BuildCommit => ToolContractIds.BuildCommit,
                _ => throw new InvalidOperationException(
                    "No exact tool execution registration exists for "
                    + registrationId.Value + ".")
            };

            return new SyncCommandDescriptor(
                handlerId,
                "tools.execution-schema.v1/" + handlerId,
                "tools.command-binding.v1/" + handlerId);
        }
    }
}
