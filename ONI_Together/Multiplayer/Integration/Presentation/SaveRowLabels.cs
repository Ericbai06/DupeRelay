using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>
    /// Works out what has to be said about each save for the reader to tell
    /// them apart.
    /// </summary>
    /// <remarks>
    /// The list showed display name and cycle, and a colony's display name
    /// comes from inside the save rather than from the file, so a player who
    /// keeps several saves of one colony gets several identical rows. Measured
    /// on a real save directory: four artifacts, all named "深晦的太空小屋",
    /// two of them also at cycle 119. Nothing on screen separated them, and
    /// the value that does -- the artifact id -- was not shown.
    ///
    /// Printing the artifact id on every row would fix that and make the
    /// common case worse, because most players have one save per colony and
    /// would read the same name twice -- and measured in game, the ids are
    /// long enough to push the cycle and the save time off the panel.
    ///
    /// So a row is qualified against what it already shows -- colony, cycle
    /// and save time -- rather than against its display name alone. Two saves
    /// of one colony a cycle apart are already told apart by the cycle; two at
    /// the same cycle by when they were written. Only when all three match
    /// does the row have to spend width on identity, and then it spends the
    /// least that works: the save's own file name, or the full artifact id
    /// when even that repeats across folders.
    ///
    /// A qualified row can still be wider than the panel. That is deliberate:
    /// by the time one is needed, the artifact id is the only thing left that
    /// separates two rows, so truncating it would defeat the purpose. Keeping
    /// it rare is what keeps the list readable.
    /// </remarks>
    internal static class SaveRowLabels
    {
        /// <summary>
        /// Artifact id to the qualifier its row should carry, empty when the
        /// display name already stands alone.
        /// </summary>
        internal static Dictionary<string, string> Qualifiers(
            IReadOnlyList<SaveArtifactSummary> artifacts)
        {
            var qualifiers = new Dictionary<string, string>(StringComparer.Ordinal);
            if (artifacts == null) return qualifiers;

            var byRowText = new Dictionary<string, List<SaveArtifactSummary>>(
                StringComparer.Ordinal);
            foreach (SaveArtifactSummary artifact in artifacts)
            {
                if (artifact == null) continue;
                string rowText = RowIdentity(artifact);
                if (!byRowText.TryGetValue(
                        rowText, out List<SaveArtifactSummary> group))
                    byRowText[rowText] = group = new List<SaveArtifactSummary>();
                group.Add(artifact);
            }

            foreach (KeyValuePair<string, List<SaveArtifactSummary>> entry
                in byRowText)
            {
                List<SaveArtifactSummary> group = entry.Value;
                if (group.Count == 1)
                {
                    qualifiers[group[0].ArtifactId] = string.Empty;
                    continue;
                }
                var fileNameCounts = new Dictionary<string, int>(
                    StringComparer.Ordinal);
                foreach (SaveArtifactSummary artifact in group)
                {
                    string fileName = FileName(artifact.ArtifactId);
                    fileNameCounts.TryGetValue(fileName, out int count);
                    fileNameCounts[fileName] = count + 1;
                }
                foreach (SaveArtifactSummary artifact in group)
                {
                    string fileName = FileName(artifact.ArtifactId);
                    // Per row, not per group: one save in a group may be
                    // separated by its file name while two others are not, and
                    // giving all three the long form to cover those two hides
                    // the short answer that was available for the first.
                    qualifiers[artifact.ArtifactId] =
                        fileNameCounts[fileName] == 1
                            ? fileName
                            : artifact.ArtifactId;
                }
            }
            return qualifiers;
        }

        /// <summary>
        /// The row's left-hand text: the colony, and what tells it from its
        /// namesakes when it has any.
        /// </summary>
        internal static string NameWithQualifier(
            string displayName, string qualifier)
            => string.IsNullOrEmpty(qualifier)
                ? displayName
                : displayName + "  ·  " + qualifier;

        /// <summary>
        /// When the save was written, in the reader's own time zone.
        /// </summary>
        /// <remarks>
        /// Shown on every row, not only ambiguous ones: two saves of one colony
        /// a cycle apart are told apart by name and cycle, and two saves at the
        /// same cycle are told apart by this. It is also the question a player
        /// actually asks -- which one is the one from last night -- and the
        /// game's own load screen answers it, so the list that replaces it
        /// should too.
        ///
        /// Invariant format on purpose. This is a timestamp being compared
        /// against its neighbours in a list, so ordering has to be readable at
        /// a glance; a locale that writes the day first makes two rows from the
        /// same month look unrelated.
        /// </remarks>
        internal static string SavedAt(System.DateTime lastWriteTimeUtc)
            => lastWriteTimeUtc == default
                ? string.Empty
                : lastWriteTimeUtc.ToLocalTime().ToString(
                    "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        /// <summary>
        /// Everything the row shows without a qualifier. Two saves that agree
        /// on all of it are the two the reader cannot separate.
        /// </summary>
        private static string RowIdentity(SaveArtifactSummary artifact)
            => artifact.DisplayName
                + "\u0000" + artifact.Cycle.ToString(CultureInfo.InvariantCulture)
                + "\u0000" + SavedAt(artifact.LastWriteTimeUtc);

        private static string FileName(string artifactId)
        {
            if (string.IsNullOrEmpty(artifactId)) return string.Empty;
            int cut = artifactId.LastIndexOfAny(new[] { '/', '\\' });
            return cut < 0 || cut == artifactId.Length - 1
                ? artifactId
                : artifactId.Substring(cut + 1);
        }
    }
}
