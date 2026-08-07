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

        internal SaveArtifactSummary(
            string artifactId,
            string displayName,
            int cycle,
            System.DateTime lastWriteTimeUtc,
            string dlcMarker)
        {
            ArtifactId = Require(artifactId, nameof(artifactId));
            DisplayName = Require(displayName, nameof(displayName));
            Cycle = cycle;
            LastWriteTimeUtc = lastWriteTimeUtc.ToUniversalTime();
            DlcMarker = Require(dlcMarker, nameof(dlcMarker));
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
