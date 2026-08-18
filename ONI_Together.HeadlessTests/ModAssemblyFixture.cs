using System.Reflection;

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

/// <summary>
/// Resolves the game's Managed assemblies for suites that reflect into
/// production types whose signatures reach into Assembly-CSharp(-firstpass).
/// </summary>
/// <remarks>
/// Without this, such a suite is green only when something earlier in the same
/// process already pulled those assemblies into the AppDomain -- which is what
/// the default run happens to do and a single-suite CLI run does not. That made
/// <c>generation-operational-runtime</c> pass under <c>dotnet run</c> and fail
/// standalone with a FileNotFoundException for Assembly-CSharp-firstpass: a
/// test-ordering dependency, not a real contract. Suites that reflect into
/// production types install this so they stand on their own. Installing is
/// best-effort: a missing directory simply contributes no candidates, so the
/// resolver never turns an absent game install into a new failure mode.
/// </remarks>
internal sealed class GameAssemblyResolver : IDisposable
{
    private readonly IReadOnlyDictionary<string, string> _assemblies;

    private GameAssemblyResolver(IReadOnlyDictionary<string, string> assemblies)
    {
        _assemblies = assemblies;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    }

    internal static GameAssemblyResolver Install()
    {
        string root;
        try { root = ModAssemblyFixture.RepositoryRoot(); }
        catch (InvalidOperationException)
        {
            return new GameAssemblyResolver(
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        }
        string[] directories =
        [
            Path.Combine(root, "ONI_Together", "bin", "Debug", "netstandard2.1"),
            Path.Combine(root, "Shared", "bin", "Debug", "netstandard2.1"),
            ModAssemblyFixture.ResolveGameLibs(),
        ];
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in directories
                     .Where(Directory.Exists)
                     .SelectMany(directory => Directory.EnumerateFiles(
                         directory, "*.dll", SearchOption.TopDirectoryOnly)))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (!index.ContainsKey(name)) index[name] = path;
        }
        return new GameAssemblyResolver(index);
    }

    public void Dispose() => AppDomain.CurrentDomain.AssemblyResolve -= Resolve;

    private Assembly? Resolve(object? sender, ResolveEventArgs arguments)
    {
        string? name = new AssemblyName(arguments.Name).Name;
        return name is not null && _assemblies.TryGetValue(name, out string? path)
            ? Assembly.LoadFrom(path)
            : null;
    }
}
