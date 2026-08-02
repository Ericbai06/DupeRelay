using System;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public enum ProductionCompositionTerminalCode
    {
        DuplicateCreate = 1,
        DuplicateInstall = 2,
        AlreadyTornDown = 3,
        NativeRuntimeUnavailable = 4,
        NativeLayoutProviderUnavailable = 5,
        RootCompositionIncomplete = 6
    }

    public sealed class ProductionCompositionTerminalReason
    {
        public ProductionCompositionTerminalCode Code { get; }
        public string Seam { get; }
        public string DetailId { get; }

        internal ProductionCompositionTerminalReason(
            ProductionCompositionTerminalCode code,
            string seam,
            string detailId)
        {
            if (!Enum.IsDefined(typeof(ProductionCompositionTerminalCode), code))
                throw new ArgumentOutOfRangeException(nameof(code));
            if (string.IsNullOrWhiteSpace(seam))
                throw new ArgumentException("Composition seam is required.", nameof(seam));
            if (string.IsNullOrWhiteSpace(detailId))
                throw new ArgumentException("Composition detail id is required.", nameof(detailId));
            Code = code;
            Seam = seam;
            DetailId = detailId;
        }

        public override string ToString()
            => Code + "@" + Seam + ":" + DetailId;
    }

    public sealed class ProductionCompositionTerminalException
        : InvalidOperationException
    {
        public ProductionCompositionTerminalReason Reason { get; }

        internal ProductionCompositionTerminalException(
            ProductionCompositionTerminalReason reason,
            Exception inner = null)
            : base(BuildMessage(reason), inner)
        {
            Reason = reason ?? throw new ArgumentNullException(nameof(reason));
        }

        private static string BuildMessage(
            ProductionCompositionTerminalReason reason)
            => "Production composition is terminal: "
                + (reason ?? throw new ArgumentNullException(nameof(reason)));
    }

    internal static class ProductionCompositionTerminal
    {
        internal static ProductionCompositionTerminalException Create(
            ProductionCompositionTerminalCode code,
            string seam,
            string detailId,
            Exception inner = null)
            => new ProductionCompositionTerminalException(
                new ProductionCompositionTerminalReason(code, seam, detailId),
                inner);
    }
}
