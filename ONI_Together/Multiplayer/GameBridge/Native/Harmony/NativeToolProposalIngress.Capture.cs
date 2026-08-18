using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Composition;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Tools;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static partial class NativeToolProposalIngress
    {
        /// <summary>
        /// Internal, not private: the agent bridge drives the same twelve cell
        /// tools (dig, cancel, deconstruct, mop, harvest, priority...) and must
        /// build the proposal exactly the way a player's drag does, rather than
        /// keeping a second, drifting copy of these rules.
        /// </summary>
        internal static CellRangeToolProposal CreateCellRangeProposal(
            CellRangeToolAction action,
            WorldPosition min,
            WorldPosition max,
            int distanceFromOrigin,
            int animationDelay,
            ToolPriority priority,
            IEnumerable<string> enabledFilters)
        {
            int cellStart = Grid.PosToCell(new Vector3(min.X, min.Y, min.Z));
            int cellEnd = Grid.PosToCell(new Vector3(max.X, max.Y, max.Z));
            if (!Grid.IsValidCell(cellStart) || !Grid.IsValidCell(cellEnd))
                throw new InvalidOperationException(
                    "Native cell-range ingress received an invalid range.");
            if (Grid.WorldIdx[cellStart] != Grid.WorldIdx[cellEnd])
                throw new InvalidOperationException(
                    "Native cell-range ingress crossed world boundaries.");
            return new CellRangeToolProposal(
                action,
                Grid.WorldIdx[cellStart],
                cellStart,
                cellEnd,
                min,
                max,
                distanceFromOrigin,
                animationDelay,
                priority,
                enabledFilters);
        }

        private static NativeProposal EncodeCellRange(CellRangeToolProposal proposal)
            => new(
                NativeToolRegistrationIds.CellRangeProposal,
                NextCausalKey(NativeToolRegistrationIds.CellRangeProposal),
                CellRangeCodec.Encode(proposal));

        private static SyncTargetId CaptureTarget(
            GameObject gameObject,
            CommandScope scope)
        {
            if (!NativeWorldProposalTargetCapture.TryCapture(
                    gameObject,
                    scope,
                    out SyncTargetId target))
                throw new InvalidOperationException(
                    "Native tool ingress could not capture its typed target.");
            return target;
        }

        private static WorldPosition CellPosition(int cell)
        {
            if (!Grid.IsValidCell(cell))
                throw new InvalidOperationException(
                    "Native tool ingress received an invalid cell.");
            Vector3 position = Grid.CellToPosCCC(cell, Grid.SceneLayer.Background);
            return new WorldPosition(position.x, position.y, position.z);
        }

        private static WorldPosition Position(Vector2 position)
            => new(position.x, position.y, 0f);

        private static WorldPosition RegularizedPosition(
            Vector2 position,
            bool minimize)
        {
            int cell = Grid.PosToCell(position);
            if (!Grid.IsValidCell(cell))
                throw new InvalidOperationException(
                    "Native area ingress received an invalid cell range.");
            Vector3 center = Grid.CellToPosCCC(
                cell,
                Grid.SceneLayer.Background);
            float half = Grid.HalfCellSizeInMeters;
            float direction = minimize ? -half : half;
            return new WorldPosition(center.x + direction, center.y + direction, 0f);
        }

        private static CellRangeToolAction ToAction(CellDragToolKind kind)
            => kind switch
            {
                CellDragToolKind.Cancel => CellRangeToolAction.Cancel,
                CellDragToolKind.Clear => CellRangeToolAction.Clear,
                CellDragToolKind.Deconstruct => CellRangeToolAction.Deconstruct,
                CellDragToolKind.Disinfect => CellRangeToolAction.Disinfect,
                CellDragToolKind.EmptyPipe => CellRangeToolAction.EmptyPipe,
                CellDragToolKind.Harvest => CellRangeToolAction.Harvest,
                CellDragToolKind.Mop => CellRangeToolAction.Mop,
                CellDragToolKind.Prioritize => CellRangeToolAction.CellPriority,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };

        private static IReadOnlyList<string> CaptureEnabledFilters(DragTool tool)
        {
            if (tool is not FilteredDragTool filtered)
                return Array.Empty<string>();
            return filtered.currentFilters
                .Where(filter => filter.state == ToolParameterMenu.ToggleState.On)
                .Select(filter => filter.name)
                .ToArray();
        }

        private static int[] UtilityPathCells(BaseUtilityBuildTool tool)
        {
            IEnumerable path = Traverse.Create(tool)
                .Field("path")
                .GetValue<IEnumerable>();
            if (path == null)
                throw new InvalidOperationException(
                    "Native utility build ingress has no path.");
            var cells = new List<int>();
            foreach (object node in path)
            {
                int cell = Traverse.Create(node).Field("cell").GetValue<int>();
                if (cells.Contains(cell))
                    throw new InvalidOperationException(
                        "Native utility build path contains a duplicate cell.");
                cells.Add(cell);
            }
            if (cells.Count == 0)
                throw new InvalidOperationException(
                    "Native utility build ingress has an empty path.");
            return cells.ToArray();
        }

        private static IEnumerable<string> ElementIds(IList<Tag> elements)
            => elements?.Select(element => element.Name)
                ?? throw new InvalidOperationException(
                    "Native build ingress has no selected elements.");

        /// <summary>
        /// The build contract requires a nonempty facade, and "no facade" is
        /// spelled with this sentinel. Internal, not private: the agent bridge
        /// submits build proposals through the same contract and must spell it
        /// the same way, or a caller who omits a facade -- the ordinary case,
        /// and what this repository's own building-lifecycle scenario sends --
        /// is refused for a field the player never fills in.
        /// </summary>
        internal static string NormalizeFacade(string facadeId)
            => string.IsNullOrWhiteSpace(facadeId)
                ? "DEFAULT_FACADE"
                : facadeId;

        private static ToolPriority ReadToolPriority()
        {
            PriorityScreen screen = ToolMenu.Instance?.PriorityScreen
                ?? throw new InvalidOperationException(
                    "Native tool priority screen is unavailable.");
            return ToToolPriority(screen.GetLastSelectedPriority());
        }

        private static ToolPriority ToToolPriority(PrioritySetting priority)
            => new((int)priority.priority_class, priority.priority_value);

        private static ToolPriority ReadBuildingPriority()
        {
            PrioritySetting priority;
            if (BuildMenu.Instance != null)
                priority = BuildMenu.Instance.GetBuildingPriority();
            else if (PlanScreen.Instance != null)
                priority = PlanScreen.Instance.GetBuildingPriority();
            else
                throw new InvalidOperationException(
                    "Native building priority screen is unavailable.");
            return ToToolPriority(priority);
        }

        private static string NextCausalKey(ProposalRegistryId proposalId)
        {
            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException(
                    "Native tool proposal sequence overflowed.");
            return proposalId.Value + ":"
                + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
