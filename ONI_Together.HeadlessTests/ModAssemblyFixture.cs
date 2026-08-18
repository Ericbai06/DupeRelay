namespace ONI_Together.HeadlessTests;

/// <summary>
/// Loads the built Debug mod assembly for contract tests that inspect its IL.
/// This replaces the retired actual-Debug-UnitTest batch fixture, which carried
/// a catalog scan and in-mod test discovery that no longer have a subject.
/// </summary>
internal static class ModAssemblyFixture
{
    internal static string RepositoryRoot()
    {
        foreach (string start in new[] {
                     Directory.GetCurrentDirectory(), AppContext.BaseDirectory
                 })
            for (DirectoryInfo? directory = new(start);
                 directory is not null; directory = directory.Parent)
                if (Directory.Exists(Path.Combine(directory.FullName, "Shared")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "ONI_Together")))
                    return directory.FullName;
        throw new InvalidOperationException("repository root was not found");
    }

    internal static string ResolveGameLibs(string? overridePath = null) =>
        overridePath ?? Environment.GetEnvironmentVariable("ONI_GAME_LIBS") ??
        Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile),
            "Library/Application Support/Steam/steamapps/common/" +
            "OxygenNotIncluded/OxygenNotIncluded.app/Contents/Resources/" +
            "Data/Managed");

    internal static ModAssemblyInput Load(string? gameLibsOverride = null)
    {
        string gameLibs = Path.GetFullPath(ResolveGameLibs(gameLibsOverride));
        if (!Directory.Exists(gameLibs))
            throw new InvalidOperationException("ONI_GAME_LIBS is required");
        string output = Path.Combine(RepositoryRoot(),
            "ONI_Together", "bin", "Debug", "netstandard2.1");
        return new ModAssemblyInput(
            File.ReadAllBytes(Path.Combine(output, "ONI_Together.dll")),
            gameLibs);
    }
}

internal sealed record ModAssemblyInput(byte[] PeImage, string GameLibsDirectory);
