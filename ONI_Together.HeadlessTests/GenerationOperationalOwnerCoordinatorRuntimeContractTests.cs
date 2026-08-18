using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class GenerationOperationalOwnerCoordinatorRuntimeContractTests
{
    private const string RuntimeNamespace =
        "ONI_Together.Multiplayer.Integration.Runtime.";
    // Resolved, not hardcoded: ONI_GAME_LIBS first, then the default Steam
    // location under this user's home. A literal /Users/eric path made these
    // runtime checks pass on one machine and fail everywhere else.
    private static readonly string SteamManagedDirectory =
        ModAssemblyFixture.ResolveGameLibs();

    private static readonly Lazy<CoordinatorGraph> SharedGraph = new(ComposeCoordinatorGraph);

    internal static int RunCli()
    {
        (string Name, Action Test)[] tests =
        [
            ("coordinator binding exposes exact shared provider references",
                BindingExposesExactSharedProviderReferences),
            ("provider composition is one-shot per pre-root",
                ComposerComposeIsOneShotPerPreRoot),
            ("detached coordinator teardown fails closed",
                DetachedCoordinatorTeardownFailsClosed),
            ("terminal rollback releases exact slots and stays detached",
                TerminalRollbackReleasesExactSlotsAndStaysDetached),
            ("production assembly has exactly one Compose caller",
                ProviderComposeHasExactlyOneProductionCaller),
            ("coordinator constructor guards are typed",
                CoordinatorConstructorGuardsAreTyped)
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

    private static void BindingExposesExactSharedProviderReferences()
    {
        CoordinatorGraph graph = SharedGraph.Value;

        Require(graph.Binding != null,
            "composition returned no operational binding");
        Require(graph.Coordinator != null,
            "operational binding exposed no generation coordinator");
        Require(graph.Lifecycle != null,
            "operational binding exposed no session lifecycle bridge");

        Require(ReferenceEquals(
                Read(graph.Coordinator, "_simulations"), graph.SimulationFactory),
            "coordinator owns a second simulation factory");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_controls"), graph.SessionControlFactory),
            "coordinator owns a second session control factory");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_commandPlanes"),
                graph.CommandPlaneFactory),
            "coordinator owns a second command-plane factory");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_loop"), graph.Loop),
            "coordinator owns a second role-loop binding slot");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_controlSlot"), graph.Control),
            "coordinator owns a second session control slot");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_sessionFactories"), graph.SessionFactories),
            "coordinator owns a second session factories slot");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_publication"), graph.Publication),
            "coordinator owns a second publication port");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_genesis"), graph.GenesisExecutor),
            "coordinator owns a second genesis executor");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_nativeLayout"), graph.NativeLayout),
            "coordinator owns a second native layout port");
        Require(ReferenceEquals(
                Read(graph.Coordinator, "_bootstraps"), graph.ClientSessionPreload),
            "coordinator owns a second client preload source");
    }

    private static void ComposerComposeIsOneShotPerPreRoot()
    {
        CoordinatorGraph graph = ComposeCoordinatorGraph();

        Throws<InvalidOperationException>(
            () => graph.ComposeAgain(),
            "a second composition on the same pre-root generation slots");

        object bound = Invoke(
            graph.GenerationSlots, "RequireOperationalAssemblyBinding")!;
        Require(ReferenceEquals(bound, graph.Binding),
            "pre-root slots expose a different binding than the composer returned");
    }

    private static void DetachedCoordinatorTeardownFailsClosed()
    {
        CoordinatorGraph graph = ComposeCoordinatorGraph();

        Throws<InvalidOperationException>(
            () => Invoke(graph.Coordinator, "TerminateSession"),
            "terminating a detached coordinator");
        Require(Read(graph.Coordinator, "_active") == null,
            "detached coordinator exposes an active generation runtime");
        Require(Read(graph.Coordinator, "_activeCommandPlane") == null,
            "detached coordinator exposes an active command plane");
        Require(graph.Loop.Phase == GenerationSimulationLoopBindingPhase.Detached,
            "detached coordinator did not keep the loop binding detached");
        // TryPump answers with a TransportPumpOutcome now, not a bare enum, so
        // the unbound verdict lives on its Result. Comparing the outcome itself
        // to "Unbound" compared a type name and passed for every answer.
        Require(
            Read(Invoke(graph.Control, "TryPump"), "Result")?.ToString()
                == "Unbound",
            "detached coordinator installed a process control");
    }

    private static void TerminalRollbackReleasesExactSlotsAndStaysDetached()
    {
        CoordinatorGraph graph = ComposeCoordinatorGraph();
        var generation = new CanonicalEpochGeneration(71);

        Invoke(graph.Loop, "BeginBinding", generation);
        Require(graph.Loop.Phase == GenerationSimulationLoopBindingPhase.Binding,
            "test precondition: loop did not begin binding");

        object bootstrap = Invoke(
            graph.ClientSessionPreload, "PrepareBootstrap")
            ?? throw new InvalidOperationException(
                "client preload source produced no bootstrap");
        try
        {
            object rollback = Construct(
                ProductionType(RuntimeNamespace + "GenerationRollbackState"),
                generation,
                Construct(
                    ProductionType(RuntimeNamespace + "GenerationRollbackRuntime"),
                    (object?)null, (object?)null, (object?)null, bootstrap,
                    (object?)null),
                Construct(
                    ProductionType(RuntimeNamespace + "GenerationInstallState"),
                    false, false));

            Invoke(graph.Coordinator, "RollBackUnpublished", rollback);
        }
        finally
        {
            Invoke(graph.ClientSessionPreload, "ReleaseAttempt", bootstrap);
        }

        Require(graph.Loop.Phase == GenerationSimulationLoopBindingPhase.Detached,
            "terminal rollback did not return the loop binding to detached");
        Require(
            Read(Invoke(graph.Control, "TryPump"), "Result")?.ToString()
                == "Unbound",
            "terminal rollback installed a process control");
        Require(Read(graph.Coordinator, "_active") == null,
            "terminal rollback left an active generation runtime");
        Require(Read(graph.Coordinator, "_activeCommandPlane") == null,
            "terminal rollback left an active command plane");

        Invoke(graph.Loop, "BeginBinding", new CanonicalEpochGeneration(72));
        Require(graph.Loop.Phase == GenerationSimulationLoopBindingPhase.Binding,
            "a successor binding cannot begin after terminal rollback");

        Throws<ArgumentNullException>(
            () => Invoke(graph.Coordinator, "RollBackUnpublished",
                (object?)null),
            "a null rollback state");
    }

    private static void ProviderComposeHasExactlyOneProductionCaller()
    {
        string assemblyPath = typeof(GenerationAssemblyCoordinator).Assembly.Location;
        Require(File.Exists(assemblyPath),
            "built production assembly is missing: " + assemblyPath);

        var callers = new List<string>();
        using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(assemblyPath))
        {
            foreach (TypeDefinition type in AllTypes(assembly.MainModule.Types))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (Instruction instruction in method.Body.Instructions)
                    {
                        if (instruction.OpCode != OpCodes.Call
                            || instruction.Operand is not MethodReference target
                            || target.DeclaringType.FullName
                                != "ONI_Together.Multiplayer.Integration.Runtime."
                                + "ProductionGenerationProviderComposition"
                            || target.Name != "Compose")
                        {
                            continue;
                        }
                        callers.Add(type.FullName + "." + method.Name);
                    }
                }
            }
        }

        Require(callers.Count == 1,
            "expected exactly one production caller of "
            + "ProductionGenerationProviderComposition.Compose, found "
            + callers.Count + ": " + string.Join(", ", callers));
        Require(callers[0] ==
                "ONI_Together.Multiplayer.Integration.Bootstrap."
                + "ProductionProcessTopology/ProcessCompositionGraph.Compose",
            "the unique Compose caller changed to " + callers[0]);
    }

    private static void CoordinatorConstructorGuardsAreTyped()
    {
        Type coordinator = ProductionType(
            RuntimeNamespace + "GenerationAssemblyCoordinator");
        CoordinatorGraph graph = SharedGraph.Value;

        object factories = Construct(
            ProductionType(RuntimeNamespace + "GenerationAssemblyFactories"),
            graph.SimulationFactory,
            graph.SessionControlFactory,
            graph.CommandPlaneFactory);
        object slots = Construct(
            ProductionType(RuntimeNamespace + "GenerationProcessSlots"),
            graph.Loop,
            graph.Control,
            graph.SessionFactories);
        object services = Construct(
            ProductionType(RuntimeNamespace + "GenerationAssemblyServices"),
            graph.Publication,
            graph.GenesisExecutor,
            Construct(
                ProductionType(RuntimeNamespace + "GenerationAssemblyGuards"),
                graph.NativeLayout,
                graph.Termination),
            graph.ClientSessionPreload);

        Throws<ArgumentNullException>(
            () => Construct(coordinator, (object?)null, slots, services),
            "null factories");
        Throws<ArgumentNullException>(
            () => Construct(coordinator, factories, (object?)null, services),
            "null slots");
        Throws<ArgumentNullException>(
            () => Construct(coordinator, factories, slots, (object?)null),
            "null services");
    }

    private static IEnumerable<TypeDefinition> AllTypes(
        IEnumerable<TypeDefinition> types)
    {
        foreach (TypeDefinition type in types)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes))
                yield return nested;
        }
    }

    private static CoordinatorGraph ComposeCoordinatorGraph()
    {
        EnsureRealGameAssembliesLoaded();
        object preRoot = InvokeStatic(
            ProductionType(RuntimeNamespace + "ProductionPreRootComposition"),
            "Compose",
            Construct(
                LoadRealGameAssembly("0Harmony.dll")
                    .GetType("HarmonyLib.Harmony", true)!,
                "oni-together.generation-owner-contract."
                + Guid.NewGuid().ToString("n")),
            ProductionBuildFacts.Capture(Array.Empty<string>()))!;
        object owners = InvokeStatic(
            ProductionType(RuntimeNamespace + "ProductionPersistentRootComposition"),
            "PrepareOwners",
            preRoot,
            new MultiplayerDurableStorageRoot(
                Path.Combine(
                    Path.GetTempPath(),
                    "oni-together-headless-gen-owner",
                    Guid.NewGuid().ToString("n"))))!;
        object generationSlots = Read(preRoot, "Generation")!;
        Type composition = ProductionType(
            RuntimeNamespace + "ProductionGenerationProviderComposition");
        Type providerGraph = composition.GetNestedType(
                "ProviderGraph", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "production provider graph is missing");
        object providerGraphInstance = InvokeStatic(
            providerGraph, "Create", preRoot, owners)!;
        object inputs = Read(providerGraphInstance, "Inputs")!;
        // The host session slot and the reload fence are owner-bundle members
        // rather than frozen providers, so the composer takes them directly.
        object composer = Construct(
            ProductionType(RuntimeNamespace + "ProductionGenerationProviderComposer"),
            generationSlots,
            Read(owners, "HostSession"),
            Read(owners, "HostReloadFence"));
        object binding = Invoke(composer, "Compose", inputs)
            ?? throw new InvalidOperationException(
                "provider composition returned no binding");
        object coordinator = Read(binding, "Coordinator")
            ?? throw new InvalidOperationException(
                "operational binding exposed no coordinator");
        object lifecycle = Read(binding, "Lifecycle")
            ?? throw new InvalidOperationException(
                "operational binding exposed no lifecycle");
        return new CoordinatorGraph(
            generationSlots,
            binding,
            coordinator,
            lifecycle,
            () => Invoke(composer, "Compose", inputs),
            (GenerationSimulationLoopBindingSlot)Read(
                generationSlots, "Loop")!,
            (SessionControlSlot)Read(generationSlots, "Control")!,
            (GenerationSessionFactoriesSlot)Read(
                generationSlots, "SessionFactories")!,
            Read(inputs, "SimulationFactory")!,
            Read(inputs, "SessionControlFactory")!,
            Read(inputs, "CommandPlaneFactory")!,
            Read(inputs, "Publication")!,
            Read(inputs, "GenesisExecutor")!,
            Read(inputs, "NativeLayout")!,
            Read(inputs, "ClientSessionPreload")!,
            Read(generationSlots, "Termination")!);
    }

    private static void EnsureRealGameAssembliesLoaded()
    {
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            if (name.Name?.StartsWith("System", StringComparison.Ordinal) == true
                || name.Name?.StartsWith("Microsoft", StringComparison.Ordinal) == true
                || name.Name is "mscorlib"or "netstandard")
            {
                return null;
            }
            string candidate = Path.Combine(
                SteamManagedDirectory, name.Name + ".dll");
            return File.Exists(candidate)
                ? AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate)
                : null;
        };
        LoadRealGameAssembly("Assembly-CSharp-firstpass.dll");
        LoadRealGameAssembly("Assembly-CSharp.dll");
        LoadRealGameAssembly("UnityEngine.CoreModule.dll");
    }

    private static Assembly LoadRealGameAssembly(string fileName)
    {
        string simpleName = Path.GetFileNameWithoutExtension(fileName);
        return AssemblyLoadContext.Default.Assemblies.FirstOrDefault(
                   assembly => assembly.GetName().Name == simpleName)
               ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(
                   Path.Combine(SteamManagedDirectory, fileName));
    }

    private static Type ProductionType(string fullName)
        => typeof(GenerationAssemblyCoordinator).Assembly.GetType(fullName, true)
            ?? throw new InvalidOperationException(
                "Production type is missing: " + fullName);

    private static object Construct(Type type, params object?[] arguments)
    {
        ConstructorInfo constructor = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => ParametersMatch(candidate.GetParameters(), arguments));
        object? instance = InvokeCore(() => constructor.Invoke(arguments));
        if (instance == null)
            throw new InvalidOperationException(
                "Production constructor returned no instance: " + type.FullName);
        return instance;
    }

    private static object? Invoke(object? target, string method, params object?[] arguments)
    {
        if (target == null)
            throw new InvalidOperationException(
                "Cannot invoke " + method + "on a null production instance.");
        MethodInfo selected = target.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == method
                && ParametersMatch(candidate.GetParameters(), arguments));
        return InvokeCore(() => selected.Invoke(target, arguments));
    }

    private static object? InvokeStatic(Type type, string method, params object?[] arguments)
    {
        MethodInfo selected = type.GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == method
                && ParametersMatch(candidate.GetParameters(), arguments));
        return InvokeCore(() => selected.Invoke(null, arguments));
    }

    private static object? Read(object? target, string member)
    {
        if (target == null)
            throw new InvalidOperationException(
                "Cannot read " + member + "from a null production instance.");
        Type type = target.GetType();
        PropertyInfo? property = type.GetProperty(member,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (property != null)
            return property.GetValue(target);
        FieldInfo field = type.GetField(member,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(type.FullName, member);
        return field.GetValue(target);
    }

    private static bool ParametersMatch(
        IReadOnlyList<ParameterInfo> parameters,
        IReadOnlyList<object?> arguments)
    {
        if (parameters.Count != arguments.Count) return false;
        for (int index = 0; index < parameters.Count; index++)
        {
            object? value = arguments[index];
            if (value != null
                && !parameters[index].ParameterType.IsInstanceOfType(value))
            {
                return false;
            }
        }
        return true;
    }

    private static object? InvokeCore(Func<object?> invoke)
    {
        try { return invoke(); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static void Throws<TException>(Action action, string label)
        where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(label + "did not fail closed");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed record CoordinatorGraph(
        object GenerationSlots,
        object Binding,
        object Coordinator,
        object Lifecycle,
        Func<object?> ComposeAgain,
        GenerationSimulationLoopBindingSlot Loop,
        SessionControlSlot Control,
        GenerationSessionFactoriesSlot SessionFactories,
        object SimulationFactory,
        object SessionControlFactory,
        object CommandPlaneFactory,
        object Publication,
        object GenesisExecutor,
        object NativeLayout,
        object ClientSessionPreload,
        object Termination);
}
