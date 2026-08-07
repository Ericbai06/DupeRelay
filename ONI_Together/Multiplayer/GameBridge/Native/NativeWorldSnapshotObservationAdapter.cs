using System;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeWorldSnapshotObservationAdapter
    {
        public WorldSnapshotValidationResult ValidateLoadedGrid()
        {
            int validated = 0;
            if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
                return WorldSnapshotValidationResult.Failure(
                    0,
                    "Native grid dimensions are unavailable.");
            if (ElementLoader.elements == null)
                return WorldSnapshotValidationResult.Failure(
                    0,
                    "Native element catalog is unavailable.");
            int length = checked(Grid.WidthInCells * Grid.HeightInCells);
            for (int cell = 0; cell < length; cell++)
            {
                if (!Grid.IsValidCell(cell))
                    continue;
                if (Grid.ElementIdx[cell] >= ElementLoader.elements.Count)
                    return Failure(validated, cell, "element index is outside the Native catalog");
                if (!FiniteNonNegative(Grid.Temperature[cell])
                    || !FiniteNonNegative(Grid.Mass[cell])
                    || Grid.DiseaseCount[cell] < 0)
                    return Failure(validated, cell, "cell payload is invalid");
                validated++;
            }
            return WorldSnapshotValidationResult.Success(validated);
        }

        private static bool FiniteNonNegative(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;

        private static WorldSnapshotValidationResult Failure(
            int validated,
            int index,
            string detail)
            => WorldSnapshotValidationResult.Failure(
                validated,
                $"Snapshot chunk index {index}: {detail}.");
    }
}
