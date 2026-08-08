using System;
using System.Collections.Generic;
using System.IO;
using Klei;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeSnapshotArtifactAdapter :
        ISnapshotArtifactPort,
        ISaveArtifactCatalogPort,
        ICanonicalNativeSaveObservationSource
    {
        private const bool IncludeAutoSaveArtifacts = true;
        private const string BaseGameDlcMarker = "Base game";

        public string ActiveArtifactId
            => ResolveArtifactId(
                SaveLoader.GetActiveSaveFilePath(),
                ResolveSaveRoot());

        public IReadOnlyList<SaveArtifactSummary> ListHostableArtifacts()
        {
            var summaries = new List<SaveArtifactSummary>();
            foreach (CatalogRecord record in ReadCatalogRecords())
                summaries.Add(record.Summary);
            summaries.Sort(CompareByNewestWriteTime);
            return summaries.AsReadOnly();
        }

        public bool TryResolve(
            string artifactId,
            out SaveArtifactIdentity identity)
        {
            identity = null;
            if (string.IsNullOrWhiteSpace(artifactId))
                return false;
            foreach (CatalogRecord record in ReadCatalogRecords())
            {
                if (!string.Equals(
                        record.Summary.ArtifactId,
                        artifactId,
                        StringComparison.Ordinal))
                    continue;
                identity = record.Identity;
                return true;
            }
            return false;
        }

        public bool TryDescribeActiveArtifact(out string artifactId)
        {
            artifactId = null;
            try
            {
                string path = SaveLoader.GetActiveSaveFilePath();
                if (string.IsNullOrWhiteSpace(path) || SaveLoader.Instance == null)
                    return false;
                artifactId = ResolveArtifactId(path, ResolveSaveRoot());
                return !string.IsNullOrWhiteSpace(artifactId);
            }
            catch (Exception)
            {
                artifactId = null;
                return false;
            }
        }

        private static int CompareByNewestWriteTime(
            SaveArtifactSummary left,
            SaveArtifactSummary right)
            => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc);

        private static IEnumerable<CatalogRecord> ReadCatalogRecords()
        {
            string root = ResolveSaveRoot();
#if DEBUG
            ProductionLog.Log(
                "[U8-probe] Save catalog root=" + (root ?? "<null>")
                + " exists=" + (root != null && Directory.Exists(root)));
#endif
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                yield break;

            List<SaveLoader.SaveFileEntry> entries;
            try
            {
                entries = SaveLoader.GetSaveFiles(
                    root,
                    IncludeAutoSaveArtifacts,
                    SearchOption.AllDirectories);
#if DEBUG
                ProductionLog.Log(
                    "[U8-probe] Save catalog entries="
                    + (entries == null ? "<null>" : entries.Count.ToString()));
#endif
            }
            catch (Exception exception)
            {
#if DEBUG
                ProductionLog.LogError(
                    "[U8-probe] Save catalog enumeration failed: "
                    + exception.GetType().FullName + ": " + exception.Message);
#endif
                yield break;
            }

            foreach (SaveLoader.SaveFileEntry entry in entries)
            {
#if DEBUG
                ProductionLog.Log(
                    "[U8-probe] Save catalog entry=" + (entry.path ?? "<null>"));
#endif
                if (TryReadCatalogRecord(entry, root, out CatalogRecord record))
                    yield return record;
            }
        }

        private static string ResolveSaveRoot()
        {
            try
            {
                return SaveLoader.GetCloudSavesDefault()
                    ? SaveLoader.GetCloudSavePrefix()
                    : SaveLoader.GetSavePrefix();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool TryReadCatalogRecord(
            SaveLoader.SaveFileEntry entry,
            string root,
            out CatalogRecord record)
        {
            record = null;
            string path = entry.path;
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return false;
                if (SaveLoader.IsSaveAuto(path))
                    return false;
                SaveGame.GameInfo info = SaveGame.GetHeader(
                    new FastReader(File.ReadAllBytes(path)),
                    out SaveGame.Header header,
                    Path.GetFileName(path));
                string artifactId = ResolveArtifactId(path, root);
                string displayName = string.IsNullOrWhiteSpace(info.baseName)
                    ? Path.GetFileNameWithoutExtension(path)
                    : info.baseName;
                string dlcMarker = DescribeDlc(info.dlcIds);
                var summary = new SaveArtifactSummary(
                    artifactId,
                    displayName,
                    info.numberOfCycles,
                    entry.timeStamp,
                    dlcMarker);
                record = new CatalogRecord(
                    summary,
                    new SaveArtifactIdentity(artifactId, path));
#if DEBUG
                ProductionLog.Log(
                    "[U8-probe] Save catalog parsed artifact=" + artifactId
                    + " cycles=" + info.numberOfCycles);
#endif
                return true;
            }
            catch (Exception exception)
            {
#if DEBUG
                ProductionLog.LogError(
                    "[U8-probe] Save catalog parse failed path="
                    + (path ?? "<null>") + ": " + exception.GetType().FullName
                    + ": " + exception.Message);
#endif
                return false;
            }
        }

        private static string ResolveArtifactId(string path, string root)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            if (!string.IsNullOrWhiteSpace(root))
            {
                string absoluteRoot = Path.GetFullPath(root)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string absolutePath = Path.GetFullPath(path);
                if (absolutePath.StartsWith(absoluteRoot, StringComparison.Ordinal))
                {
                    string relativePath = absolutePath.Substring(absoluteRoot.Length);
                    string extension = Path.GetExtension(relativePath);
                    if (!string.IsNullOrWhiteSpace(extension))
                        relativePath = relativePath.Substring(
                            0, relativePath.Length - extension.Length);
                    return relativePath.Replace(
                        Path.DirectorySeparatorChar, '/').Replace(
                        Path.AltDirectorySeparatorChar, '/');
                }
            }
            return Path.GetFileNameWithoutExtension(path);
        }

        private static string DescribeDlc(List<string> dlcIds)
        {
            if (dlcIds == null || dlcIds.Count == 0)
                return BaseGameDlcMarker;

            var validDlcIds = new List<string>();
            foreach (string dlcId in dlcIds)
            {
                if (!string.IsNullOrWhiteSpace(dlcId))
                    validDlcIds.Add(dlcId.Trim());
            }

            return validDlcIds.Count == 0
                ? BaseGameDlcMarker
                : string.Join(", ", validDlcIds);
        }

        private sealed class CatalogRecord
        {
            internal SaveArtifactSummary Summary { get; }
            internal SaveArtifactIdentity Identity { get; }

            internal CatalogRecord(
                SaveArtifactSummary summary,
                SaveArtifactIdentity identity)
            {
                Summary = summary ?? throw new ArgumentNullException(nameof(summary));
                Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            }
        }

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
                throw new InvalidOperationException("Native has no save artifact root.");

            string absoluteRoot = Path.GetFullPath(saveRoot);
            string absoluteDirectory = Path.GetFullPath(
                Path.Combine(absoluteRoot, artifactDirectoryName));
            string absolutePath = Path.GetFullPath(
                Path.Combine(absoluteDirectory, artifactFileName));
            if (!IsWithinRoot(absoluteRoot, absoluteDirectory)
                || !IsWithinRoot(absoluteRoot, absolutePath))
            {
                throw new IOException(
                    $"Unable to access \"{absolutePath}\"outside of \"{absoluteRoot}\".");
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
            string activePath = SaveLoader.GetActiveSaveFilePath();
            if (string.IsNullOrWhiteSpace(activePath))
                throw new InvalidOperationException(
                    "Native has no active save artifact path.");
            string temporaryPath = Path.Combine(
                Path.GetTempPath(),
                "ONI_Together_snapshot_" + Guid.NewGuid().ToString("N") + ".sav");
            try
            {
                ProductionLog.Log(
                    "[U8-probe] Snapshot capture Save begin activePath="
                    + activePath + " temporaryPath=" + temporaryPath);
                SaveLoader.Instance.Save(temporaryPath);
                if (!File.Exists(temporaryPath))
                    throw new IOException(
                        "Native snapshot capture did not create its temporary save.");
                byte[] bytes = File.ReadAllBytes(temporaryPath);
                ProductionLog.Log("[U8-probe] Snapshot capture bytes read length="
                    + bytes.Length);
                var identity = new SnapshotArtifactIdentity(
                    request.ArtifactId,
                    request.CanonicalGeneration,
                    StableDigest.Sha256(bytes));
                return new SnapshotArtifact(identity, bytes);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        public ImmutableDigest ObserveNativeSaveDigest()
        {
            string path = SaveLoader.GetActiveSaveFilePath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    "Native has no readable active save artifact.");
            return StableDigest.Sha256(File.ReadAllBytes(path));
        }
    }
}
