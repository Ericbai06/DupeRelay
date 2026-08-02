using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59SnapshotArtifactAdapter :
        ISnapshotArtifactPort,
        ICanonicalNativeSaveObservationSource
    {
        public string ActiveArtifactId
            => Path.GetFileNameWithoutExtension(SaveLoader.GetActiveSaveFilePath());

        public string ResolveDownloadedArtifactPath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("Save file name is required.", nameof(fileName));
            string savePath = SaveLoader.GetCloudSavesDefault()
                ? SaveLoader.GetCloudSavePrefix()
                : SaveLoader.GetSavePrefixAndCreateFolder();
            string name = Path.GetFileNameWithoutExtension(fileName);
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException(
                    "Save file name must contain an artifact name.", nameof(fileName));
            return CombineWithinSaveRoot(savePath, name, $"{name}.sav");
        }

        private static string CombineWithinSaveRoot(
            string saveRoot,
            string artifactDirectoryName,
            string artifactFileName)
        {
            if (string.IsNullOrWhiteSpace(saveRoot))
                throw new InvalidOperationException("U59 has no save artifact root.");

            string absoluteRoot = Path.GetFullPath(saveRoot);
            string absoluteDirectory = Path.GetFullPath(
                Path.Combine(absoluteRoot, artifactDirectoryName));
            string absolutePath = Path.GetFullPath(
                Path.Combine(absoluteDirectory, artifactFileName));
            if (!IsWithinRoot(absoluteRoot, absoluteDirectory)
                || !IsWithinRoot(absoluteRoot, absolutePath))
            {
                throw new IOException(
                    $"Unable to access \"{absolutePath}\" outside of \"{absoluteRoot}\".");
            }

            return absolutePath;
        }

        private static bool IsWithinRoot(string absoluteRoot, string absolutePath)
        {
            if (string.Equals(absoluteRoot, absolutePath, StringComparison.Ordinal))
                return true;

            string rootPrefix = absoluteRoot.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return absolutePath.StartsWith(rootPrefix, StringComparison.Ordinal);
        }

        public SnapshotArtifact Capture(SnapshotCaptureRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            string path = SaveLoader.GetActiveSaveFilePath();
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException(
                    "U59 has no active save artifact path.");
            SaveLoader.Instance.Save(path);
            byte[] bytes = File.ReadAllBytes(path);
            var identity = new SnapshotArtifactIdentity(
                request.ArtifactId,
                request.CanonicalGeneration,
                StableDigest.Sha256(bytes));
            return new SnapshotArtifact(identity, bytes);
        }

        public ImmutableDigest ObserveNativeSaveDigest()
        {
            string path = SaveLoader.GetActiveSaveFilePath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    "U59 has no readable active save artifact.");
            return StableDigest.Sha256(File.ReadAllBytes(path));
        }
    }
}
