using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class EntityLifecycleCommandContractTests
{
    internal static int RunCli()
    {
        try
        {
            EntityLifecycleContractsAreFailClosed();
            Console.WriteLine("PASS entity lifecycle command contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL entity lifecycle command contract: " + error);
            return 1;
        }
    }

    internal static void EntityLifecycleContractsAreFailClosed()
    {
        string codec = Source(
            "Multiplayer/GameBridge/Entity/EntityLifecycleCommandCodec.cs");
        string catalog = Source(
            "Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs");
        string registry = Source(
            "Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs");

        CodecIsBoundedAndRoundTrips(codec);
        CatalogIsTypedAndEntityScoped(catalog);
        ResolverIsExactAndFailClosed(catalog);
        ExecutorAndMaterializersAreRegistryOwned(catalog, registry);
        FrozenCatalogOwnsTheSyncRegistry();
        ForbiddenFallbacksAreAbsent(codec, catalog, registry);
    }

    private static void CodecIsBoundedAndRoundTrips(string source)
    {
        string codec = Type(source, "EntityLifecycleCommandCodec");
        Require(codec, "public const int CurrentSchemaVersion = 1;");
        Require(codec, "public const int MaximumBytes = 65536;");
        Require(codec, "private static int MaximumDescriptorBytes");
        Require(codec, "=> MaximumBytes - (sizeof(int) * 6) - (sizeof(long) * 2);");

        string encode = Method(codec, "Encode");
        RequireOrdered(encode,
            "if (payload == null)",
            "if (payload.DescriptorPayload.Length > MaximumDescriptorBytes)",
            "writer.Write(CurrentSchemaVersion)",
            "writer.Write((int)payload.Operation)",
            "writer.Write(payload.Identity.NetId)",
            "writer.Write(payload.Identity.Revision)",
            "writer.Write((int)payload.Identity.Descriptor.Family)",
            "writer.Write(payload.Identity.Descriptor.PrefabHash)",
            "writer.Write(payload.Identity.Descriptor.WorldId)",
            "writer.Write(descriptor.Length)",
            "writer.Write(descriptor)",
            "if (stream.Length > MaximumBytes)",
            "return new ImmutablePayload(stream.ToArray())");

        string decode = Method(codec, "TryDecode");
        RequireOrdered(decode,
            "if (encoded == null || encoded.Length > MaximumBytes)",
            "if (reader.ReadInt32() != CurrentSchemaVersion)",
            "EntityLifecycleOperation operation = ReadOperation(reader)",
            "long netId = reader.ReadInt64()",
            "long revision = reader.ReadInt64()",
            "EntityFamily family = ReadFamily(reader)",
            "int prefabHash = reader.ReadInt32()",
            "int worldId = reader.ReadInt32()",
            "int descriptorLength = reader.ReadInt32()",
            "if (descriptorLength < 0 || descriptorLength > MaximumDescriptorBytes)",
            "byte[] descriptor = reader.ReadBytes(descriptorLength)",
            "if (descriptor.Length != descriptorLength)",
            "if (stream.Position != stream.Length)",
            "var identity = new EntityLifecycleIdentity(",
            "new EntityAllocationDescriptor(family, prefabHash, worldId)",
            "payload = new EntityLifecycleCommand(",
            "operation,",
            "identity,",
            "new ImmutablePayload(descriptor)",
            "return true");
        Require(decode, "exception is IOException");
        Require(decode, "exception is ArgumentException");
        Require(decode, "exception is OverflowException");

        RequireOrdered(Method(codec, "ReadOperation"),
            "int value = reader.ReadInt32()",
            "if (!Enum.IsDefined(typeof(EntityLifecycleOperation), value))",
            "return (EntityLifecycleOperation)value");
        RequireOrdered(Method(codec, "ReadFamily"),
            "int value = reader.ReadInt32()",
            "if (!Enum.IsDefined(typeof(EntityFamily), value))",
            "return (EntityFamily)value");
    }

    private static void CatalogIsTypedAndEntityScoped(string source)
    {
        string catalog = Type(source, "EntityLifecycleExecutionCatalog");
        Require(catalog, "private readonly IEntityLifecycleCommandCodec _codec;");
        Require(catalog, "private readonly EntityLifecycleTargetResolver _resolver;");
        Require(catalog, "private readonly EntityLifecycleCommandExecutor _executor;");
        Require(catalog, "private readonly NativeMutationGate _mutationGate;");

        RequireOrdered(Constructor(catalog, "EntityLifecycleExecutionCatalog"),
            "_codec = new EntityLifecycleCommandCodec();",
            "_resolver = new EntityLifecycleTargetResolver(",
            "lifecycles ?? throw new ArgumentNullException(nameof(lifecycles))",
            "nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets))",
            "_executor = new EntityLifecycleCommandExecutor(",
            "lifecycles,",
            "destruction ?? throw new ArgumentNullException(nameof(destruction))",
            "materializers ?? throw new ArgumentNullException(nameof(materializers))",
            "_mutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));",
            "materializers.RegisterLifecycleMaterializers();");

        string register = Method(catalog, "Register");
        RequireOrdered(register,
            "if (builder == null)",
            "var bindings = new SyncHandlerBinding<EntityLifecycleCommand, EntityLifecycleTarget>(",
            "new SyncPayloadBinding<EntityLifecycleCommand>(",
            "new SyncCodecBinding<EntityLifecycleCommand>(",
            "\"entity.lifecycle.command.binary.v1\", _codec",
            "new SyncExecutionBinding<EntityLifecycleCommand, EntityLifecycleTarget>(",
            "new SyncTargetBinding<EntityLifecycleCommand, EntityLifecycleTarget>(",
            "\"entity.lifecycle.target.v1\", _resolver",
            "new SyncExecutorBinding<EntityLifecycleCommand, EntityLifecycleTarget>(",
            "\"entity.lifecycle.executor.v1\"",
            "new NativeMutationCommandExecutor<",
            "EntityLifecycleCommand, EntityLifecycleTarget>(",
            "_mutationGate, _executor",
            "builder.Add(new SyncRegistration<EntityLifecycleCommand, EntityLifecycleTarget>(",
            "EntityLifecycleContractIds.Command",
            "CommandKind.EntityLifecycle",
            "CommandScope.Entity");
    }

    private static void ResolverIsExactAndFailClosed(string source)
    {
        string resolver = Type(source, "EntityLifecycleTargetResolver");
        Require(resolver,
            "private readonly IEntityLifecycleOperationLookup _lookup;");
        Require(resolver, "private readonly INativeTargetHandlePort _nativeTargets;");
        RequireOrdered(Method(resolver, "TryResolve"),
            "if (payload == null)",
            "if (target == null)",
            "if (payload.Identity.Descriptor.Family == EntityFamily.Minion)",
            "return Fail(TargetResolutionFailure.ScopeMismatch",
            "if (target.Scope != CommandScope.Entity)",
            "if (!payload.Identity.ToTarget(target.Scope).Equals(target))",
            "return Fail(TargetResolutionFailure.RevisionMismatch",
            "if (payload.Operation == EntityLifecycleOperation.Create)",
            "new PlannedCreationTarget(",
            "payload.Identity",
            "new ExpectedBindingDescriptor(payload.Identity)",
            "failure = TargetResolutionFailure.None",
            "return true",
            "if (payload.Operation != EntityLifecycleOperation.BindExisting",
            "&& payload.Operation != EntityLifecycleOperation.ApplyState",
            "&& payload.Operation != EntityLifecycleOperation.Tombstone)",
            "return Fail(TargetResolutionFailure.ScopeMismatch",
            "IdentityLookupResult lookup = _lookup.Lookup(payload.Operation, target)",
            "failure = Map(lookup.Status)",
            "lookup.Identity == null",
            "!lookup.Identity.Equals(payload.Identity)",
            "failure = TargetResolutionFailure.RevisionMismatch",
            "var existing = new ResolvedEntityTarget(target, lookup.Identity)",
            "failure = _nativeTargets.ValidateBoundTarget(existing)",
            "if (failure != TargetResolutionFailure.None)",
            "resolvedTarget = EntityLifecycleTarget.ForExisting(existing)",
            "return true");

        RequireOrdered(Method(resolver, "Map"),
            "IdentityLookupStatus.Found => TargetResolutionFailure.None",
            "IdentityLookupStatus.Missing => TargetResolutionFailure.Missing",
            "IdentityLookupStatus.RevisionMismatch => TargetResolutionFailure.RevisionMismatch",
            "IdentityLookupStatus.Tombstoned => TargetResolutionFailure.Tombstoned",
            "IdentityLookupStatus.ScopeMismatch => TargetResolutionFailure.ScopeMismatch",
            "_ => throw new ArgumentOutOfRangeException(nameof(status))");
    }

    private static void ExecutorAndMaterializersAreRegistryOwned(
        string catalogSource, string registrySource)
    {
        string executor = Type(catalogSource, "EntityLifecycleCommandExecutor");
        Require(executor, "private readonly LifecycleRegistry _lifecycles;");
        Require(executor, "private readonly IDestructionCoordinator _destruction;");
        Require(executor, "private readonly EntityMaterializerRegistry _materializers;");
        RequireOrdered(Method(executor, "Execute"),
            "if (payload == null)",
            "throw new ArgumentNullException(nameof(payload));",
            "if (resolvedTarget == null)",
            "throw new ArgumentNullException(nameof(resolvedTarget));",
            "if (context == null)",
            "throw new ArgumentNullException(nameof(context));",
            "if (payload.Operation == EntityLifecycleOperation.BindExisting)",
            "_lifecycles.BindAfterNativeRestore(",
            "if (payload.Operation == EntityLifecycleOperation.Tombstone)",
            "_destruction.Destroy(",
            "return _materializers.Execute(");

        string registry = Type(registrySource, "EntityMaterializerRegistry");
        string execute = Method(registry, "Execute");
        RequireOrdered(execute,
            "if (command == null)",
            "if (target == null)",
            "if (context == null)",
            "if (command.Operation == EntityLifecycleOperation.Create)",
            "if (!target.IsCreation)",
            "ExpectedBindingDescriptor observed = Materialize(command)",
            "!observed.Equals(target.PlannedCreation.ExpectedBinding)",
            "return CommandExecutionResult.Success",
            "if (command.Operation == EntityLifecycleOperation.ApplyState)",
            "if (target.IsCreation)",
            "ApplyState(command, target.Existing)",
            "return CommandExecutionResult.Success",
            "throw new InvalidOperationException(");
        RequireOrdered(Method(registry, "Require"),
            "command.Identity.Descriptor.Family",
            "out IEntityMaterializer materializer",
            "throw new InvalidOperationException(");

        RequireOrdered(Method(registry, "RegisterLifecycleMaterializers"),
            "EntityFamily.GenericPrefab",
            "new GenericPrefabEntityLifecycleMaterializer(",
            "EntityFamily.ElementResource",
            "new ElementResourceEntityLifecycleMaterializer(",
            "EntityFamily.Building",
            "new BuildingEntityLifecycleMaterializer(");
        RequireOrdered(Method(Type(catalogSource,
                "GenericPrefabEntityLifecycleMaterializer"), "Materialize"),
            "RequireCreate(command)",
            "DecodeGenericPrefab(",
            "_materializer.Materialize(descriptor)");
        Require(Method(Type(catalogSource,
                "GenericPrefabEntityLifecycleMaterializer"), "ApplyState"),
            "throw new InvalidOperationException(");
    }

    private static void FrozenCatalogOwnsTheSyncRegistry()
    {
        string source = Source(
            "Multiplayer/Integration/Bootstrap/ProductionCommandCatalog.cs");
        string freeze = Method(Type(source, "ProductionCommandCatalog"), "Freeze");
        RequireOrdered(freeze,
            "var executionBuilder = new SyncRegistryBuilder();",
            "source.RegisterExecutions(executionBuilder)",
            "SyncRegistry executions = executionBuilder.Freeze();",
            "return new FrozenProductionCommandCatalog(");
        string frozen = Type(source, "FrozenProductionCommandCatalog");
        Require(frozen, "public SyncRegistry Executions { get; }");
        Require(frozen, "Executions = executions");

        string composition = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs");
        string toolProposal = Type(
            composition, "NativeToolsProposalRegistrationSource");
        string toolExecution = Type(
            composition, "NativeToolsExecutionRegistrationSource");
        string toolPlanner = Type(
            composition, "NativeToolsPlannerRegistrationSource");
        string lifecycleExecution = Type(
            composition, "NativeEntityLifecycleExecutionSource");
        string entityComposition = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeEntityMaterializationComposition.cs");
        RequireOrdered(
            Constructor(
                Type(entityComposition, "NativeEntityMaterializationComposition"),
                "NativeEntityMaterializationComposition"),
            "EntityLifecycles = new EntityLifecycleExecutionCatalog(");
        Require(toolProposal, ": IProductionProposalRegistrationSource");
        Require(toolExecution, ": IProductionExecutionRegistrationSource");
        Require(toolPlanner, ": IProductionPlannerRegistrationSource");
        RequireOrdered(toolExecution,
            "NativeToolsRegistrationDependencies dependencies",
            "_catalog = new NativeToolExecutionCatalog(",
            "public void RegisterExecutions(",
            "_catalog.Register(");
        RequireOrdered(lifecycleExecution,
            ": IProductionExecutionRegistrationSource",
            "EntityLifecycleExecutionCatalog _catalog",
            "EntityLifecycleExecutionCatalog catalog",
            "_catalog = catalog",
            "public void RegisterExecutions(",
            "_catalog.Register(");
        RequireAbsent(toolProposal, "EntityLifecycleExecutionCatalog");
        RequireAbsent(toolExecution, "EntityLifecycleExecutionCatalog");
        RequireAbsent(toolPlanner, "EntityLifecycleExecutionCatalog");
        RequireAbsent(lifecycleExecution, "new EntityLifecycleExecutionCatalog(");
        RequireAbsent(composition, "NativeToolsRegistrationSource");
    }

    private static void ForbiddenFallbacksAreAbsent(
        string codec, string catalog, string registry)
    {
        foreach (string source in new[] { codec, catalog, registry })
        {
            RequireAbsent(source, "Activator");
            RequireAbsent(source, "System.Reflection");
            RequireAbsent(source, ".Invoke(");
            RequireAbsent(source, "default(");
            RequireAbsent(source, "Fallback");
            RequireAbsent(source, "NoOp");
            RequireAbsent(source, "noop");
        }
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

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("forbidden source contract: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        string haystack = Compact(source);
        int offset = 0;
        foreach (string token in tokens)
        {
            string needle = Compact(token);
            int index = haystack.IndexOf(needle, offset, StringComparison.Ordinal);
            if (index < 0)
                throw new InvalidOperationException(
                    "missing or reordered source contract: " + token);
            offset = index + needle.Length;
        }
    }

    private static string Compact(string source)
        => string.Join(" ", source.Split(
            new[] { ' ', '\t', '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries));
}
