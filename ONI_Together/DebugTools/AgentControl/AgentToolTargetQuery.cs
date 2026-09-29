#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    internal static class AgentToolTargetQuery
    {
        private const int ScanRadius = 8;
        private const int MaximumSelectedCells = 32;

        internal static AgentControlResponse Execute(AgentControlRequest request, JObject args)
        {
            if (Game.Instance == null || CameraController.Instance?.baseCamera == null)
                return Failure(request, "runtime_unavailable", "A loaded colony is required.");
            int center = Grid.PosToCell(CameraController.Instance.baseCamera.transform.position);
            if (!Grid.IsValidCell(center))
                return Failure(request, "runtime_unavailable", "The camera is outside the colony grid.");
            try
            {
                int[] cells = SelectCells(args, center);
                return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
                {
                    ["gridWidth"] = Grid.WidthInCells,
                    ["gridHeight"] = Grid.HeightInCells,
                    ["centerCell"] = center,
                    ["worldId"] = Grid.WorldIdx[center],
                    ["cells"] = new JArray(cells.Select(ObserveCell)),
                });
            }
            catch (ArgumentException error)
            {
                return Failure(request, "invalid_selector", error.Message);
            }
        }

        private static int[] SelectCells(JObject args, int center)
        {
            if (args == null || args.Properties().Any(p => p.Name != "cells"))
                throw new ArgumentException("Only an optional cells array is accepted.");
            if (args["cells"] == null)
                return WindowCells(center, Grid.WidthInCells, Grid.HeightInCells).ToArray();
            if (args["cells"] is not JArray selected || selected.Count == 0
                || selected.Count > MaximumSelectedCells)
                throw new ArgumentException("cells must contain between 1 and 32 unique grid indices.");
            var cells = new HashSet<int>();
            foreach (JToken item in selected)
            {
                if (item.Type != JTokenType.Integer || item.Value<long>() < 0
                    || item.Value<long>() >= Grid.CellCount)
                    throw new ArgumentException("Each cell must be a valid integer grid index.");
                if (!cells.Add(item.Value<int>()))
                    throw new ArgumentException("cells must not contain duplicates.");
            }
            return cells.OrderBy(cell => cell).ToArray();
        }

        internal static IEnumerable<int> WindowCells(int center, int width, int height)
        {
            int centerX = center % width;
            int centerY = center / width;
            for (int y = Math.Max(0, centerY - ScanRadius);
                y <= Math.Min(height - 1, centerY + ScanRadius); y++)
                for (int x = Math.Max(0, centerX - ScanRadius);
                    x <= Math.Min(width - 1, centerX + ScanRadius); x++)
                    yield return y * width + x;
        }

        private static JObject ObserveCell(int cell)
        {
            Grid.CellToXY(cell, out int x, out int y);
            GameObject building = Grid.Objects[cell, (int)ObjectLayer.Building];
            GameObject dig = Grid.Objects[cell, (int)ObjectLayer.DigPlacer];
            return new JObject
            {
                ["cell"] = cell, ["x"] = x, ["y"] = y,
                ["worldId"] = Grid.WorldIdx[cell],
                ["element"] = Grid.Element[cell]?.id.ToString(),
                ["mass"] = Grid.Mass[cell],
                ["visible"] = Grid.IsVisible(cell),
                ["solid"] = Grid.Solid[cell],
                ["foundation"] = Grid.Foundation[cell],
                ["building"] = building == null ? null : building.name,
                ["constructable"] = HasConstruction(cell),
                ["digPlaced"] = dig != null,
            };
        }

        private static bool HasConstruction(int cell)
        {
            for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
            {
                GameObject occupant = Grid.Objects[cell, layer];
                if (occupant != null && occupant.GetComponent<Constructable>() != null)
                    return true;
            }
            return false;
        }

        private static AgentControlResponse Failure(
            AgentControlRequest request, string code, string message)
            => AgentControlResponse.Fail(request.Id, request.Operation,
                AgentControlError.NonRetryable(code, message));
    }
}
#endif
