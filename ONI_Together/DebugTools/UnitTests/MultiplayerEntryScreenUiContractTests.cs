using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Integration.Presentation;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
    /// <summary>
    /// Checks the multiplayer entry screen against the prefab it addresses.
    /// </summary>
    /// <remarks>
    /// The screen finds every node by string path. Nothing in the build ties
    /// those strings to the asset, so a renamed node produces no compile error
    /// and no crash -- the wire logs a warning nobody reads, a show or hide
    /// quietly does nothing, and the screen ends up half in one mode and half
    /// in another. That reaches the player as "the button is broken", which is
    /// exactly how Join via Steam was reported.
    ///
    /// These run against the real loaded prefab, so they fail when the asset
    /// changes rather than when someone next opens the screen by hand.
    /// </remarks>
    public static class MultiplayerEntryScreenUiContractTests
    {
        [UnitTest(
            name: "Multiplayer entry prefab has every node the screen addresses",
            category: "Presentation")]
        public static UnitTestResult PrefabHasEveryAddressedNode()
        {
            if (!PresentationAssets.TryLoadOnce())
                return UnitTestResult.Skip("Presentation assets are unavailable.");
            GameObject prefab = PresentationAssets.MainScreenPrefab;
            if (prefab == null)
                return UnitTestResult.Skip("The entry screen prefab is unavailable.");

            IReadOnlyList<string> missing =
                MultiplayerEntryScreen.FindMissingPrefabPaths(prefab.transform);
            return missing.Count == 0
                ? UnitTestResult.Pass()
                : UnitTestResult.Fail(
                    "The entry prefab is missing "
                    + missing.Count + " node(s) the screen addresses: "
                    + string.Join(", ", missing));
        }

        [UnitTest(
            name: "Multiplayer entry screen declares every path it looks up",
            category: "Presentation")]
        public static UnitTestResult EveryAddressedPathIsDeclared()
        {
            // FindObject logs an error for an undeclared path at Debug, but
            // only for paths a run happens to reach. This closes the gap the
            // other way: the declared set must have no duplicates and no empty
            // entries, or the prefab check silently covers less than it looks.
            string[] declared = MultiplayerEntryScreen.RequiredPrefabPaths;
            if (declared.Length == 0)
                return UnitTestResult.Fail("No entry-screen paths are declared.");

            string[] blank = declared
                .Where(string.IsNullOrWhiteSpace)
                .ToArray();
            if (blank.Length != 0)
                return UnitTestResult.Fail(
                    "Declared entry-screen paths contain " + blank.Length
                    + " blank entr(ies).");

            string[] duplicates = declared
                .GroupBy(path => path, System.StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();
            return duplicates.Length == 0
                ? UnitTestResult.Pass()
                : UnitTestResult.Fail(
                    "Declared entry-screen paths repeat: "
                    + string.Join(", ", duplicates));
        }

        [UnitTest(
            name: "Multiplayer entry prefab wires a component to every button node",
            category: "Presentation")]
        public static UnitTestResult ButtonNodesCanTakeAClickHandler()
        {
            if (!PresentationAssets.TryLoadOnce())
                return UnitTestResult.Skip("Presentation assets are unavailable.");
            GameObject prefab = PresentationAssets.MainScreenPrefab;
            if (prefab == null)
                return UnitTestResult.Skip("The entry screen prefab is unavailable.");

            // A node that resolves but carries no graphic never receives a
            // pointer event, so the handler is wired and still never fires --
            // the same "dead button" symptom with a different cause.
            var unclickable = new List<string>();
            foreach (string path in MultiplayerEntryScreen.RequiredPrefabPaths)
            {
                if (!IsButtonPath(path)) continue;
                Transform node = prefab.transform.Find(path);
                if (node == null) continue;
                if (node.GetComponentInChildren<UnityEngine.UI.Graphic>(true) == null)
                    unclickable.Add(path);
            }
            return unclickable.Count == 0
                ? UnitTestResult.Pass()
                : UnitTestResult.Fail(
                    "Button node(s) have no graphic to receive a pointer event: "
                    + string.Join(", ", unclickable));
        }

        private static bool IsButtonPath(string path)
            => path.EndsWith("Button", System.StringComparison.Ordinal)
               || path.EndsWith("/LAN", System.StringComparison.Ordinal)
               || path.EndsWith("/Steam", System.StringComparison.Ordinal)
               || path.EndsWith("/Cancel", System.StringComparison.Ordinal)
               || path.EndsWith("/StartHosting", System.StringComparison.Ordinal);
    }
}
