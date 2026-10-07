using System;
using System.IO;

namespace ONI_Together.HeadlessTests;

internal static class PresentationEntryContractTests
{
    internal static void MainMenuAndPauseEntriesAreExactAndFailClosed()
    {
        string catalog = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Abi.cs");
        string manifest = Source(
            "Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs");
        string bootstrap = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs");
        string mainMenu = Source(
            "Multiplayer/Integration/Presentation/MainMenuEntryPoint.cs");
        string pauseMenu = Source(
            "Multiplayer/Integration/Presentation/PauseMenuEntryPoint.cs");
        string dialog = Source(
            "Multiplayer/Integration/Presentation/MultiplayerLobbyDialog.cs");

        Require(catalog, "menu.main-prefab-init");
        Require(catalog, "Signature<MainMenu>(nameof(MainMenu.OnPrefabInit)");
        Require(catalog, "menu.pause-configure-buttons");
        Require(catalog, "Signature<PauseScreen>(\"ConfigureButtonInfos\"");
        Require(manifest, "ExpectedInfrastructureTargetCount = 90");
        Require(manifest, "game.unsafe-sim-200ms");
        Require(bootstrap, "PatchPresentationEntries(harmony, catalog);");
        Require(bootstrap, "MainMenuEntryPoint.OnPrefabInitPostfix");
        Require(bootstrap, "PauseMenuEntryPoint.ConfigureButtonInfosPostfix");

        Require(mainMenu, "Util.KInstantiateUI<KButton>(");
        Require(mainMenu, "menu.buttonPrefab.gameObject");
        Require(mainMenu, "GetComponentsInChildren<KButton>(true)");
        Require(mainMenu, "foreach (KButton existingButton in existingButtons)");
        Require(mainMenu, "multiplayerButton.isInteractable = true;");
        Require(mainMenu,
            "multiplayerButton.onClick += MultiplayerLobbyDialog.OpenFromMainMenu;");
        // The button keeps the name the player read. A hover probe used to
        // overwrite it with an internal literal, and it never came back.
        Require(!mainMenu.Contains("onPointerEnter", StringComparison.Ordinal),
            "MainMenu entry must not rewrite its label on hover");
        Require(!mainMenu.Contains("GetMethod(", StringComparison.Ordinal),
            "MainMenu entry must not use reflection");
        Require(!mainMenu.Contains("GetNestedType(", StringComparison.Ordinal),
            "MainMenu entry must not use reflection");

        Require(pauseMenu, "ConfigureButtonInfosPostfix");
        Require(pauseMenu, "pauseScreen.buttons");
        Require(pauseMenu, "MultiplayerLobbyDialog.OpenFromPauseScreen");
        Require(!pauseMenu.Contains("GetMethod(", StringComparison.Ordinal),
            "PauseScreen entry must not use reflection");

        Require(dialog, "internal static void OpenFromMainMenu() => Open();");
        Require(dialog, "internal static void OpenFromPauseScreen()");
        Require(dialog, "var dialog = new PDialog(DialogName)");
        Require(dialog, ".AddChild(BuildHostSection())");
        Require(dialog, ".AddChild(BuildJoinSection())");
        Require(!dialog.Contains("GetMethod(", StringComparison.Ordinal),
            "Multiplayer dialog must not use reflection");
        Require(!dialog.Contains("SaveLoader", StringComparison.Ordinal),
            "Multiplayer dialog must not own save loading");
        Require(!dialog.Contains("SaveGame", StringComparison.Ordinal),
            "Multiplayer dialog must not own save parsing");
    }

    private static string Source(string relativePath)
        => File.ReadAllText(Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath));

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName, "ONI_Together/ONI_Together.csproj")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException(
            "ONI_Together repository root was not found.");
    }

    private static void Require(string source, string expected)
    {
        if (!source.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Missing required source contract: " + expected);
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition)
            throw new InvalidOperationException(failure);
    }
}
