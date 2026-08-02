using System;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class WorldSnapshotValidationResult
    {
        public bool Succeeded { get; }
        public int ValidatedCellCount { get; }
        public string FailureDetail { get; }

        private WorldSnapshotValidationResult(
            bool succeeded,
            int validatedCellCount,
            string failureDetail)
        {
            if (validatedCellCount < 0)
                throw new ArgumentOutOfRangeException(nameof(validatedCellCount));
            Succeeded = succeeded;
            ValidatedCellCount = validatedCellCount;
            FailureDetail = failureDetail ?? string.Empty;
        }

        public static WorldSnapshotValidationResult Success(int validatedCellCount)
            => new(true, validatedCellCount, string.Empty);

        public static WorldSnapshotValidationResult Failure(
            int validatedCellCount,
            string failureDetail)
            => new(false, validatedCellCount, failureDetail);
    }
}
