using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static partial class GenerationOperationalOwnerRuntimeTests
{
    private static readonly Lazy<ProductionGraph> Graph = new(CreateGraph);

    internal static int RunRandomStateCli()
    {
        try
        {
            SharedRandomOwnerResetsWithoutProductionBuildFacts();
            Console.WriteLine("PASS shared random owner isolated regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL shared random owner isolated regression: " + error);
            return 1;
        }
    }

    private static void SharedRandomOwnerResetsWithoutProductionBuildFacts()
    {
        var random = new SessionRandomStateSlot();
        ProductionGenerationSimulationFactory factory =
            CreateIsolatedSimulationFactory(random);
        ImmutablePayload randomState = (ImmutablePayload)(InvokeStatic(
            ProductionType(
                "ONI_Together.Multiplayer.GameBridge.Simulation.SimulationSnapshotCodec"),
            "EncodeRandom", 0x123456789abcdef0UL,
            Array.Empty<RandomStreamState>())
            ?? throw new InvalidOperationException("random snapshot encoding failed"));

        Func<GenerationCanonicalStateInputs, ICanonicalDeterministicStatePort>
            reject = _ => throw new InvalidOperationException("forced state-port rejection");
        Throws<InvalidOperationException>(
            () => Invoke(factory, "CreateState", InitialState(41, randomState),
                true, reject), "generation construction rollback");
        Require(!random.IsBound, "isolated rollback left random state bound");

        Func<GenerationCanonicalStateInputs, ICanonicalDeterministicStatePort>
            accept = _ => DispatchProxy.Create<
                ICanonicalDeterministicStatePort, PassiveInterfaceProxy>();
        object construction = Invoke(factory, "CreateState",
            InitialState(42, randomState), false, accept)
            ?? throw new InvalidOperationException("generation construction was absent");
        Require(random.IsBound, "isolated construction did not bind random state");
        GenerationSimulationAggregateOwner owner = CreateClientOwner(
            new CanonicalEpochGeneration(42), construction);
        owner.Dispose();
        Require(!random.IsBound, "isolated owner dispose did not reset random state");
    }

    private static ProductionGenerationSimulationFactory CreateIsolatedSimulationFactory(
        SessionRandomStateSlot random)
    {
        IProductionNativeRuntime native = DispatchProxy.Create<
            IProductionNativeRuntime, IsolatedNativeRuntimeProxy>();
        var nativeProxy = (IsolatedNativeRuntimeProxy)(object)native;
        nativeProxy.NativeStepPlans =
            new IsolatedNativeStepPlanPort();
        nativeProxy.NativeSimulationState =
            DispatchProxy.Create<ICanonicalNativeSimulationStatePort,
                PassiveInterfaceProxy>();
        var state = new GenerationSimulationStateSources(
            native,
            (FrozenProductionCommandCatalog)RuntimeHelpers.GetUninitializedObject(
                typeof(FrozenProductionCommandCatalog)),
            DispatchProxy.Create<IGenerationCanonicalDeterministicStateFactory,
                PassiveInterfaceProxy>(),
            random);
        var fresh = new FreshGenerationSimulationSources(
            DispatchProxy.Create<IFreshHostGenerationRandomStateSource,
                PassiveInterfaceProxy>(),
            DispatchProxy.Create<IFreshGenesisNativeStepPlanSource,
                PassiveInterfaceProxy>(),
            (FreshGenesisTickPorts)RuntimeHelpers.GetUninitializedObject(
                typeof(FreshGenesisTickPorts)));
        return new ProductionGenerationSimulationFactory(
            new ProductionGenerationSimulationDependencies(state, fresh));
    }

    private static void BootstrapReservationsOwnExactIncarnations()
    {
        ProductionGraph graph = Graph.Value;
        IAuthenticatedClientPreloadSource owner = graph.Bootstraps;
        var generation = new CanonicalEpochGeneration(31);
        AuthenticatedControlBootstrap first = owner.PrepareBootstrap();
        PrepareBootstrapGeneration(graph, first, generation);

        using (IBootstrapActivationReservation cancelled = owner.PrepareActive(
                   first, generation, MultiplayerRuntimeRole.Client))
        {
            Require(!owner.HasActiveSession,
                "an uncommitted bootstrap reservation became active");
        }
        using IBootstrapActivationReservation committed = owner.PrepareActive(
            first, generation, MultiplayerRuntimeRole.Client);
        committed.CommitActive();
        Require(owner.HasActiveSession
                && owner.ActiveRole == MultiplayerRuntimeRole.Client,
            "exact bootstrap reservation did not commit active");
        Throws<InvalidOperationException>(committed.CommitActive,
            "double bootstrap reservation commit");
        Throws<InvalidOperationException>(
            () => owner.ReleaseActive(first, new CanonicalEpochGeneration(32)),
            "wrong-generation bootstrap release");
        owner.ReleaseActive(first, generation);
        Require(!owner.HasActiveSession && !owner.ActiveRole.HasValue,
            "exact active release did not clear bootstrap ownership");

        AuthenticatedControlBootstrap successor = owner.PrepareBootstrap();
        Require(!ReferenceEquals(first, successor)
                && !first.Incarnation.Equals(successor.Incarnation),
            "released bootstrap did not create a new incarnation");
        owner.ReleaseAttempt(successor);
        Throws<InvalidOperationException>(
            () => owner.ReleaseAttempt(first),
            "stale bootstrap incarnation release");
    }

    private static void PrepareBootstrapGeneration(
        ProductionGraph graph,
        AuthenticatedControlBootstrap bootstrap,
        CanonicalEpochGeneration generation)
    {
        var inputs = new CanonicalGenerationInputs(
            generation, graph.GenerationDependencies);
        Invoke(graph.SessionControlFactory,
            "PrepareGeneration", inputs, graph.NativePlans, bootstrap);
    }

    private static void SharedRandomOwnerResetsOnRollbackAndDispose()
    {
        ProductionGraph graph = Graph.Value;
        ImmutablePayload randomState = (ImmutablePayload)(InvokeStatic(
            ProductionType(
                "ONI_Together.Multiplayer.GameBridge.Simulation.SimulationSnapshotCodec"),
            "EncodeRandom", 0x123456789abcdef0UL,
            Array.Empty<RandomStreamState>())
            ?? throw new InvalidOperationException("random snapshot encoding failed"));

        object failedInitial = InitialState(41, randomState);
        Func<GenerationCanonicalStateInputs, ICanonicalDeterministicStatePort>
            reject = _ => throw new InvalidOperationException("forced state-port rejection");
        Throws<InvalidOperationException>(
            () => Invoke(graph.SimulationFactory, "CreateState", failedInitial,
                true, reject),
            "generation construction rollback");
        Require(!graph.Random.IsBound,
            "factory rollback left the shared random owner bound");

        object liveInitial = InitialState(42, randomState);
        Func<GenerationCanonicalStateInputs, ICanonicalDeterministicStatePort>
            accept = _ => DispatchProxy.Create<
                ICanonicalDeterministicStatePort, PassiveInterfaceProxy>();
        object construction = Invoke(
            graph.SimulationFactory, "CreateState", liveInitial, false, accept)
            ?? throw new InvalidOperationException("generation construction was absent");
        Require(graph.Random.IsBound,
            "successful generation construction did not bind random state");
        object services = Read(construction, "Services")
            ?? throw new InvalidOperationException("generation services were absent");
        Require(ReferenceEquals(Read(services, "RandomState"), graph.Random),
            "generation factory constructed a second random state slot");

        GenerationSimulationAggregateOwner owner = CreateClientOwner(
            new CanonicalEpochGeneration(42), construction);
        owner.Dispose();
        Require(!graph.Random.IsBound,
            "generation owner dispose did not reset shared random state");
    }

    private static object InitialState(long generation, ImmutablePayload randomState)
        => Construct(ProductionType(
                "ONI_Together.Multiplayer.Integration.Runtime.GenerationInitialState"),
            new CanonicalEpochGeneration(generation),
            new SimulationTickState(0, 0), randomState);

    private static GenerationSimulationAggregateOwner CreateClientOwner(
        CanonicalEpochGeneration generation,
        object construction)
    {
        object nativePlans = Read(construction, "NativePlans")!;
        object services = Read(construction, "Services")!;
        object roleLoop = Construct(ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.GenerationRoleSimulationLoopSlot"),
            generation, null, null);
        object ports = Construct(ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.GenerationSimulationExecutionPorts"),
            roleLoop, nativePlans, Read(services, "TickBridge"));
        object driver = Construct(typeof(GenerationSimulationDriver), generation, ports);
        object bindings = Construct(ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.GenerationSimulationBindings"),
            nativePlans, roleLoop);
        object parts = Construct(ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.GenerationSimulationParts"),
            driver, services, bindings);
        return (GenerationSimulationAggregateOwner)(InvokeStatic(
            typeof(GenerationSimulationAggregateOwner),
            "CreateClient", generation, parts)
            ?? throw new InvalidOperationException("client owner was absent"));
    }

    private static ProductionGraph CreateGraph()
    {
        EnsureRealGameAssembliesLoaded();
        Type preRootType = ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.ProductionPreRootComposition");
        string harmonyPath = Path.Combine(SteamManagedDirectory, "0Harmony.dll");
        Assembly harmonyAssembly = AssemblyLoadContext.Default.Assemblies
            .FirstOrDefault(assembly => assembly.GetName().Name == "0Harmony")
            ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(harmonyPath);
        Type harmonyType = harmonyAssembly.GetType("HarmonyLib.Harmony", true)!;
        object harmony = Construct(
            harmonyType, "oni-together.generation-operational-runtime");
        ProductionBuildFacts buildFacts = ProductionBuildFacts.Capture(
            Array.Empty<string>());
        object preRoot = InvokeStatic(preRootType, "Compose",
            harmony, buildFacts)!;
        Type persistentType = ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.ProductionPersistentRootComposition");
        var durableStorage = new MultiplayerDurableStorageRoot(
            Path.Combine(
                Path.GetTempPath(),
                "oni-together-headless-durable",
                Guid.NewGuid().ToString("n")));
        object owners = InvokeStatic(
            persistentType, "PrepareOwners", preRoot, durableStorage)!;
        Type composition = ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.ProductionGenerationProviderComposition");
        Type providerGraph = composition.GetNestedType(
                "ProviderGraph", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("production provider graph is missing");
        object graph = InvokeStatic(providerGraph, "Create", preRoot, owners)!;
        object inputs = Read(graph, "Inputs")!;
        object clientControls = Read(inputs, "ClientControlInputs")!;
        return new ProductionGraph(
            (IAuthenticatedClientPreloadSource)Read(
                inputs, "ClientSessionPreload")!,
            (ProductionSessionControlFactory)Read(
                inputs, "SessionControlFactory")!,
            (GenerationDependencies)Read(clientControls, "_dependencies")!,
            (ProductionGenerationSimulationFactory)Read(
                inputs, "SimulationFactory")!,
            (SessionRandomStateSlot)Read(owners, "Random")!,
            new NativePlanPort());
    }

    private static void EnsureRealGameAssembliesLoaded()
    {
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            if (IsFrameworkAssembly(name.Name))
            {
                return null;
            }

            string candidate = Path.Combine(
                SteamManagedDirectory, $"{name.Name}.dll");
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

    private static bool IsFrameworkAssembly(string? name) =>
        name is "mscorlib"or "netstandard" ||
        name?.StartsWith("System", StringComparison.Ordinal) == true ||
        name?.StartsWith("Microsoft", StringComparison.Ordinal) == true;

    private sealed record ProductionGraph(
        IAuthenticatedClientPreloadSource Bootstraps,
        ProductionSessionControlFactory SessionControlFactory,
        GenerationDependencies GenerationDependencies,
        ProductionGenerationSimulationFactory SimulationFactory,
        SessionRandomStateSlot Random,
        IGenerationNativeStepPlanPort NativePlans);

    private sealed class NativePlanPort : IGenerationNativeStepPlanPort
    {
        public void Arm(CanonicalEpochGeneration generation, CanonicalNativeStepPlan plan)
        {
        }

        public bool TryArmIdle(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan) => true;
    }

    private sealed class IsolatedNativeStepPlanPort : ICanonicalNativeStepPlanPort
    {
        public void Arm(CanonicalNativeStepPlan plan) { }
        public void Clear() { }
    }

    private class IsolatedNativeRuntimeProxy : DispatchProxy
    {
        public ICanonicalNativeStepPlanPort NativeStepPlans { get; set; } = null!;
        public ICanonicalNativeSimulationStatePort NativeSimulationState { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                "get_NativeStepPlans" => NativeStepPlans,
                "get_NativeSimulationState" => NativeSimulationState,
                _ when targetMethod?.ReturnType == typeof(void) => null,
                _ when targetMethod?.ReturnType.IsValueType == true =>
                    Activator.CreateInstance(targetMethod.ReturnType),
                _ => null
            };
        }
    }

    public class PassiveInterfaceProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType == typeof(void)
                ? null
                : targetMethod?.ReturnType.IsValueType == true
                    ? Activator.CreateInstance(targetMethod.ReturnType)
                    : null;
    }
}
