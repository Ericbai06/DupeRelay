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
        string screen = Source(
            "Multiplayer/Integration/Presentation/MultiplayerEntryScreen.cs");

        Require(catalog, "menu.main-prefab-init");
        Require(catalog, "Signature<MainMenu>(nameof(MainMenu.OnPrefabInit)");
        Require(catalog, "menu.pause-configure-buttons");
        Require(catalog, "Signature<PauseScreen>(\"ConfigureButtonInfos\"");
        Require(manifest, "ExpectedInfrastructureTargetCount = 4");
        Require(bootstrap, "PatchPresentationEntries(harmony, catalog);");
        Require(bootstrap, "MainMenuEntryPoint.OnPrefabInitPostfix");
        Require(bootstrap, "PauseMenuEntryPoint.ConfigureButtonInfosPostfix");

        Require(mainMenu, "Util.KInstantiateUI<KButton>(");
        Require(mainMenu, "menu.buttonPrefab.gameObject");
        Require(mainMenu, "GetComponentsInChildren<KButton>(true)");
        Require(mainMenu, "foreach (KButton existingButton in existingButtons)");
        Require(mainMenu, "multiplayerButton.isInteractable = true;");
        Require(mainMenu, "multiplayerButton.onPointerEnter += MarkMultiplayerButtonEntered;");
        Require(mainMenu, "multiplayerButton.onClick += MultiplayerEntryScreen.OpenFromMainMenu;");
        Require(mainMenu, "MultiplayerEntryScreen.OpenFromMainMenu");
        Require(!mainMenu.Contains("GetMethod(", StringComparison.Ordinal),
            "MainMenu entry must not use reflection");
        Require(!mainMenu.Contains("GetNestedType(", StringComparison.Ordinal),
            "MainMenu entry must not use reflection");

        Require(pauseMenu, "ConfigureButtonInfosPostfix");
        Require(pauseMenu, "pauseScreen.buttons");
        Require(pauseMenu, "MultiplayerEntryScreen.OpenFromPauseScreen");
        Require(!pauseMenu.Contains("GetMethod(", StringComparison.Ordinal),
            "PauseScreen entry must not use reflection");

        Require(screen, "PresentationAssets.TryLoadOnce()");
        Require(screen, "PresentationAssets.MainScreenPrefab");
        Require(screen, "Util.KInstantiateUI(");
        RequireInputPathsAreExact(screen);
        Require(!screen.Contains("SaveLoader", StringComparison.Ordinal),
            "Presentation screen must not own save loading");
        Require(!screen.Contains("SaveGame", StringComparison.Ordinal),
            "Presentation screen must not own save parsing");
    }

    private static void RequireInputPathsAreExact(string screen)
    {
        string configureInputs = Between(
            screen,
            "private void ConfigureInputs()",
            "private void ShowMainMenu()");
        Require(configureInputs,
            "\"HostMenu/LanHosting/IpTarget/Input\"");
        Require(configureInputs,
            "\"HostMenu/LanHosting/Port/Input\"");
        Require(configureInputs,
            "\"MainMenu/LanJoin/Inputs/IpInput\"");
        Require(configureInputs.Contains(
                "\"MainMenu/LanJoin/Inputs/Port\"",
                StringComparison.Ordinal),
            "Client LAN port input must use MainMenu/LanJoin/Inputs/Port; "
            + "PortInput does not exist in the mp_screen prefab.");
        Require(!screen.Contains(
                "MainMenu/LanJoin/Inputs/PortInput",
                StringComparison.Ordinal),
            "Presentation input paths must not reference missing PortInput.");

        string wireInput = Between(
            screen,
            "private FInputField WireInput(",
            "private void Hide(string path)");
        Require(wireInput, "GameObject target = FindObject(path);");
    }

    private static string Between(
        string source,
        string startToken,
        string endToken)
    {
        int start = source.IndexOf(startToken, StringComparison.Ordinal);
        if (start < 0)
            throw new InvalidOperationException(
                "Presentation source method boundary is missing: "
                + startToken);
        int end = source.IndexOf(endToken, start + startToken.Length,
            StringComparison.Ordinal);
        if (end < 0)
            throw new InvalidOperationException(
                "Presentation source method boundary is missing: "
                + startToken + " -> " + endToken);
        return source.Substring(start, end - start);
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
