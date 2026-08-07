using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal static class NativeToolExecutionKinds
    {
        internal const int Build = 2001;
        internal const int AreaAttack = 2002;
        internal const int AreaCapture = 2003;
        internal const int CellDragCancel = 2004;
        internal const int CellDragClear = 2005;
        internal const int CellDragDeconstruct = 2006;
        internal const int CellDragDisinfect = 2007;
        internal const int CellDragEmptyPipe = 2008;
        internal const int CellDragHarvest = 2009;
        internal const int CellDragMop = 2010;
        internal const int CellDragPrioritize = 2011;
        internal const int Disconnect = 2012;
        internal const int Dig = 2013;
        internal const int BuildingQueueDeconstruction = 2014;
        internal const int BuildingCancelDeconstruction = 2015;
        internal const int BuildingCancelConstruction = 2016;
        internal const int CopySettings = 2017;
        internal const int MoveMonitor = 2018;
        internal const int MoveMovable = 2019;
        internal const int EntityPriority = 2020;
    }

    internal static class NativeToolExecutionContracts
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
                    "No exact Native tool execution registration exists for "
                    + registrationId.Value + ".")
            };

            return new SyncCommandDescriptor(
                handlerId,
                "tools.execution-schema.v1/" + handlerId,
                "tools.command-binding.v1/" + handlerId);
        }
    }
}
