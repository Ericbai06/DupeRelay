using System;
using System.Collections.Generic;
using System.IO;
using Klei;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Runtime;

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
                // The only caller of this is the host path, and a colony the
                // current DLC configuration cannot open must not reach it --
                // however it was picked. Loading one crashed the management
                // menu, and ONI answers that by disabling the mod.
                if (!record.Summary.IsHostable)
                {
                    ProductionLog.LogWarning(
                        "Refusing to host a save the current DLC configuration"
                        + " cannot open: " + artifactId + " "
                        + record.Summary.HostBlockReason + ".");
                    return false;
                }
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
            ProductionLog.Debug(
                "[save-catalog] root=" + (root ?? "<null>")
                + " exists=" + (root != null && Directory.Exists(root)));
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                yield break;

            List<SaveLoader.SaveFileEntry> entries;
            try
            {
                entries = SaveLoader.GetSaveFiles(
                    root,
                    IncludeAutoSaveArtifacts,
                    SearchOption.AllDirectories);
                ProductionLog.Debug(
                    "[save-catalog] entries="
                    + (entries == null ? "<null>" : entries.Count.ToString()));
            }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "The save catalog could not be enumerated: "
                    + exception.GetType().FullName + ": " + exception.Message);
                yield break;
            }

            foreach (SaveLoader.SaveFileEntry entry in entries)
            {
                ProductionLog.Debug(
                    "[save-catalog] entry=" + (entry.path ?? "<null>"));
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
                bool hostable = IsHostableUnderCurrentDlc(
                    info, out string blockReason);
                var summary = new SaveArtifactSummary(
                    artifactId,
                    displayName,
                    info.numberOfCycles,
                    entry.timeStamp,
                    dlcMarker,
                    hostable,
                    blockReason);
                record = new CatalogRecord(
                    summary,
                    new SaveArtifactIdentity(artifactId, path));
                ProductionLog.Debug(
                    "[save-catalog] parsed artifact=" + artifactId
                    + " cycles=" + info.numberOfCycles);
                return true;
            }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "A save could not be read into the catalog: path="
                    + (path ?? "<null>") + ": " + exception.GetType().FullName
                    + ": " + exception.Message);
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

        /// <summary>
        /// Asks the game the same question its own load screen asks before it
        /// enables a save's load button.
        /// </summary>
        /// <remarks>
        /// The host list used to offer every colony on disk. Picking one the
        /// current DLC configuration cannot open loaded it anyway, and
        /// ManagementMenu.OnPrefabInit threw on content that was not there --
        /// which ONI reports as a mod crash and answers by switching the mod
        /// off. The rule belongs to the game, so read it from the game.
        /// </remarks>
        private static bool IsHostableUnderCurrentDlc(
            SaveGame.GameInfo info,
            out string blockReason)
        {
            if (info.IsCompatableWithCurrentDlcConfiguration(
                    out HashSet<string> toEnable,
                    out HashSet<string> toDisable))
            {
                blockReason = string.Empty;
                return true;
            }
            var parts = new List<string>();
            foreach (string dlcId in toEnable)
                parts.Add("enable " + DescribeDlcTitle(dlcId));
            foreach (string dlcId in toDisable)
                parts.Add("disable " + DescribeDlcTitle(dlcId));
            blockReason = parts.Count == 0
                ? "needs a different DLC setup"
                : "needs: " + string.Join(", ", parts);
            return false;
        }

        private static string DescribeDlcTitle(string dlcId)
        {
            if (string.IsNullOrWhiteSpace(dlcId))
                return "an unknown DLC";
            try
            {
                string title = DlcManager.GetDlcTitleNoFormatting(dlcId);
                return string.IsNullOrWhiteSpace(title) ? dlcId : title;
            }
            catch (Exception)
            {
                return dlcId;
            }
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

        /// <summary>
        /// The name every capture artifact carries, so the sweep below can
        /// recognise its own leftovers and nothing else.
        /// </summary>
        private const string CapturePrefix = "ONI_Together_snapshot_";

        public SnapshotArtifact Capture(SnapshotCaptureRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            SessionLoadingProgress.SetStage(SessionLoadingStage.CapturingSnapshot);
            var captureWatch = System.Diagnostics.Stopwatch.StartNew();
            string activePath = SaveLoader.GetActiveSaveFilePath();
            if (string.IsNullOrWhiteSpace(activePath))
            {
                SessionLoadingProgress.SetStage(SessionLoadingStage.Failed);
                throw new InvalidOperationException(
                    "Native has no active save artifact path.");
            }
            RetireEarlierCaptureArtifacts();
            string temporaryPath = Path.Combine(
                Path.GetTempPath(),
                CapturePrefix + Guid.NewGuid().ToString("N") + ".sav");
            try
            {
                ProductionLog.Debug(
                    "[snapshot-capture] save begin activePath="
                    + activePath + " temporaryPath=" + temporaryPath);
                using (Harmony.NativeSerializationTemperatureCachePatch.EnterSnapshotCapture())
                    SaveLoader.Instance.Save(temporaryPath);
                if (!File.Exists(temporaryPath))
                    throw new IOException(
                        "Native snapshot capture did not create its temporary save.");
                byte[] bytes = File.ReadAllBytes(temporaryPath);
                ProductionLog.Debug("[snapshot-capture] bytes read length="
                    + bytes.Length);
                var identity = new SnapshotArtifactIdentity(
                    request.ArtifactId,
                    request.CanonicalGeneration,
                    StableDigest.Sha256(bytes));
                return new SnapshotArtifact(identity, bytes);
            }
            catch
            {
                SessionLoadingProgress.SetStage(SessionLoadingStage.Failed);
                throw;
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
                ProductionLog.Log("[session-loading] native-save-capture elapsedMs="
                    + captureWatch.ElapsedMilliseconds);
            }
        }

        /// <summary>
        /// Drops the capture artifacts earlier host activations left behind.
        /// </summary>
        /// <remarks>
        /// The <c>finally</c> above deletes the save it wrote, but the game's
        /// own <c>Save</c> also hands the path to the timelapser, which
        /// renders a colony preview next to it as <c>.png</c> -- on the next
        /// frame, not inside the call, so by the time the delete runs the
        /// preview does not exist yet and by the time it does, nothing knows
        /// its name. One 1.2 MB image per host activation, kept for good:
        /// 185 of them, 223 MB, had collected on the machine this was found
        /// on. Nothing reads a capture artifact once its capture returned, so
        /// the next capture is the moment to drop the last one's. Only names
        /// this class produces are removed.
        /// </remarks>
        private static void RetireEarlierCaptureArtifacts()
        {
            try
            {
                foreach (string retiredCaptureArtifact in Directory.EnumerateFiles(
                             Path.GetTempPath(), CapturePrefix + "*"))
                {
                    try
                    {
                        File.Delete(retiredCaptureArtifact);
                    }
                    catch (Exception exception)
                    {
                        ProductionLog.Debug(
                            "[snapshot-capture] an earlier capture artifact could"
                            + " not be retired: " + retiredCaptureArtifact + ": "
                            + exception.GetBaseException().Message);
                    }
                }
            }
            catch (Exception exception)
            {
                // A temp folder that cannot be listed is not a reason to
                // refuse the host activation standing behind it.
                ProductionLog.LogWarning(
                    "[snapshot-capture] earlier capture artifacts could not be"
                    + " swept: " + exception.GetBaseException().Message);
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
