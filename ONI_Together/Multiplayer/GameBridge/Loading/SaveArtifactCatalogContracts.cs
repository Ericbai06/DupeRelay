using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class SaveArtifactSummary
    {
        public string ArtifactId { get; }
        public string DisplayName { get; }
        public int Cycle { get; }
        public System.DateTime LastWriteTimeUtc { get; }
        public string DlcMarker { get; }

        /// <summary>
        /// Whether this colony can be opened under the DLC the game is running
        /// right now. The game's own load screen disables a save it cannot
        /// open; hosting one anyway loaded a world the management menu could
        /// not build, and ONI blamed the mod and switched it off.
        /// </summary>
        public bool IsHostable { get; }

        /// <summary>What the player has to change, empty when hostable.</summary>
        public string HostBlockReason { get; }

        internal SaveArtifactSummary(
            string artifactId,
            string displayName,
            int cycle,
            System.DateTime lastWriteTimeUtc,
            string dlcMarker,
            bool isHostable = true,
            string hostBlockReason = "")
        {
            ArtifactId = Require(artifactId, nameof(artifactId));
            DisplayName = Require(displayName, nameof(displayName));
            Cycle = cycle;
            LastWriteTimeUtc = lastWriteTimeUtc.ToUniversalTime();
            DlcMarker = Require(dlcMarker, nameof(dlcMarker));
            IsHostable = isHostable;
            HostBlockReason = hostBlockReason ?? string.Empty;
            if (!IsHostable && HostBlockReason.Length == 0)
                throw new ArgumentException(
                    "A save that cannot be hosted must say why.",
                    nameof(hostBlockReason));
        }

        private static string Require(string value, string parameterName)
            => string.IsNullOrWhiteSpace(value)
                ? throw new ArgumentException(
                    "Save artifact value is required.", parameterName)
                : value;
    }

    public sealed class SaveArtifactIdentity
    {
        public string ArtifactId { get; }

        internal string SourcePath { get; }

        internal SaveArtifactIdentity(string artifactId, string sourcePath)
        {
            ArtifactId = Require(artifactId, nameof(artifactId));
            SourcePath = Require(sourcePath, nameof(sourcePath));
        }

        private static string Require(string value, string parameterName)
            => string.IsNullOrWhiteSpace(value)
                ? throw new ArgumentException(
                    "Save artifact value is required.", parameterName)
                : value;
    }

    public interface ISaveArtifactCatalogPort
    {
        IReadOnlyList<SaveArtifactSummary> ListHostableArtifacts();
        bool TryResolve(string artifactId, out SaveArtifactIdentity identity);
    }
}
