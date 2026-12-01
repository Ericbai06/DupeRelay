using System;
using System.Collections.Generic;

namespace OniAgentMcp
{
    // Path ordering is meaningful: unlike area tools, duplicates must not be silently removed.
    internal static class UtilityPathContract
    {
        internal static void Validate(IReadOnlyList<int> cells, int gridWidth)
        {
            if (cells == null || cells.Count < 1 || cells.Count > 128 || gridWidth <= 0)
                throw new BridgeException("INVALID_ARGUMENT", "Utility cells must contain 1..128 cells in an initialized grid.");
            var seen = new HashSet<int>();
            for (int index = 0; index < cells.Count; index++)
            {
                int cell = cells[index];
                if (cell < 0 || !seen.Add(cell))
                    throw new BridgeException("INVALID_ARGUMENT", "Utility paths cannot contain duplicate or negative cells.");
                if (index == 0) continue;
                int previous = cells[index - 1];
                int distance = Math.Abs(cell % gridWidth - previous % gridWidth) + Math.Abs(cell / gridWidth - previous / gridWidth);
                if (distance != 1)
                    throw new BridgeException("INVALID_ARGUMENT", "Utility cells must be ordered as one continuous orthogonally adjacent path.");
            }
        }

        internal static bool RequiresConstruction(IReadOnlyList<bool> matchingExistingCells)
        {
            foreach (bool matches in matchingExistingCells) if (!matches) return true;
            return false;
        }
    }
}
