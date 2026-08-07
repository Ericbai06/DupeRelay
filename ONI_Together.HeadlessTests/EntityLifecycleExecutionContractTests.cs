using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class EntityLifecycleExecutionContractTests
{
    internal static int RunCli()
    {
        try
        {
            EntityLifecycleExecutionContractsAreFailClosed();
            Console.WriteLine("PASS entity lifecycle execution contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL entity lifecycle execution contract: " + error);
            return 1;
        }
    }

    internal static void EntityLifecycleExecutionContractsAreFailClosed()
    {
        string catalog = Source(
            "Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs");
        string identityLookup = Source(
            "Multiplayer/GameBridge/Entity/IdentityLookup.cs");
        string registry = Source(
            "Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs");
        string lifecycle = Source(
            "Multiplayer/GameBridge/Entity/LifecycleRegistry.cs");
        string materializers = Source(
            "Multiplayer/GameBridge/Entity/NativeMaterializers.cs");
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");
        string registration = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs");

        OperationAwareResolverIsStateAndOperationScoped(
            catalog, identityLookup, lifecycle);
        ExecutorUsesLifecycleAndDestructionSeams(catalog);
        ApplyStateIsTerminalWithoutNativeSeam(catalog, registry);
        DestructionFailurePoisonsAndFailsClosed(materializers, lifecycle);
        NativeOwnsOneDestructionCoordinator(runtime, registration);
    }

    private static void OperationAwareResolverIsStateAndOperationScoped(
        string source, string identityLookupSource, string lifecycleSource)
    {
        Require(identityLookupSource, "interface IEntityLifecycleOperationLookup");
        string lookup = Type(identityLookupSource, "IEntityLifecycleOperationLookup");
        RequireOrdered(lookup,
            "IdentityLookupResult Lookup(",
            "EntityLifecycleOperation operation",
            "SyncTargetId target");

        string resolver = Type(source, "EntityLifecycleTargetResolver");
        Require(resolver, "private readonly IEntityLifecycleOperationLookup _lookup;");
        string resolve = Method(resolver, "TryResolve");
        RequireOrdered(resolve,
            "IdentityLookupResult lookup = _lookup.Lookup(payload.Operation, target)",
            "failure = Map(lookup.Status)");
        RequireAbsent(resolve, "_lookup.Lookup(target)");

        string lifecycle = Type(lifecycleSource, "LifecycleRegistry");
        string operationLookup = Method(
            lifecycle, "Lookup", "EntityLifecycleOperation");
        RequireOrdered(operationLookup,
            "if (operation == EntityLifecycleOperation.BindExisting)",
            "entry.RequiresNativeRestoreBinding",
            "entry.State != LifecycleState.Allocated",
            "if (operation == EntityLifecycleOperation.ApplyState",
            "|| operation == EntityLifecycleOperation.Tombstone)",
            "entry.State != LifecycleState.Bound");
    }

    private static void ExecutorUsesLifecycleAndDestructionSeams(string source)
    {
        string executor = Type(source, "EntityLifecycleCommandExecutor");
        RequireAny(executor,
            "private readonly LifecycleRegistry _lifecycles;",
            "private readonly IIdentityLifecyclePort _lifecycles;");
        RequireAny(executor,
            "private readonly DestructionCoordinator _destruction;",
            "private readonly IDestructionCoordinator _destruction;");

        string constructor = Constructor(executor,
            "EntityLifecycleCommandExecutor");
        Require(constructor, "LifecycleRegistry lifecycles");
        Require(constructor, "EntityMaterializerRegistry materializers");
        RequireAny(constructor,
            "DestructionCoordinator destruction",
            "IDestructionCoordinator destruction");

        string execute = Method(executor, "Execute");
        RequireOrdered(execute,
            "if (payload.Operation == EntityLifecycleOperation.BindExisting)",
            "_lifecycles.BindAfterNativeRestore(",
            "return CommandExecutionResult.Success",
            "if (payload.Operation == EntityLifecycleOperation.Tombstone)",
            "_destruction.Destroy(",
            "return CommandExecutionResult.Success");
        Require(execute, "EntityLifecycleOperation.ApplyState");
        Require(execute, "_materializers.Execute(");
    }

    private static void ApplyStateIsTerminalWithoutNativeSeam(
        string catalogSource, string registrySource)
    {
        string executor = Method(
            Type(catalogSource, "EntityLifecycleCommandExecutor"), "Execute");
        RequireOrdered(executor,
            "if (payload.Operation == EntityLifecycleOperation.Tombstone)",
            "_destruction.Destroy(",
            "return CommandExecutionResult.Success;",
            "return _materializers.Execute(");

        string registry = Type(registrySource, "EntityMaterializerRegistry");
        string execute = Method(registry, "Execute");
        Require(execute, "Entity lifecycle operation has no registered native execution seam.");
        RequireOrdered(execute,
            "if (command.Operation == EntityLifecycleOperation.ApplyState)",
            "ApplyState(command, target.Existing)");
        foreach (string materializerName in new[]
        {
            "GenericPrefabEntityLifecycleMaterializer",
            "ElementResourceEntityLifecycleMaterializer",
            "BuildingEntityLifecycleMaterializer"
        })
        {
            string materializer = Type(catalogSource, materializerName);
            string apply = Method(materializer, "ApplyState");
            RequireOrdered(apply, "throw new InvalidOperationException(");
        }
    }

    private static void DestructionFailurePoisonsAndFailsClosed(
        string materializersSource, string lifecycleSource)
    {
        string coordinator = Type(materializersSource, "DestructionCoordinator");
        string destroy = Method(coordinator, "Destroy");
        RequireOrdered(destroy,
            "if (!_lifecycles.BeginNativeCleanup(identity))",
            "try",
            "_nativeAdapter.Destroy(target)",
            "_lifecycles.CompleteNativeCleanup(identity)",
            "catch",
            "_lifecycles.PoisonAfterNativeSideEffect(identity)");
        RequireAny(destroy,
            "throw new NativeDestructionTerminalException(",
            "throw new InvalidOperationException(",
            "throw;");

        string lifecycle = Type(lifecycleSource, "LifecycleRegistry");
        string poison = Method(lifecycle, "PoisonAfterNativeSideEffect");
        RequireOrdered(poison,
            "Require(identity)",
            "_allocator.PoisonAfterNativeSideEffect();",
            "_poisoned = true;");
        Require(lifecycle, "Entity lifecycle registry is poisoned for the active generation.");
    }

    private static void NativeOwnsOneDestructionCoordinator(
        string runtimeSource, string registrationSource)
    {
        string[] owners = Directory.GetFiles(
                Path.Combine(FindRepositoryRoot(), "ONI_Together"),
                "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains(
                "new DestructionCoordinator(", StringComparison.Ordinal))
            .ToArray();
        if (owners.Length != 1
            || !Path.GetFileName(owners[0]).Equals(
                "NativeProductionNativeRuntime.cs", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "NativeProductionNativeRuntime must be the unique destruction owner.");
        }

        string runtime = Type(runtimeSource, "NativeProductionNativeRuntime");
        Require(runtime, "new DestructionCoordinator(");
        Require(runtime, "inputs.Lifecycles");
        Require(runtime, "destruction");
        Require(runtime, "new NativeEntityMaterializationComposition(");

        string[] compositionOwners = Directory.GetFiles(
                Path.Combine(FindRepositoryRoot(), "ONI_Together"),
                "*.cs", SearchOption.AllDirectories)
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

        string toolDependencies = Type(
            registrationSource, "NativeToolsRegistrationDependencies");
        string toolProposal = Type(
            registrationSource, "NativeToolsProposalRegistrationSource");
        string toolExecution = Type(
            registrationSource, "NativeToolsExecutionRegistrationSource");
        string toolPlanner = Type(
            registrationSource, "NativeToolsPlannerRegistrationSource");
        string lifecycleExecution = Type(
            registrationSource, "NativeEntityLifecycleExecutionSource");
        Require(toolDependencies, "NativeEntityMaterializationComposition entities");
        Require(toolProposal, ": IProductionProposalRegistrationSource");
        Require(toolExecution, ": IProductionExecutionRegistrationSource");
        Require(toolPlanner, ": IProductionPlannerRegistrationSource");
        RequireOrdered(lifecycleExecution,
            "EntityLifecycleExecutionCatalog _catalog",
            "EntityLifecycleExecutionCatalog catalog",
            "_catalog = catalog",
            "_catalog.Register(");
        RequireAbsent(toolDependencies, "EntityLifecycles");
        RequireAbsent(toolProposal, "EntityLifecycleExecutionCatalog");
        RequireAbsent(toolExecution, "EntityLifecycleExecutionCatalog");
        RequireAbsent(toolPlanner, "EntityLifecycleExecutionCatalog");
        RequireAbsent(lifecycleExecution, "new EntityLifecycleExecutionCatalog(");
        foreach (string registrationCall in new[]
        {
            "RegisterGenericPrefab(",
            "RegisterElementResource(",
            "RegisterBuilding(",
            "RegisterIncubation(",
            "RegisterLifecycleMaterializers("
        })
        {
            RequireAbsent(toolDependencies, registrationCall);
            RequireAbsent(toolProposal, registrationCall);
            RequireAbsent(toolExecution, registrationCall);
            RequireAbsent(toolPlanner, registrationCall);
            RequireAbsent(lifecycleExecution, registrationCall);
        }
        RequireAbsent(registrationSource, "NativeToolsRegistrationSource");

        string entityComposition = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeEntityMaterializationComposition.cs");
        RequireOrdered(
            Constructor(
                Type(entityComposition, "NativeEntityMaterializationComposition"),
                "NativeEntityMaterializationComposition"),
            "Materializers = new EntityMaterializerRegistry(",
            "EntityLifecycles = new EntityLifecycleExecutionCatalog(");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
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
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together/ONI_Together.csproj")))
                return Path.Combine(current.FullName, "ONI_Together");
        }
        throw new DirectoryNotFoundException(
            "ONI_Together repository root not found");
    }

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

    private static string Constructor(string type, string typeName)
        => Parse(type).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(constructor => constructor.Identifier.ValueText == typeName)
            .ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("missing source contract: " + token);
    }

    private static void RequireAny(string source, params string[] tokens)
    {
        if (!tokens.Any(token => source.Contains(token, StringComparison.Ordinal)))
            throw new InvalidOperationException(
                "missing any source contract: " + string.Join(" | ", tokens));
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
