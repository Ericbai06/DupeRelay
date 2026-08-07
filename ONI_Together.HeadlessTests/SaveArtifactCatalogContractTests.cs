using System;
using System.IO;

namespace ONI_Together.HeadlessTests;

internal static class SaveArtifactCatalogContractTests
{
    internal static void CatalogAndPresentationBoundaryAreFailClosed()
    {
        string contracts = Source(
            "Multiplayer/GameBridge/Loading/SaveArtifactCatalogContracts.cs");
        string adapter = Source(
            "Multiplayer/GameBridge/Native/NativeSnapshotArtifactAdapter.cs");
        string nativeRuntime = Source(
            "Multiplayer/GameBridge/Composition/ProductionNativeRuntimeContracts.cs");
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string bootstrap = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");
        string presenter = Source(
            "Multiplayer/Integration/Presentation/SessionEntryPresenter.cs");

        Require(contracts, "public interface ISaveArtifactCatalogPort");
        Require(contracts,
            "IReadOnlyList<SaveArtifactSummary> ListHostableArtifacts();");
        Require(contracts,
            "bool TryResolve(string artifactId, out SaveArtifactIdentity identity);");
        Require(contracts, "LastWriteTimeUtc");
        Require(contracts, "DlcMarker");

        Require(adapter, "ISaveArtifactCatalogPort");
        Require(adapter, "SaveLoader.GetSaveFiles(");
        Require(adapter, "SaveGame.GetHeader(");
        Require(adapter, "new FastReader(");
        Require(adapter, "SaveLoader.IsSaveAuto(");
        Require(adapter, "SaveLoader.GetCloudSavesDefault()");
        Require(adapter, "entry.timeStamp");
        Require(adapter, "Path.GetFullPath(root)");
        Require(adapter, "relativePath");
        Require(adapter, "summaries.Sort(CompareByNewestWriteTime)");

        Require(nativeRuntime, "ISaveArtifactCatalogPort SaveArtifactCatalog { get; }");
        Require(runtime, "SaveArtifactCatalog = snapshots;");
        Require(root, "internal ISaveArtifactCatalogPort SaveArtifactCatalog");
        Require(root, "BindSaveArtifactCatalog(");
        Require(composition, "root.BindSaveArtifactCatalog(");
        Require(composition,
            "preRoot.Protocol.NativeRuntime.SaveArtifactCatalog");
        Require(bootstrap, "TryReadSaveArtifactCatalog(");

        Require(presenter, "SessionActivationStatus status = activation.Read();");
        foreach (string state in new[]
        {
            "SessionState.Idle", "SessionState.HostArming",
            "SessionState.HostLoading", "SessionState.HostLive",
            "SessionState.ClientJoining", "SessionState.ClientLoading",
            "SessionState.ClientLive", "SessionState.Terminated"
        })
            Require(presenter, state);
        Require(presenter, "status.Detail");

        VerifyPresentationDoesNotOwnGameSaveAccess();
    }

    private static void VerifyPresentationDoesNotOwnGameSaveAccess()
    {
        string presentationRoot = Path.Combine(
            FindRepositoryRoot(),
            "ONI_Together/Multiplayer/Integration/Presentation");
        string[] forbiddenTokens =
        [
            "SaveLoader", "SaveGame", "LoadScreen", "Current.Game",
            "Game.Save"
        ];

        foreach (string path in Directory.EnumerateFiles(
                     presentationRoot, "*.cs", SearchOption.AllDirectories))
        {
            string source = File.ReadAllText(path);
            foreach (string token in forbiddenTokens)
                Require(!source.Contains(token, StringComparison.Ordinal),
                    $"Presentation source owns forbidden game-save access {token}: {path}");
        }
    }

    private static string Source(string relativePath)
        => File.ReadAllText(Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath));

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
        {
            Directory.GetCurrentDirectory(), AppContext.BaseDirectory
        })
        {
            DirectoryInfo? directory = new(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(
                        directory.FullName, "ONI_Together/ONI_Together.csproj")))
                    return directory.FullName;
                directory = directory.Parent;
            }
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
