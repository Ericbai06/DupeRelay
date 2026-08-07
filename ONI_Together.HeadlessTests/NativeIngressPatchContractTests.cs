namespace ONI_Together.HeadlessTests;

internal static class NativeIngressPatchContractTests
{
    internal static int RunCli()
    {
        try
        {
            NativeIngressPatchWiringIsExact();
            Console.WriteLine("PASS native ingress patch contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL native ingress patch contract: " + error);
            return 1;
        }
    }

    internal static void NativeIngressPatchWiringIsExact()
    {
        string catalog = string.Join(
            "\n",
            Source("Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Native.cs"),
            Source("Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.World.cs"));
        string bootstrap = BootstrapSource();
        string boundary = Source("Multiplayer/GameBridge/Native/NativeProductionBoundary.cs");
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");

        Require(catalog, "RegisterNative(\"game.sim-subtick\"");
        Require(catalog, "Register(\"substance.spawn-resource\"");
        Require(catalog, "Register(\"world.incubation.go-to\"");
        Require(catalog, "Register(\"world.incubation.spawn-baby\"");
        Require(bootstrap, "PatchNativeSpawnOreCallsites(");
        Require(bootstrap, "PatchIncubationIngress(");
        Require(bootstrap, "InstallPrepared(");
        Require(boundary, "Install(NativeSimulationLoopAdapter simulation)");
        Require(runtime, "new NativeLayoutRuntime()");

        foreach (string source in new[] { catalog, bootstrap, boundary, runtime })
        {
            RequireAbsent(source, "PatchNativeProducerCallbacks");
            RequireAbsent(source, "NativeProducerIngress");
            RequireAbsent(source, "producer.state-machine-updater.add-bucket");
            RequireAbsent(source, "NativeLayoutProductionSession");
        }

        foreach (string relativePath in new[]
        {
            "Multiplayer/GameBridge/Native/Harmony/NativeProducerCallbacks.cs",
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Producers.cs",
            "Multiplayer/GameBridge/Native/Simulation/NativeLayoutProducerIngress.cs",
            "Multiplayer/GameBridge/Native/Simulation/NativeLayoutProductionSession.cs"
        })
        {
            if (File.Exists(Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath)))
                throw new InvalidOperationException("Retired source remains: " + relativePath);
        }
    }

    private static string BootstrapSource()
    {
        string directory = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", "Multiplayer", "GameBridge", "Native", "Harmony");
        return string.Join(
            "\n",
            Directory.GetFiles(directory, "NativeHarmonyBootstrap*.cs")
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(File.ReadAllText));
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing Native source: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together", "ONI_Together.csproj")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("Missing contract token: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("Forbidden contract token: " + token);
    }
}
