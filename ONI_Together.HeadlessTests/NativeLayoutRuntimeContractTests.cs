namespace ONI_Together.HeadlessTests;

internal static class NativeLayoutRuntimeContractTests
{
    internal static int RunCli()
    {
        try
        {
            RuntimeLayoutWiringIsCanonicalAndOneShot();
            Console.WriteLine("PASS native layout runtime contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL native layout runtime contract: " + error);
            return 1;
        }
    }

    internal static void RuntimeLayoutWiringIsCanonicalAndOneShot()
    {
        string layoutRuntime = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeLayoutRuntime.cs");
        string productionRuntime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");
        string simulation = Source(
            "Multiplayer/GameBridge/Native/NativeSimulationLoopAdapter.cs");
        string boundary = Source("Multiplayer/GameBridge/Native/NativeProductionBoundary.cs");
        string bootstrap = BootstrapSource();

        Require(layoutRuntime, "var layout = new NativeLayoutPort();");
        Require(layoutRuntime, "new NativeCanonicalSimulationStatePort(layout)");
        Require(productionRuntime, "_nativeLayout = new NativeLayoutRuntime();");
        Require(productionRuntime, "_nativeLayout.Simulation");
        Require(simulation, "internal NativeCanonicalSimulationStatePort NativeState");
        Require(simulation, "as NativeCanonicalSimulationStatePort");
        Require(boundary, "Install(NativeSimulationLoopAdapter simulation)");
        Require(bootstrap, "InstallPrepared(");

        foreach (string source in new[]
        {
            layoutRuntime, productionRuntime, simulation, boundary, bootstrap
        })
        {
            RequireAbsent(source, "NativeLayoutProducer");
            RequireAbsent(source, "NativeProducerIngress");
            RequireAbsent(source, "PatchNativeProducerCallbacks");
            RequireAbsent(source, "producer.state-machine-updater.add-bucket");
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
