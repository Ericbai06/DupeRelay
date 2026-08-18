using System.Text.Json;
using ONI_Together;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Retiring a mod setting has to reach the player's file, not just the class.
/// </summary>
/// <remarks>
/// Six PLib <c>[Option]</c> knobs were rendered on the mod settings screen with
/// no reader anywhere in the mod. Deleting the properties alone would leave
/// every player who ever opened that screen carrying the values on disk, where
/// Newtonsoft's default <c>MissingMemberHandling</c> would skip them in silence
/// for the rest of the mod's life -- a persisted shape that no longer matches
/// any shape the build has.
///
/// This suite drives the real file path rather than asserting on source text:
/// it writes a config in the pre-retirement shape, runs
/// <see cref="Configuration.PruneRetiredSettings(string)"/> over it, and reads
/// the file back. The three things that matter are checked separately, because
/// they fail in different directions: the dead keys must be gone, every live
/// key must survive with its exact value, and nothing may throw.
/// </remarks>
internal static class ConfigurationRetiredSettingsContractTests
{
    /// <summary>
    /// The keys the retired knobs wrote. None of these may survive a prune.
    /// </summary>
    private static readonly (string Section, string Key)[] RetiredKeys =
    [
        ("Host", "SaveFileTransferChunkKB"),
        ("Host", "Server"),
        ("Client", "UseRandomPlayerColor"),
        ("Client", "PlayerColor"),
        ("Client", "PuftAsLoadingIcon"),
        ("Client", "UseCustomLoadingScreenColor"),
    ];

    /// <summary>
    /// A config.json exactly as the build before this retirement wrote it:
    /// non-default values throughout, so a prune that reset a live setting to
    /// its default is visible rather than accidentally correct.
    /// </summary>
    private const string LegacyConfig =
        "{\"Host\":{\"NetworkTransport\":1,\"MaxLobbySize\":8,"
        + "\"MaxMessagesPerPoll\":512,\"SaveFileTransferChunkKB\":64,"
        + "\"TimeoutSeconds\":90,"
        + "\"LanSettings\":{\"Ip\":\"10.0.0.7\",\"Port\":9099},"
        + "\"Lobby\":{\"IsPrivate\":true,\"RequirePassword\":true,"
        + "\"PasswordHash\":\"deadbeef\",\"LobbyName\":\"Eric\","
        + "\"Region\":\"eu\"},"
        + "\"Server\":{\"PauseSimOnPlayerDisconnect\":true}},"
        + "\"Client\":{\"MaxMessagesPerPoll\":48,"
        + "\"UseRandomPlayerColor\":false,"
        + "\"PlayerColor\":{\"R\":12,\"G\":34,\"B\":56},"
        + "\"LanSettings\":{\"Ip\":\"10.0.0.8\",\"Port\":9100},"
        + "\"PuftAsLoadingIcon\":false,"
        + "\"UseCustomLoadingScreenColor\":false,\"TimeoutSeconds\":75,"
        + "\"ChatWindowPositionSaved\":true,\"ChatPositionX\":11.5,"
        + "\"ChatPositionY\":22.5,\"ChatWidth\":333.0,\"ChatHeight\":44.0,"
        + "\"ChatWindowExpanded\":false}}";

    /// <summary>
    /// Every key the retirement must leave untouched, with its exact value.
    /// </summary>
    private static readonly (string Path, string RawJson)[] LiveKeys =
    [
        ("Host.NetworkTransport", "1"),
        ("Host.MaxLobbySize", "8"),
        ("Host.MaxMessagesPerPoll", "512"),
        ("Host.TimeoutSeconds", "90"),
        ("Host.LanSettings.Ip", "\"10.0.0.7\""),
        ("Host.LanSettings.Port", "9099"),
        ("Host.Lobby.IsPrivate", "true"),
        ("Host.Lobby.RequirePassword", "true"),
        ("Host.Lobby.PasswordHash", "\"deadbeef\""),
        ("Host.Lobby.LobbyName", "\"Eric\""),
        ("Host.Lobby.Region", "\"eu\""),
        ("Client.MaxMessagesPerPoll", "48"),
        ("Client.LanSettings.Ip", "\"10.0.0.8\""),
        ("Client.LanSettings.Port", "9100"),
        ("Client.TimeoutSeconds", "75"),
        ("Client.ChatWindowPositionSaved", "true"),
        ("Client.ChatPositionX", "11.5"),
        ("Client.ChatPositionY", "22.5"),
        ("Client.ChatWidth", "333.0"),
        ("Client.ChatHeight", "44.0"),
        ("Client.ChatWindowExpanded", "false"),
    ];

    internal static int RunCli()
    {
        // Configuration lives in the packed mod assembly and its prune path
        // reaches Newtonsoft, which ships with the game rather than with this
        // test executable.
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        (string Name, Action Test)[] tests =
        [
            ("a legacy config loses exactly the retired keys",
                LegacyConfigLosesExactlyTheRetiredKeys),
            ("a pruned config is left alone on the next load",
                PrunedConfigIsLeftAloneOnTheNextLoad),
            ("an unreadable config never becomes an exception",
                UnreadableConfigNeverBecomesAnException),
        ];

        int failures = 0;
        foreach ((string name, Action test) in tests)
        {
            try
            {
                test();
                Console.WriteLine("PASS " + name);
            }
            catch (Exception error)
            {
                failures++;
                Console.Error.WriteLine("FAIL " + name + ": " + error);
            }
        }
        Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
        return failures == 0 ? 0 : 1;
    }

    private static void LegacyConfigLosesExactlyTheRetiredKeys()
    {
        using TemporaryConfig config = TemporaryConfig.Containing(LegacyConfig);

        if (!Configuration.PruneRetiredSettings(config.Path))
            throw new InvalidOperationException(
                "a config carrying six retired keys reported nothing to prune");

        string pruned = File.ReadAllText(config.Path);
        var offenders = new List<string>();
        foreach ((string section, string key) in RetiredKeys)
        {
            if (pruned.Contains("\"" + key + "\"", StringComparison.Ordinal))
                offenders.Add(section + "." + key);
        }
        if (offenders.Count > 0)
            throw new InvalidOperationException(
                "retired keys survived the prune: "
                + string.Join(", ", offenders));

        foreach ((string path, string expected) in LiveKeys)
        {
            string? actual = ReadPath(pruned, path);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"live setting {path} was {actual ?? "absent"} after the "
                    + $"prune, expected {expected}");
        }
    }

    private static void PrunedConfigIsLeftAloneOnTheNextLoad()
    {
        using TemporaryConfig config = TemporaryConfig.Containing(LegacyConfig);
        Configuration.PruneRetiredSettings(config.Path);
        string first = File.ReadAllText(config.Path);

        if (Configuration.PruneRetiredSettings(config.Path))
            throw new InvalidOperationException(
                "a config with no retired key still reported a rewrite");
        string second = File.ReadAllText(config.Path);

        if (!string.Equals(first, second, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "a second prune changed an already pruned config");
    }

    private static void UnreadableConfigNeverBecomesAnException()
    {
        // A player whose config is truncated, empty or absent must still get a
        // mod that loads; POptions.ReadSettings falls back to defaults on the
        // same input.
        foreach (string content in new[] { "", "{\"Host\":", "not json at all" })
        {
            using TemporaryConfig config = TemporaryConfig.Containing(content);
            if (Configuration.PruneRetiredSettings(config.Path))
                throw new InvalidOperationException(
                    "an unparsable config reported a rewrite: " + content);
            if (!string.Equals(File.ReadAllText(config.Path), content,
                    StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "an unparsable config was modified: " + content);
        }

        string missing = Path.Combine(
            Path.GetTempPath(), "oni-together-absent-" + Guid.NewGuid() + ".json");
        if (Configuration.PruneRetiredSettings(missing))
            throw new InvalidOperationException(
                "an absent config reported a rewrite");
        if (Configuration.PruneRetiredSettings(string.Empty))
            throw new InvalidOperationException(
                "an empty path reported a rewrite");
    }

    /// <summary>
    /// Reads one dotted path out of a config document, as raw JSON text.
    /// </summary>
    private static string? ReadPath(string document, string dottedPath)
    {
        using JsonDocument parsed = JsonDocument.Parse(document);
        JsonElement node = parsed.RootElement;
        foreach (string step in dottedPath.Split('.'))
        {
            if (node.ValueKind != JsonValueKind.Object
                || !node.TryGetProperty(step, out JsonElement next))
                return null;
            node = next;
        }
        return node.GetRawText();
    }

    private sealed class TemporaryConfig : IDisposable
    {
        internal string Path { get; }

        private TemporaryConfig(string path) => Path = path;

        internal static TemporaryConfig Containing(string content)
        {
            string path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "oni-together-config-" + Guid.NewGuid() + ".json");
            File.WriteAllText(path, content);
            return new TemporaryConfig(path);
        }

        public void Dispose()
        {
            try { File.Delete(Path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
