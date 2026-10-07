using System.Reflection;
using System.Runtime.Loader;
using ONI_Together.Multiplayer.GameBridge.Native.Abi;

namespace ONI_Together.HeadlessTests;

internal static partial class GenerationOperationalOwnerRuntimeTests
{
    // Resolved, not hardcoded: ONI_GAME_LIBS first, then the default Steam
    // location under this user's home. A literal /Users/eric path made these
    // runtime checks pass on one machine and fail everywhere else.
    private static readonly string SteamManagedDirectory =
        ModAssemblyFixture.ResolveGameLibs();
    private const string ExpectedManifestFingerprint =
        // Verified against the installed game after the canonical unstable-dig
        // sleep wake-clock substitution and ordered research/personal-priority
        // setters and isolated preview creation joined the inventory:
        // 112 protocol targets plus 90
        // infrastructure targets; assembly identities
        // unchanged. The patchability sweep in this same run is what proves
        // every one of them can carry a patch, which matters most for the two
        // Random entry points: the other two the game calls -- `value` and
        // `Range(float, float)` -- are InternalCall with no IL body and are
        // deliberately absent here, so the draw counter sees 205 of 376 call
        // sites. The 23 timeinstate readers and the 16 critter wall-clock
        // gates are reached by scanning for their callee, so they are not
        // targets in their own right and do not enter this fingerprint.
        //
        // It was 1923809376... at 114 targets, when AnimEvent.Play and
        // FallingWater.SpawnLiquidSplash joined.
        //
        // It was a8ca5f42... at 112 targets, when
        // StateMachine.BaseTransition.Register and
        // FallingWater.SpawnLiquidTopDecor joined, and 846e9d48... at 110, when
        // StateMachineUpdater.GetFrameCount and BucketGroup.AddBucket did.
        "native-game-abi-v1:1ef9272bdb491061bb6051911f88dbbefb3395f0ba0e4b3c82694123e29f7a22";

    private static readonly AssemblyExpectation[] ExpectedAssemblies =
    [
        new("Assembly-CSharp.dll", NativeGameAbiManifest.AssemblyCSharpFullName,
            "20cdadc4-12bf-48a5-b773-8fca8b598338",
            NativeGameAbiManifest.AssemblyCSharpSha256),
        new("Assembly-CSharp-firstpass.dll", NativeGameAbiManifest.FirstPassFullName,
            "d1331fd2-ec41-4db9-aebd-95f197063e59",
            NativeGameAbiManifest.FirstPassSha256),
        new("UnityEngine.CoreModule.dll", NativeGameAbiManifest.UnityCoreFullName,
            "9a777389-c899-4bc1-849d-78eaee164e3d",
            NativeGameAbiManifest.UnityCoreSha256)
    ];

    private static void InstalledSteamNativeAbiResolvesExactly()
    {
        Require(Directory.Exists(SteamManagedDirectory),
            "installed Steam Managed directory is missing: " + SteamManagedDirectory);
        foreach (AssemblyExpectation expected in ExpectedAssemblies)
        {
            string path = Path.Combine(SteamManagedDirectory, expected.FileName);
            Require(File.Exists(path), "installed Steam assembly is missing: " + path);
            ManagedAssemblyMetadata metadata = ManagedAssemblyMetadataReader.Read(
                SteamManagedDirectory, path);
            Require(metadata.Identity.FullName == expected.FullName,
                expected.FileName + "identity changed: " + metadata.Identity.FullName);
            Require(metadata.Mvid == expected.Mvid,
                expected.FileName + "MVID changed: " + metadata.Mvid);
            Require(metadata.Sha256 == "sha256:" + expected.Sha256,
                expected.FileName + "SHA-256 changed: " + metadata.Sha256);
            Console.WriteLine("INFO steam-abi " + path
                + "mvid=" + metadata.Mvid + " " + metadata.Sha256);
        }

        string productionAssembly = typeof(NativeGameAbiManifest).Assembly.Location;
        using var context = new SteamManagedLoadContext(
            SteamManagedDirectory, AppContext.BaseDirectory);
        Assembly isolatedProduction = context.LoadFromAssemblyPath(productionAssembly);
        Type catalogType = isolatedProduction.GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyTargetCatalog",
            throwOnError: true)!;
        object catalog = InvokeIsolated(catalogType.GetMethod(
            "Create", BindingFlags.Public | BindingFlags.Static)!, null)!;
        object manifest = ReadIsolated(catalog, "AbiManifest")!;
        object targets = ReadIsolated(manifest, "Targets")!;
        object assemblies = ReadIsolated(manifest, "Assemblies")!;
        string fingerprint = (string)ReadIsolated(manifest, "Fingerprint")!;

        Console.WriteLine("INFO resolved Steam ABI targets=" + ReadIsolated(targets, "Count") + " fingerprint=" + fingerprint);
        Require((int)ReadIsolated(targets, "Count")! == 202,
            "installed Steam ABI did not resolve 202/202 targets");
        Require((int)ReadIsolated(assemblies, "Count")! == 3,
            "installed Steam ABI did not retain three assembly identities");
        VerifyRequiredPhysicsInventory(isolatedProduction, targets);
        VerifyOrderedInputInventory(catalog);
        VerifyUtilityCallerBodies(isolatedProduction, catalog);
        Require(fingerprint == ExpectedManifestFingerprint,
            "installed Steam ABI manifest fingerprint changed: " + fingerprint);
        Console.WriteLine("INFO steam-abi targets=202/202 assemblies=3 fingerprint="
            + fingerprint);
    }

    private static void VerifyOrderedInputInventory(object catalog)
    {
        MethodInfo get = catalog.GetType().GetMethod("Get")!;
        (string Target, string Owner, string Method, string[] Parameters)[] expected =
        [
            ("world.assignment.change", "AssignableSideScreen", "ChangeAssignment", ["IAssignableIdentity"]),
            ("world.assignment.assign-default", "Assignable", "Assign", ["IAssignableIdentity"]),
            ("world.assignment.assign-slot", "Assignable", "Assign", ["IAssignableIdentity", "AssignableSlotInstance"]),
            ("world.assignment.unassign", "Assignable", "Unassign", []),
            ("world.config.filter-click", "FilterSideScreen", "ItemRowClicked", ["SingleItemSelectionRow"]),
            ("world.config.filter-set", "Filterable", "set_SelectedTag", ["Tag"]),
            ("world.config.mask-initial-request", "SuitLockerSideScreen", "<SetTarget>b__11_0", []),
            ("world.config.mask-initial-none", "SuitLockerSideScreen", "<SetTarget>b__11_1", []),
            ("world.config.mask-regular-request", "SuitLockerSideScreen", "<SetTarget>b__11_2", []),
            ("world.config.mask-request", "SuitLocker", "ConfigRequestSuit", []),
            ("world.config.mask-cancel", "SuitLocker", "ConfigNoSuit", []),
            ("world.config.plantable-order", "PlantablePlot", "CreateOrder", ["Tag", "Tag"]),
            ("world.config.recipe-increment", "ComplexFabricator", "IncrementRecipeQueueCount", ["ComplexRecipe"]),
            ("world.config.recipe-decrement", "ComplexFabricator", "DecrementRecipeQueueCount", ["ComplexRecipe", "System.Boolean"]),
            ("world.research.set-active", "Research", "SetActiveResearch", ["Tech", "System.Boolean"]),
            ("world.research.next-tech", "Research", "GetNextTech", []),
            ("world.research.deserialize", "Research", "OnDeserialized", []),
            ("social.policy.skill-mastery", "MinionResume", "MasterSkill", ["System.String"]),
            ("social.policy.duplicant-priority", "ChoreConsumer", "SetPersonalPriority", ["ChoreGroup", "System.Int32"]),
            ("social.policy.spawn-default-priorities", "Immigration", "ApplyDefaultPersonalPriorities", ["UnityEngine.GameObject"])
        ];
        foreach (var target in expected)
        {
            var method = (MethodInfo)InvokeIsolated(get, catalog, target.Target)!;
            Require(method.DeclaringType?.FullName == target.Owner
                && method.Name == target.Method && !method.IsStatic
                && method.ReturnType.FullName == "System.Void"
                && method.GetParameters().Select(parameter => parameter.ParameterType.FullName)
                    .SequenceEqual(target.Parameters),
                "installed ordered-input target signature changed: " + target.Target);
        }
    }

    private static void VerifyUtilityCallerBodies(Assembly production, object catalog)
    {
        // Inspect the installed IL with Cecil: the game's bundled Mono Harmony
        // emitter cannot execute inside a collectible .NET 8 load context.
        using var game = Mono.Cecil.AssemblyDefinition.ReadAssembly(
            Path.Combine(SteamManagedDirectory, "Assembly-CSharp.dll"));
        MethodInfo get = catalog.GetType().GetMethod("Get")!;
        foreach (string id in new[] { "game.update", "game.late-update" })
        {
            var target = (MethodInfo)InvokeIsolated(get, catalog, id)!;
            var method = (Mono.Cecil.MethodDefinition)game.MainModule.LookupToken(target.MetadataToken);
            var calls = method.Body.Instructions.Select(item => item.Operand)
                .OfType<Mono.Cecil.MethodReference>()
                .Where(item => item.Name == "Update" && item.DeclaringType is Mono.Cecil.GenericInstanceType)
                .Select(item => (Mono.Cecil.GenericInstanceType)item.DeclaringType)
                .Where(type => type.ElementType.Name == "UtilityNetworkManager`2").ToArray();
            Require(calls.Count(type => type.GenericArguments[1].Name == "Vent") == 2
                && calls.Count(type => type.GenericArguments[1].Name == "SolidConduit") == 1,
                "installed utility caller lacks the exact three refresh calls: " + target.Name);
        }
        var wrongCaller = game.MainModule.Types.Single(type => type.Name == "Game")
            .Methods.Single(method => method.Name == "LateUpdateComponents");
        Require(!wrongCaller.Body.Instructions.Select(item => item.Operand)
            .OfType<Mono.Cecil.MethodReference>().Any(method => method.Name == "Update"),
            "overlay-only LateUpdateComponents unexpectedly contains a refresh");
        var dissolveTarget = (MethodInfo)InvokeIsolated(get, catalog, "dissolving.make-bubbles")!;
        var dissolve = (Mono.Cecil.MethodDefinition)game.MainModule.LookupToken(dissolveTarget.MetadataToken);
        Require(dissolve.Body.Instructions.Select(item => item.Operand)
            .OfType<Mono.Cecil.MethodReference>().Count(method => method.Name == "get_deltaTime"
                && method.DeclaringType.FullName == "UnityEngine.Time") == 2,
            "installed dissolving body does not contain exactly two delta-time reads");
        var fxTarget = (MethodInfo)InvokeIsolated(get, catalog, "fx.deferred-spawn")!;
        var blinkTarget = (MethodInfo)InvokeIsolated(get, catalog, "blink.random-delay")!;
        var blink = (Mono.Cecil.MethodDefinition)game.MainModule.LookupToken(blinkTarget.MetadataToken);
        Require(blink.Body.Instructions.Select(item => item.Operand).OfType<Mono.Cecil.MethodReference>()
            .Count(method => method.DeclaringType.FullName == "UnityEngine.Random"
                && method.Name == "Range" && method.ReturnType.FullName == "System.Single"
                && method.Parameters.Count == 2
                && method.Parameters.All(parameter => parameter.ParameterType.FullName == "System.Single")) == 1,
            "installed blink delay must have one floating-point random draw");
        var fx = (Mono.Cecil.MethodDefinition)game.MainModule.LookupToken(fxTarget.MetadataToken);
        Require(fx.Body.Instructions.Select(item => item.Operand).OfType<Mono.Cecil.MethodReference>()
            .Count(method => method.Name == "get_insideUnitCircle") == 1, "FX callback draw inventory changed");
        var initializer = game.MainModule.Types.Single(type => type.Name == "Game")
            .Methods.Single(method => method.Name == ".cctor").Body.Instructions;
        int assignment = Enumerable.Range(0, initializer.Count).Single(index =>
            initializer[index].OpCode.Code == Mono.Cecil.Cil.Code.Stsfld
            && initializer[index].Operand is Mono.Cecil.FieldReference field
            && field.Name == "GameInitializeFXSpawners_SpawnFX");
        Require(assignment >= 2 && initializer[assignment - 2].OpCode.Code == Mono.Cecil.Cil.Code.Ldftn
            && initializer[assignment - 2].Operand is Mono.Cecil.MethodReference bound && bound.FullName == fx.FullName,
            "FX static field no longer binds the audited callback");
        using var firstPass = Mono.Cecil.AssemblyDefinition.ReadAssembly(
            Path.Combine(SteamManagedDirectory, "Assembly-CSharp-firstpass.dll"));
        foreach (var expected in new[] {
            ("KComponentSpawn", "Update", new[] { "SetInCleanUpPhase", "Spawn", "get_deltaTime", "RenderEveryTick" }),
            ("KComponentSpawn", "FixedUpdate", new[] { "SetInCleanUpPhase", "Spawn" }),
            ("KComponentCleanUp", "Update", new[] { "SetInCleanUpPhase", "CleanUp" }),
            ("KComponentCleanUp", "FixedUpdate", new[] { "SetInCleanUpPhase" }) })
        {
            var body = firstPass.MainModule.Types.Single(type => type.Name == expected.Item1)
                .Methods.Single(method => method.Name == expected.Item2).Body;
            string[] calls = body.Instructions.Where(item => item.OpCode.Code is Mono.Cecil.Cil.Code.Call or Mono.Cecil.Cil.Code.Callvirt)
                .Select(item => ((Mono.Cecil.MethodReference)item.Operand).Name).ToArray();
            Require(calls.SequenceEqual(expected.Item3), "installed component lifecycle frame body drifted: "
                + expected.Item1 + "." + expected.Item2);
        }
        Console.WriteLine("PASS actual Game.Update/LateUpdate contain the three refresh calls; overlay method does not");
    }

    private static object? InvokeIsolated(
        MethodInfo method, object? target, params object?[] arguments)
    {
        try { return method.Invoke(target, arguments); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(
                "isolated installed-Steam ABI execution failed", error.InnerException);
        }
    }

    private static object? ReadIsolated(object target, string property)
        => target.GetType().GetProperty(property,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.GetValue(target)
            ?? throw new MissingMemberException(target.GetType().FullName, property);

    private sealed record AssemblyExpectation(
        string FileName, string FullName, string Mvid, string Sha256);

    private sealed class SteamManagedLoadContext : AssemblyLoadContext, IDisposable
    {
        private readonly string _managed;
        private readonly string _application;

        internal SteamManagedLoadContext(string managed, string application)
            : base("generation-operational-steam-abi", isCollectible: true)
        {
            _managed = managed;
            _application = application;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is "mscorlib"or "netstandard"
                || assemblyName.Name?.StartsWith("System", StringComparison.Ordinal) == true
                || assemblyName.Name?.StartsWith("Microsoft", StringComparison.Ordinal) == true)
                return null;
            string fileName = assemblyName.Name + ".dll";
            string managedPath = Path.Combine(_managed, fileName);
            if (File.Exists(managedPath))
                return LoadFromAssemblyPath(managedPath);
            string applicationPath = Path.Combine(_application, fileName);
            return File.Exists(applicationPath)
                ? LoadFromAssemblyPath(applicationPath)
                : null;
        }

        public void Dispose() => Unload();
    }
}
