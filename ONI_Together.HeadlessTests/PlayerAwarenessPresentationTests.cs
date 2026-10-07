using System;
using System.IO;

namespace ONI_Together.HeadlessTests;

internal static class PlayerAwarenessPresentationTests
{
    internal static void Verify()
    {
        VerifyLanPlayerNames();
        PlayerActionLabelRegressionTests.Verify();
        OverlayTextPerformanceRegressionTests.Verify();
        string root = FindRoot();
        string Read(string name) => File.ReadAllText(Path.Combine(root, "ONI_Together", name));
        const string presentation = "Multiplayer/Integration/Presentation/";
        string refresh = Read(presentation + "MultiplayerLobbyDialog.Refresh.cs");
        int latency = refresh.IndexOf("RefreshPlayerLatencies(status);", StringComparison.Ordinal);
        int unchanged = refresh.IndexOf("string.Equals(signature, _viewSignature", StringComparison.Ordinal);
        Require(latency >= 0 && latency < unchanged,
            "Latency-only changes must update before the structural signature early return.");
        Require(refresh.Contains("SetLabel(_playerLatencyLabels[index], FormatLatency", StringComparison.Ordinal),
            "Ping must update the realized label without rebuilding and losing input focus.");
        string layout = Read(presentation + "MultiplayerLobbyDialog.Layout.cs");
        Require(layout.Contains("_playerLatencyLabels.Add(realized)", StringComparison.Ordinal),
            "Every displayed latency needs a realized refresh target.");
        string overlay = Read(presentation + "PlayerPresenceOverlay.cs");
        Require(overlay.Contains("PlayerPresenceService.ReadRemote()", StringComparison.Ordinal)
            && overlay.Contains("PlayerPresenceService.Publish(new PlayerPresenceSnapshot", StringComparison.Ordinal),
            "Presence must use the live network channel in both directions.");
        Require(overlay.Contains("drag.Dragging", StringComparison.Ordinal)
            && overlay.Contains("drag.downPos", StringComparison.Ordinal),
            "Tool preview must derive from the actual game drag state.");
        Require(overlay.Contains("typeof(UnityEngine.UI.GraphicRaycaster)", StringComparison.Ordinal)
            && overlay.Contains("_inputBlocker.gameObject.SetActive(_live)", StringComparison.Ordinal),
            "Roster clicks must block underlying world tools only during a live session.");
        Require(overlay.Contains("Grid.WorldIdx[cell] != peer.WorldId", StringComparison.Ordinal)
            && overlay.Contains("controller.SetTargetPos(target", StringComparison.Ordinal),
            "Jump must validate the peer world and use the game's real camera API.");
        string cachedCopy = Read(presentation + "PlayerPresenceTextCache.cs");
        Require(cachedCopy.Contains("Submitted: {0}", StringComparison.Ordinal)
            && !cachedCopy.Contains("Executed: {0}", StringComparison.Ordinal),
            "A queued submission must not be presented as confirmed execution.");
        string nativeText = Read(presentation + "NativeOverlayLabels.cs");
        Require(nativeText.Contains("typeof(TextMeshProUGUI)", StringComparison.Ordinal)
            && nativeText.Contains("Localization.FontAsset ?? PUITuning.Fonts.TextLightStyle.sdfFont", StringComparison.Ordinal),
            "Overlay glyphs must use the live game's localized SDF font and native text renderer.");
        Require(nativeText.Contains("label.Text.raycastTarget = false", StringComparison.Ordinal)
            && nativeText.Contains("typeof(RectMask2D)", StringComparison.Ordinal)
            && nativeText.Contains("if (!_used.Contains(pair.Key))", StringComparison.Ordinal),
            "Native overlay labels must not intercept clicks and must clip and retire hidden text.");
        Require(!overlay.Contains("CreateDynamicFontFromOSFont", StringComparison.Ordinal)
            && overlay.Contains("_nativeLabels.Draw", StringComparison.Ordinal),
            "Presence must not regress to the OS-font path that rendered blank on the real Mac.");
        string indicator = Read(presentation + "SessionLagIndicator.cs");
        Require(!indicator.Contains("CreateDynamicFontFromOSFont", StringComparison.Ordinal)
            && indicator.Contains("_nativeLabels.Draw", StringComparison.Ordinal),
            "Loading and disconnect indicators must share the working native localized font path.");
        int lanHint = layout.IndexOf("new PLabel(\"LanShareHint\")", StringComparison.Ordinal);
        Require(lanHint >= 0 && !layout.Substring(lanHint, layout.IndexOf("return panel;", lanHint, StringComparison.Ordinal) - lanHint)
                .Contains("_bindPort", StringComparison.Ordinal),
            "An active session's invite text must not advertise a new dialog's default input port.");
        string loading = Read(presentation + "SessionLoadingPresentation.cs");
        Require(loading.Contains("progress.TotalBytes.HasValue", StringComparison.Ordinal)
            && loading.Contains("progress.CompletedBytes.HasValue", StringComparison.Ordinal),
            "Byte progress must require both measured values.");
        Require(loading.Contains("in this stage", StringComparison.Ordinal)
            && loading.Contains("The game is loading the world; the interface may pause temporarily.", StringComparison.Ordinal),
            "Loading feedback must explain its observed stage and unavoidable native loading interruption.");
    }

    private static void VerifyLanPlayerNames()
    {
        var peer = new ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceSnapshot(
            0, 1, 1, 1, 1, false, 1, 1, 1, 1, "DigTool", "You");
        Type snapshotType = peer.GetType();
        snapshotType.GetProperty("ActorId")!.SetValue(peer, (ulong)7);
        Type labels = snapshotType.Assembly.GetType(
            "ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceLabels", true)!;
        var describe = labels.GetMethod("PlayerName", System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.NonPublic)!;
        Require((string)describe.Invoke(null, [peer])! == "Player 7",
            "A remote LAN client's local You label must become its authenticated peer name.");
        snapshotType.GetProperty("IsHost")!.SetValue(peer, true);
        Require((string)describe.Invoke(null, [peer])! == "HOST", "Host fallback must identify the host.");
        var named = new ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceSnapshot(
            0, 1, 1, 1, 1, false, 1, 1, 1, 1, "DigTool", "Ada {friend}");
        Require((string)describe.Invoke(null, [named])! == "Ada {friend}",
            "Steam/player names must remain unchanged, including formatting characters.");
    }

    private static string FindRoot()
    {
        DirectoryInfo? current = new(Directory.GetCurrentDirectory());
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "ONI_Together/ONI_Together.csproj"))) return current.FullName;
            current = current.Parent;
        }
        throw new InvalidOperationException("Repository not found.");
    }

    private static void Require(bool valid, string failure)
    {
        if (!valid) throw new InvalidOperationException(failure);
    }
}
