using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.GameBridge.Build
{
    /// <summary>Only consecutive, orthogonally adjacent path cells share edges.</summary>
    public static class UtilityPathConnections
    {
        public const int MaximumCells = 128;

        public static int[] Create(IReadOnlyList<int> cells, int width)
        {
            if (cells == null || cells.Count == 0 || cells.Count > MaximumCells || width <= 0)
                throw new ArgumentException("A utility path requires 1 to 128 cells and a valid grid width.");
            var masks = new int[cells.Count];
            var seen = new HashSet<int>();
            for (int index = 0; index < cells.Count; index++)
            {
                int cell = cells[index];
                if (cell < 0 || !seen.Add(cell))
                    throw new ArgumentException("Utility path cells must be valid and unique.");
                if (index == 0) continue;
                int previous = cells[index - 1];
                int dx = cell % width - previous % width;
                int dy = cell / width - previous / width;
                if (Math.Abs(dx) + Math.Abs(dy) != 1)
                    throw new ArgumentException("Utility path cells must be orthogonally adjacent.");
                // Matches the game's UtilityConnections flag values.
                int forward = dx == 1 ? 2 : dx == -1 ? 1 : dy == 1 ? 4 : 8;
                int inverse = dx == 1 ? 1 : dx == -1 ? 2 : dy == 1 ? 8 : 4;
                masks[index - 1] |= forward;
                masks[index] |= inverse;
            }
            return masks;
        }
    }
}
