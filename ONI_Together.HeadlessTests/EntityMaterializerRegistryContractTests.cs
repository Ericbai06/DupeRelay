using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class EntityMaterializerRegistryContractTests
{
    internal static int RunCli()
    {
        try
        {
            EntityMaterializerRegistryIsFailClosed();
            Console.WriteLine("PASS entity materializer registry contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL entity materializer registry contract: " + error);
            return 1;
        }
    }

    internal static void EntityMaterializerRegistryIsFailClosed()
    {
        string registry = Source(
            "Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs");
        string creation = Source(
            "Multiplayer/GameBridge/Entity/EntityCreationMaterialization.cs");
        RegistryDispatchIsTypedAndFailClosed(registry);
        CreationRollbackAndPoisonAreTerminal(creation);
        NativeBuildAndIncubationCallersUsePublicSeams();
    }

    private static void RegistryDispatchIsTypedAndFailClosed(string source)
    {
        string contract = Type(source, "IEntityMaterializer");
        Require(contract, "EntityFamily Family { get; }");
        Require(contract,
            "ExpectedBindingDescriptor Materialize(EntityLifecycleCommand command);");
        Require(contract,
            "void ApplyState(EntityLifecycleCommand command, IResolvedSyncTarget target);");

        string registry = Type(source, "EntityMaterializerRegistry");
        Require(registry,
            "private readonly Dictionary<EntityFamily, IEntityMaterializer>");
        Require(registry,
            "private readonly Dictionary<EntityFamily, IEntityFamilyRoute>");
        Require(registry, "private readonly EntityCreationMaterialization _creation;");
        Require(registry, "private readonly NativeMutationGate _mutationGate;");
        RequireOrdered(Constructor(registry, "EntityMaterializerRegistry"),
            "_creation = creation ?? throw new ArgumentNullException(nameof(creation));",
            "_mutationGate = mutationGate" + Environment.NewLine
                + "                ?? throw new ArgumentNullException(nameof(mutationGate));");
        Require(registry, "_materializers = new();");
        Require(registry, "_familyRoutes = new();");
        RegisterRejectsNullAndDuplicates(Method(registry, "Register"));
        RequireTypedFamilyRegistrations(registry);
        DispatchMethodsUseFamilyOwner(registry);
        RequireAbsent(registry, "default(IEntityMaterializer)");
        RequireAbsent(registry, "Activator.CreateInstance");
        RequireAbsent(registry, "Fallback");
    }

    private static void RequireTypedFamilyRegistrations(string registry)
    {
        RequireOrdered(Method(registry, "RegisterGenericPrefab"),
            "IGenericPrefabNativeAdapter nativeAdapter",
            "new GenericPrefabMaterializer(",
            "_creation",
            "_mutationGate",
            "RegisterRoute(new GenericPrefabRoute(materializer));",
            "return materializer;");
        RequireConstructorArgumentCount(
            Method(registry, "RegisterGenericPrefab"),
            "GenericPrefabMaterializer", 3);
        RequireOrdered(Method(registry, "RegisterElementResource"),
            "IElementResourceNativeAdapter nativeAdapter",
            "new ElementResourceMaterializer(",
            "_creation",
            "_mutationGate",
            "RegisterRoute(new ElementResourceRoute(materializer));",
            "return materializer;");
        RequireConstructorArgumentCount(
            Method(registry, "RegisterElementResource"),
            "ElementResourceMaterializer", 3);
        RequireOrdered(Method(registry, "RegisterBuilding"),
            "IBuildingNativeAdapter nativeAdapter",
            "new BuildingMaterializer(",
            "_creation",
            "_mutationGate",
            "RegisterRoute(new BuildingRoute(materializer));",
            "return materializer;");
        RequireConstructorArgumentCount(
            Method(registry, "RegisterBuilding"), "BuildingMaterializer", 3);
        RequireOrdered(Method(registry, "RegisterIncubation"),
            "IIncubationNativePort nativePort",
            "new IncubationMaterializer(",
            "_creation",
            "_mutationGate",
            "RegisterRoute(new IncubationRoute(materializer));",
            "return materializer;");
        RequireConstructorArgumentCount(
            Method(registry, "RegisterIncubation"), "IncubationMaterializer", 3);
        string route = Method(registry, "RegisterRoute");
        RequireOrdered(route,
            "_familyRoutes.TryAdd(route.Family, route)",
            "throw new InvalidOperationException(");
        Require(route,
            "already has a typed materialization route.");
    }

    private static void RegisterRejectsNullAndDuplicates(string method)
    {
        RequireOrdered(method,
            "if (materializer == null)",
            "throw new ArgumentNullException(nameof(materializer));",
            "_materializers.TryAdd(materializer.Family, materializer)",
            "throw new InvalidOperationException(");
        Require(method, "Entity family '{materializer.Family}' already has a materializer.");
    }

    private static void RequireConstructorArgumentCount(
        string method, string typeName, int expectedCount)
    {
        ObjectCreationExpressionSyntax[] creations = Parse(method)
            .DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(expression => expression.Type.ToString() == typeName)
            .ToArray();
        if (creations.Length != 1
            || creations[0].ArgumentList?.Arguments.Count != expectedCount)
        {
            int actual = creations.Length == 1
                ? creations[0].ArgumentList?.Arguments.Count ?? 0
                : -1;
            throw new InvalidOperationException(
                $"{typeName} constructor must have {expectedCount} arguments; actual={actual}");
        }
    }

    private static void DispatchMethodsUseFamilyOwner(string registry)
    {
        string materialize = Method(
            registry, "Materialize", "EntityLifecycleCommand");
        RequireOrdered(materialize,
            "=> Require(command).Materialize(command);");

        string apply = Method(registry, "ApplyState");
        RequireOrdered(apply,
            "if (target == null)",
            "throw new ArgumentNullException(nameof(target));",
            "Require(command).ApplyState(command, target);");

        string require = Method(registry, "Require");
        RequireOrdered(require,
            "if (command == null)",
            "throw new ArgumentNullException(nameof(command));",
            "command.Identity.Descriptor.Family",
            "out IEntityMaterializer materializer",
            "throw new InvalidOperationException(");
        Require(require,
            "No materializer is registered for '{command.Identity.Descriptor.Family}'.");
    }

    private static void CreationRollbackAndPoisonAreTerminal(string source)
    {
        string creation = Type(source, "EntityCreationMaterialization");
        string execute = Method(creation, "Execute");
        RequireOrdered(execute,
            "if (identity == null)",
            "if (expectedBinding == null || !expectedBinding.Matches(identity))",
            "if (materializeNative == null)",
            "bool admitted = _lifecycles.AdmitCreation(identity);",
            "var observation = new NativeMaterializationObservation();",
            "bool nativeReturned = false;",
            "ExpectedBindingDescriptor observed = materializeNative(observation);",
            "nativeReturned = true;",
            "if (!observation.SideEffectObserved)",
            "if (!expectedBinding.Equals(observed))",
            "_lifecycles.Bind(identity, observed);");
        RequireOrdered(execute,
            "if (observation.SideEffectObserved || nativeReturned)",
            "_lifecycles.PoisonAfterNativeSideEffect(identity);",
            "throw new NativeMaterializationTerminalException(");
        RequireOrdered(execute,
            "if (admitted)",
            "_lifecycles.RollbackUnboundAdmission(identity);",
            "throw;");

        string terminal = Type(source, "NativeMaterializationTerminalException");
        Require(terminal, "public EntityLifecycleIdentity Identity { get; }");
        Require(terminal,
            "Native entity materialization failed after an observable side effect.");

        string observation = Type(source, "NativeMaterializationObservation");
        string mark = Method(observation, "MarkObservableSideEffect");
        RequireOrdered(mark,
            "if (SideEffectObserved)",
            "throw new InvalidOperationException(",
            "SideEffectObserved = true;");
    }

    private static void NativeBuildAndIncubationCallersUsePublicSeams()
    {
        string nativeEvents = Source(
            "Multiplayer/GameBridge/Native/World/NativeEventMaterializationPort.cs");
        string building = Source(
            "Multiplayer/GameBridge/Build/BuildingMaterializer.cs");
        string buildExecutor = Source(
            "Multiplayer/GameBridge/Build/BuildingCommandExecutor.cs");
        string incubation = Source(
            "Multiplayer/GameBridge/World/NativeEventContracts.cs");
        string tools = Source(
            "Multiplayer/GameBridge/Native/NativeBuildToolProductionPorts.cs");
        string registration = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs");
        string composition = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeEntityMaterializationComposition.cs");
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");

        NativeSpawnDispatchIsClosed(nativeEvents);
        NativeIncubationMaterializationMarksSideEffect(nativeEvents);
        BuildMaterializationUsesCreationGate(building, buildExecutor);
        IncubationMaterializationUsesCreationGate(incubation);
        NativeCompositionWiresMaterializerFamilies(tools, registration, composition);
        NativeProductionRuntimeOwnsEntityComposition(registration, composition, runtime);
    }

    private static void NativeSpawnDispatchIsClosed(string source)
    {
        string registry = Source(
            "Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs");
        RequireAbsent(registry, "Materialize(NativeSpawnCommit");
        RequireOrdered(Method(Type(registry, "EntityMaterializerRegistry"),
                "Materialize", "EntityLifecycleCommand"),
            "=> Require(command).Materialize(command);");
        RequireOrdered(Method(Type(registry, "EntityMaterializerRegistry"),
                "RegisterLifecycleMaterializers"),
            "RegisterLifecycleMaterializer<ElementResourceRoute,",
            "ElementResourceEntityLifecycleMaterializer",
            "EntityFamily.ElementResource,",
            "route => new ElementResourceEntityLifecycleMaterializer(",
            "route.Materializer));");

        string port = Type(source, "NativeEventMaterializationPort");
        Require(port, "IIncubationNativePort");
        RequireAbsent(port, "INativeSpawnMaterializationPort");
        RequireAbsent(port, "NativeSpawnCommit");
    }

    private static void NativeIncubationMaterializationMarksSideEffect(string source)
    {
        string materialize = Method(
            Type(source, "NativeEventMaterializationPort"),
            "MaterializeComplete");
        RequireOrdered(materialize,
            "if (commit == null || incubator == null)",
            "if (observation == null)",
            "commit.Phase != IncubationTransitionCommit.TransitionPhase.Complete",
            "_nativeTargets.BeginIncubationCreation(commit.Result.Identity)",
            "_permitIssuer.PermitExecution(",
            "SpawnBabyMethod.Invoke(",
            "if (creation.Captured == null || creation.Captured.IsNullOrDestroyed())",
            "observation.MarkObservableSideEffect();",
            "return creation.BindCaptured();");
    }

    private static void BuildMaterializationUsesCreationGate(
        string building, string executor)
    {
        string materialize = Method(Type(building, "BuildingMaterializer"), "Materialize");
        RequireOrdered(materialize,
            "if (commit == null)",
            "_creation.Execute(",
            "observation => _nativeAdapter.Materialize(commit, observation));");
        RequireOrdered(Type(building, "BuildingMaterializer"),
            "IBuildingNativeAdapter _nativeAdapter",
            "EntityCreationMaterialization _creation",
            "NativeMutationGate _mutationGate");

        string execute = Method(Type(executor, "BuildingCommandExecutor"), "Execute");
        RequireOrdered(execute,
            "if (payload == null)",
            "if (resolvedTarget == null)",
            "if (context == null)",
            "_materializer.Materialize(payload)",
            "return CommandExecutionResult.Success;");
    }

    private static void IncubationMaterializationUsesCreationGate(string source)
    {
        string materialize = Method(Type(source, "IncubationMaterializer"), "Apply");
        RequireOrdered(materialize,
            "if (commit == null)",
            "if (incubator == null || !incubator.TargetId.Equals(commit.IncubatorTarget))",
            "_mutationGate.Require(",
            "if (commit.Phase == IncubationTransitionCommit.TransitionPhase.Start)",
            "_nativePort.ApplyStart(commit, incubator);",
            "_creation.Execute(",
            "observation => _nativePort.MaterializeComplete(");
    }

    private static void NativeCompositionWiresMaterializerFamilies(
        string tools, string registration, string composition)
    {
        RequireOrdered(tools,
            "BuildingMaterializer = dependencies.Lifecycle.BuildingMaterializer;",
            "BuildExecutor = new BuildingCommandExecutor(BuildingMaterializer);");

        string entityComposition = Type(
            composition, "NativeEntityMaterializationComposition");
        Require(entityComposition,
            "internal EntityMaterializerRegistry Materializers { get; }");
        Require(entityComposition,
            "internal GenericPrefabMaterializer GenericPrefab { get; }");
        Require(entityComposition,
            "internal ElementResourceMaterializer ElementResource { get; }");
        Require(entityComposition,
            "internal BuildingMaterializer Building { get; }");
        Require(entityComposition,
            "internal IncubationMaterializer Incubation { get; }");
        Require(entityComposition,
            "internal EntityLifecycleExecutionCatalog EntityLifecycles { get; }");
        RequireOrdered(Constructor(
                entityComposition, "NativeEntityMaterializationComposition"),
            "Materializers = new EntityMaterializerRegistry(",
            "GenericPrefab = Materializers.RegisterGenericPrefab(",
            "ElementResource = Materializers.RegisterElementResource(",
            "Building = Materializers.RegisterBuilding(",
            "NativeEvents = new NativeEventMaterializationPort(",
            "Incubation = Materializers.RegisterIncubation(NativeEvents)",
            "EntityLifecycles = new EntityLifecycleExecutionCatalog(",
            "Materializers,",
            "MutationGate,",
            "destruction);");

        string worldDependencies = Type(
            registration, "NativeWorldRegistrationDependencies");
        Require(worldDependencies,
            "NativeEntityMaterializationComposition entities");
        string worldExecution = Type(
            registration, "NativeWorldExecutionRegistrationSource");
        Require(worldExecution,
            "NativeWorldRegistrationDependencies dependencies");
        RequireOrdered(worldExecution,
            "_catalog = new WorldExecutionCatalog(",
            "dependencies.Entities.NativeEvents",
            "dependencies.Entities.Incubation");

        string toolDependencies = Type(
            registration, "NativeToolsRegistrationDependencies");
        Require(toolDependencies,
            "NativeEntityMaterializationComposition entities");
        RequireOrdered(toolDependencies,
            "new NativeBuildToolProductionDependencies(",
            "entities.Lifecycles,",
            "entities.Building,");
        string toolProposal = Type(
            registration, "NativeToolsProposalRegistrationSource");
        string toolExecution = Type(
            registration, "NativeToolsExecutionRegistrationSource");
        string toolPlanner = Type(
            registration, "NativeToolsPlannerRegistrationSource");
        string lifecycleExecution = Type(
            registration, "NativeEntityLifecycleExecutionSource");
        Require(toolProposal, ": IProductionProposalRegistrationSource");
        Require(toolExecution, ": IProductionExecutionRegistrationSource");
        Require(toolPlanner, ": IProductionPlannerRegistrationSource");
        RequireOrdered(toolExecution,
            "NativeToolsRegistrationDependencies dependencies",
            "_catalog = new NativeToolExecutionCatalog(",
            "dependencies.Ports,",
            "dependencies.MutationGate);");
        RequireOrdered(toolPlanner,
            "NativeToolsRegistrationDependencies dependencies",
            "new NativeToolPlannerCatalog(",
            "dependencies", ".Ports");
        RequireOrdered(lifecycleExecution,
            "EntityLifecycleExecutionCatalog _catalog",
            "EntityLifecycleExecutionCatalog catalog",
            "_catalog = catalog",
            "_catalog.Register(");

        string splitRegistration = string.Concat(
            worldDependencies, worldExecution, toolDependencies,
            toolProposal, toolExecution, toolPlanner, lifecycleExecution);
        RequireAbsent(splitRegistration, "new EntityMaterializerRegistry(");
        RequireAbsent(splitRegistration, "new EntityLifecycleExecutionCatalog(");
        RequireAbsent(splitRegistration, "RegisterGenericPrefab(");
        RequireAbsent(splitRegistration, "RegisterElementResource(");
        RequireAbsent(splitRegistration, "RegisterBuilding(");
        RequireAbsent(splitRegistration, "RegisterIncubation(");
        RequireAbsent(splitRegistration, "RegisterLifecycleMaterializers(");
        RequireAbsent(toolDependencies, "EntityLifecycles");
        RequireAbsent(toolExecution, "EntityLifecycleExecutionCatalog");
        RequireAbsent(registration, "NativeToolsRegistrationSource");
        RequireAbsent(registration, "NativeWorldRegistrationSource");

        string release = Source(
            "Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs");
        // The overload that actually builds the graph. The other two only fill
        // in a default build-facts capture and control-execution slot and then
        // delegate here, so this is the single place the catalog can be wired
        // to anything other than the native runtime's registration sources.
        RequireOrdered(
            Overload(
                Type(release, "ProductionProtocolGraph"),
                "Freeze",
                "IProductionNativeRuntime",
                "ProductionBuildFacts",
                "CanonicalControlExecutionSlot"),
            "new ProductionCommandCatalog(",
            "nativeRuntime?.RegistrationSources,",
            "controlExecution).Freeze(),");
    }

    private static void NativeProductionRuntimeOwnsEntityComposition(
        string registration, string compositionSource, string runtimeSource)
    {
        string productionRoot = Path.Combine(
            FindRepositoryRoot(), "ONI_Together");
        string[] registryOwners = Directory.GetFiles(
                productionRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains(
                "new EntityMaterializerRegistry(", StringComparison.Ordinal))
            .ToArray();
        if (registryOwners.Length != 1
            || !Path.GetFileName(registryOwners[0]).Equals(
                "NativeEntityMaterializationComposition.cs", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "NativeEntityMaterializationComposition must be the unique entity materializer owner.");
        }

        string[] catalogOwners = Directory.GetFiles(
                productionRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains(
                "new EntityLifecycleExecutionCatalog(",
                StringComparison.Ordinal))
            .ToArray();
        if (catalogOwners.Length != 1
            || !Path.GetFileName(catalogOwners[0]).Equals(
                "NativeEntityMaterializationComposition.cs", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "NativeEntityMaterializationComposition must be the unique entity lifecycle catalog owner.");
        }

        string[] compositionOwners = Directory.GetFiles(
                productionRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains(
                "new NativeEntityMaterializationComposition(",
                StringComparison.Ordinal))
            .ToArray();
        if (compositionOwners.Length != 1
            || !Path.GetFileName(compositionOwners[0]).Equals(
                "NativeProductionNativeRuntime.cs", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "NativeProductionNativeRuntime must be the unique entity composition owner.");
        }

        string runtime = Type(runtimeSource, "NativeProductionNativeRuntime");
        RequireOrdered(Constructor(runtime, "NativeProductionNativeRuntime"),
            "var entities = new NativeEntityMaterializationComposition(",
            "var worldSources = new Composition.NativeWorldRegistrationDependencies(entities);",
            "var toolSources = new Composition.NativeToolsRegistrationDependencies(",
            "entities, _toolIngress);",
            "RegistrationSources = new ProductionRegistrationSourceBundle(",
            "new IProductionProposalRegistrationSource[]",
            "new Composition.NativeToolsProposalRegistrationSource()",
            "new IProductionExecutionRegistrationSource[]",
            "new Composition.NativeEntityLifecycleExecutionSource(",
            "entities.EntityLifecycles)",
            "new Composition.NativeWorldExecutionRegistrationSource(worldSources)",
            "new Composition.NativeToolsExecutionRegistrationSource(toolSources)",
            "new IProductionPlannerRegistrationSource[]",
            "new Composition.NativeWorldPlannerRegistrationSource(worldSources)",
            "new Composition.NativeToolsPlannerRegistrationSource(toolSources)");
        RequireAbsent(runtime, "new EntityMaterializerRegistry(");
        RequireAbsent(runtime, "new EntityLifecycleExecutionCatalog(");

        string composition = Type(
            compositionSource, "NativeEntityMaterializationComposition");
        RequireOrdered(Constructor(
                composition, "NativeEntityMaterializationComposition"),
            "Materializers = new EntityMaterializerRegistry(",
            "EntityLifecycles = new EntityLifecycleExecutionCatalog(");

        string splitSources = string.Concat(
            Type(registration, "NativeWorldRegistrationDependencies"),
            Type(registration, "NativeWorldExecutionRegistrationSource"),
            Type(registration, "NativeToolsRegistrationDependencies"),
            Type(registration, "NativeToolsProposalRegistrationSource"),
            Type(registration, "NativeToolsExecutionRegistrationSource"),
            Type(registration, "NativeToolsPlannerRegistrationSource"),
            Type(registration, "NativeEntityLifecycleExecutionSource"));
        RequireAbsent(splitSources, "new NativeEntityMaterializationComposition(");
        RequireAbsent(registration, "NativeToolsRegistrationSource");
        RequireAbsent(registration, "NativeWorldRegistrationSource");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(Directory.GetCurrentDirectory());
             current != null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "ONI_Together.sln")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException("ONI_Together repository root not found");
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();

    private static string Method(
        string type, string methodName, string? firstParameterType = null)
    {
        MethodDeclarationSyntax[] candidates = Parse(type).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == methodName
                && (firstParameterType == null
                    || (method.ParameterList.Parameters.Count > 0
                        && method.ParameterList.Parameters[0].Type?.ToString()
                            == firstParameterType)))
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException(
                $"expected one {methodName} method, found {candidates.Length}");
        return candidates[0].ToFullString();
    }

    /// <summary>
    /// Picks one overload by its whole parameter list.
    /// </summary>
    /// <remarks>
    /// The name alone stopped identifying a method once an entry point grew
    /// convenience overloads, and the first parameter type does not separate
    /// them when the overloads differ only in what they default. Naming every
    /// parameter type is the only description that stays exact.
    /// </remarks>
    private static string Overload(
        string type, string methodName, params string[] parameterTypes)
    {
        MethodDeclarationSyntax[] candidates = Parse(type).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == methodName
                && method.ParameterList.Parameters
                    .Select(parameter => parameter.Type?.ToString() ?? string.Empty)
                    .SequenceEqual(parameterTypes, StringComparer.Ordinal))
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException(
                $"expected one {methodName}({string.Join(", ", parameterTypes)})"
                + $" method, found {candidates.Length}");
        return candidates[0].ToFullString();
    }

    private static string Constructor(string type, string typeName)
    {
        ConstructorDeclarationSyntax[] candidates = Parse(type).DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Where(constructor => constructor.Identifier.ValueText == typeName)
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException(
                $"expected one {typeName} constructor, found {candidates.Length}");
        return candidates[0].ToFullString();
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("missing source contract: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("forbidden source contract: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int offset = 0;
        foreach (string token in tokens)
        {
            int index = source.IndexOf(token, offset, StringComparison.Ordinal);
            if (index < 0)
                throw new InvalidOperationException(
                    "missing or reordered source contract: " + token);
            offset = index + token.Length;
        }
    }
}
