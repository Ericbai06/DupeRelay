namespace ONI_Together.HeadlessTests;

internal static class U59NativeIngressPatchContractTests
{
    private const string SpawnResourceTarget = "substance.spawn-resource";
    private const string IncubationGoToTarget = "world.incubation.go-to";
    private const string IncubationSpawnBabyTarget =
        "world.incubation.spawn-baby";

    internal static int RunCli()
    {
        try
        {
            NativeIngressPatchWiringIsExact();
            Console.WriteLine("PASS U59 native ingress patch contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL U59 native ingress patch contract: " + error);
            return 1;
        }
    }

    internal static void NativeIngressPatchWiringIsExact()
    {
        string catalog = string.Join(
            "\n",
            Source(
                "Multiplayer/GameBridge/U59/Harmony/U59HarmonyTargetCatalog.Native.cs"),
            Source(
                "Multiplayer/GameBridge/U59/Harmony/U59HarmonyTargetCatalog.Producers.cs"),
            Source(
                "Multiplayer/GameBridge/U59/Harmony/U59HarmonyTargetCatalog.World.cs"));
        string bootstrap = Source(
            "Multiplayer/GameBridge/U59/Harmony/U59HarmonyBootstrap.cs");
        string boundary = Source(
            "Multiplayer/GameBridge/U59/U59ProductionBoundary.cs");
        string callbacks = Source(
            "Multiplayer/GameBridge/U59/Harmony/U59NativeProducerCallbacks.cs");

        Require(catalog, "Register(\"substance.spawn-resource\"");
        Require(catalog, "Register(\"world.incubation.go-to\"");
        Require(catalog, "Register(\"world.incubation.spawn-baby\"");
        RequireInvocationCount(
            bootstrap, $"catalog.Get(\"{SpawnResourceTarget}\")", 1);
        RequireInvocationCount(
            bootstrap, $"catalog.Get(\"{IncubationGoToTarget}\")", 1);
        RequireInvocationCount(
            bootstrap, $"catalog.Get(\"{IncubationSpawnBabyTarget}\")", 1);

        RequireOrdered(
            bootstrap,
            "private static void PatchNativeSpawnOreCallsites(",
            $"catalog.Get(\"{SpawnResourceTarget}\")",
            "DeterministicNativeSpawnOrePatch.TargetMethods(spawnResource)",
            "transpiler: new HarmonyMethod(AccessTools.Method(",
            "typeof(DeterministicNativeSpawnOrePatch)",
            "nameof(DeterministicNativeSpawnOrePatch.Transpiler)");

        RequireOrdered(
            bootstrap,
            "private static void PatchIncubationIngress(",
            $"catalog.Get(\"{IncubationGoToTarget}\")",
            "nameof(DeterministicIncubationTransitionPatch.IsReadyToHatchPostfix)",
            "typeof(DeterministicIncubationTransitionPatch)",
            $"catalog.Get(\"{IncubationSpawnBabyTarget}\")",
            "nameof(DeterministicIncubationSaveMembershipPatch.SpawnBabyPrefix)",
            "nameof(DeterministicIncubationSaveMembershipPatch.SpawnBabyTranspiler)");

        Require(catalog, "AvailableExactHarmonyCallback");
        Require(catalog, "producer.state-machine-updater.add-bucket");
        foreach (string retired in new[]
        {
            "producer.updater-manager.add",
            "producer.sim-and-render-scheduler.schedule",
            "producer.sim-and-render-scheduler.register-batch-update",
            "producer.state-machine-bucket-group.add-bucket"
        })
            RequireAbsent(catalog, retired);

        string producerPatch = ExtractMethod(
            bootstrap, "PatchNativeProducerCallbacks");
        RequireInvocationCount(
            producerPatch, "producer.state-machine-updater.add-bucket", 1);
        RequireOrdered(
            producerPatch,
            "PatchPrefix(",
            "nameof(U59NativeProducerCallbacks.AddBucketPrefix)",
            "PatchPostfix(",
            "nameof(U59NativeProducerCallbacks.AddBucketPostfix)",
            "PatchFinalizer(",
            "nameof(U59NativeProducerCallbacks.AddBucketFinalizer)");
        Require(callbacks, "RequireNativeProducerIngress()");
        Require(callbacks, "ObserveBucketRegistration(");
        Require(callbacks, "AbortBucketRegistration(");
        RequireAbsent(ExtractMethod(callbacks, "AddBucketPostfix"), "__exception");

        Require(bootstrap,
            "U59NativeLayoutProducerIngress nativeProducerIngress");
        Require(bootstrap, "NativeProducerIngress = nativeProducerIngress");
        Require(bootstrap, "catalog.Get(\"producer.state-machine-updater.add-bucket\")");
        Require(boundary, "U59NativeLayoutProducerIngress nativeLayoutIngress");
        Require(boundary, "nativeLayoutIngress,");

        RequireAbsent(catalog, "RequireNativeProducerIngressAvailable");
        RequireAbsent(bootstrap, "RequireCurrentIngressBridge");
        RequireAbsent(bootstrap, "RequireNativeProducerIngressAvailable");
        RequireAbsent(bootstrap, "PatchSubTickCallbacks");
        RequireAbsent(bootstrap, "U59NativeProducerIngressUnavailableException");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "U59 native ingress source is missing: " + path);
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
            if (Directory.Exists(Path.Combine(current.FullName, "ONI_Together"))
                && Directory.Exists(Path.Combine(current.FullName, "Shared")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "U59 native ingress contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "U59 native ingress contract forbids: " + token);
    }

    private static string ExtractMethod(string source, string methodName)
    {
        int signature = source.IndexOf(
            "private static void " + methodName + "(",
            StringComparison.Ordinal);
        if (signature < 0)
            signature = source.IndexOf(
                "internal static void " + methodName + "(",
                StringComparison.Ordinal);
        if (signature < 0)
            signature = source.IndexOf(
                methodName + "(", StringComparison.Ordinal);
        int start = signature < 0
            ? -1
            : source.LastIndexOf('\n', signature);
        if (start < 0)
            throw new InvalidOperationException(
                "U59 native ingress method is missing: " + methodName);
        int end = source.IndexOf(
            "\n        internal static ", signature + 1,
            StringComparison.Ordinal);
        if (end < 0)
            end = source.IndexOf(
                "\n        private static void ", signature + 1,
                StringComparison.Ordinal);
        return end < 0 ? source[start..] : source[start..end];
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "U59 native ingress contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }

    private static void RequireInvocationCount(
        string source,
        string token,
        int expected)
    {
        int count = 0;
        int offset = 0;
        while ((offset = source.IndexOf(
                   token, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += token.Length;
        }
        if (count != expected)
            throw new InvalidOperationException(
                $"{token} occurrence count expected {expected}, actual {count}");
    }
}
