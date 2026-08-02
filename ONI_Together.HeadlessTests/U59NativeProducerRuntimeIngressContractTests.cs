using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class U59NativeProducerRuntimeIngressContractTests
{
    private const string FormerUnavailable =
        "UnavailableNoSafeHarmonyCallback";

    private const string ProducerTargetId =
        "producer.state-machine-updater.add-bucket";

    private static readonly string[] ForbiddenProducerTargetIds =
    {
        "producer.updater-manager.add",
        "producer.sim-and-render-scheduler.schedule",
        "producer.sim-and-render-scheduler.register-batch-update",
        "producer.state-machine-bucket-group.add-bucket"
    };

    internal static int RunCli()
    {
        try
        {
            U59NativeProducerRuntimeIngressContractIsOperational();
            Console.WriteLine(
                "PASS U59 native producer runtime ingress contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL U59 native producer runtime ingress contract: " + error);
            return 1;
        }
    }

    internal static void U59NativeProducerRuntimeIngressContractIsOperational()
    {
        string catalog = string.Join(
            "\n",
            Source("Multiplayer/GameBridge/U59/Harmony/U59HarmonyTargetCatalog.cs"),
            Source("Multiplayer/GameBridge/U59/Harmony/U59HarmonyTargetCatalog.Abi.cs"),
            Source("Multiplayer/GameBridge/U59/Harmony/U59HarmonyTargetCatalog.Native.cs"),
            Source("Multiplayer/GameBridge/U59/Harmony/U59HarmonyTargetCatalog.Producers.cs"));
        string bootstrap = Source(
            "Multiplayer/GameBridge/U59/Harmony/U59HarmonyBootstrap.cs");
        string callbacks = Source(
            "Multiplayer/GameBridge/U59/Harmony/U59NativeProducerCallbacks.cs");
        string runtime = Source(
            "Multiplayer/GameBridge/U59/Composition/U59ProductionNativeRuntime.cs");
        string boundary = Source(
            "Multiplayer/GameBridge/U59/U59ProductionBoundary.cs");
        string layoutRuntime = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutRuntime.cs");

        RequireProducerFactContract(catalog);
        RequireCatalogTargetFamilies(catalog);
        RequirePublicU59ProducerAbi();
        RequireCallbackOwnership(bootstrap, callbacks);
        RequireProductionOwnerContract(bootstrap);
        RequireProductionCallerIdentity(runtime, boundary, layoutRuntime, catalog);
        RequireForbiddenIngressShapes(catalog, bootstrap, callbacks,
            runtime, boundary, layoutRuntime);
    }

    internal static void U59NativeProducerRuntimeIngressIsFailClosed()
        => U59NativeProducerRuntimeIngressContractIsOperational();

    private static void RequireProducerFactContract(string source)
    {
        Require(source, "public enum U59NativeProducerTargetAvailability");
        Require(source, "AvailableExactHarmonyCallback");
        RequireAbsent(source, FormerUnavailable);
        Require(source, "public sealed class U59NativeProducerTargetFact");
        RequireOrdered(source,
            "public string TargetId { get; }",
            "public MethodInfo Target { get; }",
            "public U59NativeProducerTargetAvailability Availability { get; }");
        RequireOrdered(source,
            "TargetId = targetId",
            "Target = target ?? throw new ArgumentNullException(nameof(target))",
            "Availability = U59NativeProducerTargetAvailability");
        Require(source, ".AvailableExactHarmonyCallback");
        Require(source, "IReadOnlyList<U59NativeProducerTargetFact> NativeProducerTargets");
        Require(source, "GetNativeProducerTarget(");
        RequireAbsent(source, "U59NativeProducerIngressUnavailableException");
        RequireAbsent(source, "RequireNativeProducerIngressAvailable");
        RequireAbsent(source, "return null;");
        RequireAbsent(source, "default(U59NativeProducerTargetFact)");

        CompilationUnitSyntax root = Parse(source);
        TypeDeclarationSyntax fact = Type(root, "U59NativeProducerTargetFact");
        ConstructorDeclarationSyntax constructor = fact.DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Single();
        Require(constructor.ToFullString(),
            "Availability = U59NativeProducerTargetAvailability");
        Require(constructor.ToFullString(), ".AvailableExactHarmonyCallback");
    }

    private static void RequireCatalogTargetFamilies(string source)
    {
        Require(source, "public const string U59AssemblySha256");
        Require(source, "ValidateU59AssemblyFingerprint();");
        Require(source, "internal static void ValidateU59AssemblyFingerprint()");
        Require(source, "SHA256.Create()");
        Require(source, "U59 Assembly-CSharp fingerprint mismatch");
        RequireOrdered(source,
            "catalog.RegisterNativeTargets();",
            "catalog.ResolveAll();",
            "catalog.RegisterNativeProducerTargetFacts();");
        Require(source, "\"producer.state-machine-updater.add-bucket\"");
        RequireAbsent(source, "SimAndRenderScheduler.Add");
        RequireAbsent(source, "InternalUpdate");

        CompilationUnitSyntax root = Parse(source);
        MethodDeclarationSyntax registration = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText
                == "RegisterNativeProducerTargetFacts"
                && method.Body != null);
        string[] registeredIds = registration.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => invocation.Expression.ToString()
                == "RegisterNativeProducerTarget")
            .Select(invocation => StringArgument(invocation, 0))
            .ToArray();
        Equal(1, registeredIds.Length,
            "native producer target registration count");
        Equal(ProducerTargetId, registeredIds[0],
            "native producer target id");
        foreach (string forbiddenTargetId in ForbiddenProducerTargetIds)
            RequireAbsent(registration.ToFullString(),
                "\"" + forbiddenTargetId + "\"");
    }

    private static void RequireCallbackOwnership(
        string source,
        string callbackSource)
    {
        Require(source, "catalog.Get(\"game.sim-every-tick\")");
        Require(source, "prefix: Method(nameof(SimEveryTickPrefix))");
        Require(source, "postfix: Method(nameof(SimEveryTickPostfix))");
        Require(source, "finalizer: Method(nameof(SimEveryTickFinalizer))");
        Require(source, "catalog.Get(\"game.on-spawn\")");
        Require(source, "nameof(U59WorldLifecycleAdapter.GameOnSpawnPostfix)");
        Require(source, "RequireRuntime().Simulation\n                .BeginSimEveryTick");
        Require(source, "runtime.Simulation.CompleteSimEveryTick");
        Require(source, "runtime.Simulation.AbortSimEveryTick");
        RequireInvocationCount(source, "catalog.Get(\"game.sim-every-tick\")", 1);
        RequireInvocationCount(source, "catalog.Get(\"game.on-spawn\")", 1);
        RequireInvocationCount(source,
            "nameof(U59WorldLifecycleAdapter.GameOnSpawnPostfix)", 1);
        RequireAbsent(source, "SimEveryTickPrefix(Game");

        CompilationUnitSyntax root = Parse(source);
        MethodDeclarationSyntax patch = Method(root, "PatchNativeProducerCallbacks");
        string[] callbackIds = patch.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => invocation.Expression.ToString() == "catalog.Get")
            .Select(invocation => StringArgument(invocation, 0))
            .ToArray();
        Equal(1, callbackIds.Length,
            "native producer Harmony callback target count");
        Equal(ProducerTargetId, callbackIds[0],
            "native producer callback target id");

        InvocationExpressionSyntax[] patches = patch.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => invocation.Expression.ToString() is
                "PatchPrefix" or "PatchPostfix" or "PatchFinalizer")
            .ToArray();
        Equal(3, patches.Length, "native producer Harmony patch invocation count");
        Require(patch.ToFullString(), "nameof(U59NativeProducerCallbacks.AddBucketPrefix)");
        Require(patch.ToFullString(), "nameof(U59NativeProducerCallbacks.AddBucketPostfix)");
        Require(patch.ToFullString(), "nameof(U59NativeProducerCallbacks.AddBucketFinalizer)");

        RequireBucketCallbackSemantics(Parse(callbackSource));
    }

    private static void RequireProductionOwnerContract(string source)
    {
        CompilationUnitSyntax root = Parse(source);
        TypeDeclarationSyntax runtime = Type(root, "InstalledCallbackRuntime");
        string ownerName = RuntimeOwnerMember(runtime);
        ConstructorDeclarationSyntax constructor = runtime.DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Single();
        string ownerParameter = constructor.ParameterList.Parameters
            .Single(parameter => parameter.Type?.ToString()
                .EndsWith("U59NativeLayoutProducerIngress", StringComparison.Ordinal)
                == true)
            .Identifier.ValueText;
        Require(constructor.ToFullString(),
            ownerName + " = " + ownerParameter);

        MethodDeclarationSyntax install = Method(root, "InstallPrepared");
        Require(install.ToFullString(), "new InstalledCallbackRuntime(");
        Require(install.ToFullString(), "PatchNativeProducerCallbacks(");
        if (!install.ParameterList.Parameters.Any(parameter =>
                parameter.Type?.ToString().EndsWith(
                    "U59NativeLayoutProducerIngress", StringComparison.Ordinal)
                == true))
            throw new InvalidOperationException(
                "InstallPrepared must receive the canonical producer ingress owner");

        MethodDeclarationSyntax teardown = Method(root, "Teardown");
        Require(teardown.ToFullString(), "ResetCallbackRuntime(");
        Require(teardown.ToFullString(), "runtime");
        Require(teardown.ToFullString(), "_installedRuntime = null;");

        MethodDeclarationSyntax reset = Method(root, "ResetCallbackRuntime");
        Require(reset.ToFullString(), "_runtime = null;");
        RequireProducerOwnerClear(reset.ToFullString());
    }

    private static void RequireBucketCallbackSemantics(CompilationUnitSyntax root)
    {
        MethodDeclarationSyntax[] observeMethods = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.ToFullString().Contains(
                "ObserveBucketRegistration", StringComparison.Ordinal))
            .ToArray();
        Equal(1, observeMethods.Length,
            "bucket registration observation callback count");
        string observe = observeMethods[0].ToFullString();
        Require(observe, "RequireNativeProducerIngress()");
        Require(observe, "__state.Target");
        Require(observe, "__state.Updater");
        Require(observe, "__state.Rate");
        Require(observe, "__state.Bucket");
        RequireAbsent(observe, "__exception");

        MethodDeclarationSyntax[] abortMethods = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.ToFullString().Contains(
                "AbortBucketRegistration", StringComparison.Ordinal))
            .ToArray();
        Equal(1, abortMethods.Length,
            "bucket registration abort callback count");
        string abort = abortMethods[0].ToFullString();
        Require(abort, "RequireNativeProducerIngress()");
        Require(abort, "__exception");
        RequireOrdered(abort,
            "__exception",
            "AbortBucketRegistration");

        TypeDeclarationSyntax callbackType = Type(
            root, "U59NativeProducerCallbacks");
        MethodDeclarationSyntax prefix = Method(callbackType, "AddBucketPrefix");
        EqualSequence(
            new[] { "__instance", "update_rate", "bucket", "__state" },
            ParameterNames(prefix));
        RequireParameterType(prefix, "__instance", "StateMachineUpdater");
        RequireParameterType(prefix, "update_rate", "UpdateRate");
        RequireParameterType(prefix, "bucket",
            "StateMachineUpdater.BaseUpdateBucket");
        RequireParameterType(prefix, "__state", "U59NativeProducerCallbackState");
        MethodDeclarationSyntax postfix = Method(callbackType, "AddBucketPostfix");
        EqualSequence(new[] { "__state" }, ParameterNames(postfix));
        MethodDeclarationSyntax finalizer = Method(
            callbackType, "AddBucketFinalizer");
        EqualSequence(new[] { "__exception", "__state" }, ParameterNames(finalizer));
        RequireParameterType(finalizer, "__exception", "Exception");
        RequireParameterType(finalizer, "__state", "U59NativeProducerCallbackState");
    }

    private static void RequireProductionCallerIdentity(
        string runtimeSource,
        string boundarySource,
        string layoutRuntimeSource,
        string catalogSource)
    {
        string source = string.Join("\n",
            runtimeSource, boundarySource, layoutRuntimeSource, catalogSource);
        CompilationUnitSyntax root = Parse(source);
        Creation(root, "U59NativeLayoutProducerTargetCatalog");
        const string targetCatalog = "producerTargets";
        string layout = RequireSingleConstruction(root, "U59NativeLayoutPort");
        string session = RequireSingleConstruction(
            root, "U59NativeLayoutProductionSession");

        ObjectCreationExpressionSyntax guardsCreation = Creation(
            root, "U59NativeLayoutSinkGuards");
        RequireArgumentsContain(guardsCreation, targetCatalog,
            "native layout sink guards must use the producer target catalog");

        ObjectCreationExpressionSyntax sessionCreation = Creation(
            root, "U59NativeLayoutProductionSession");
        RequireArgumentsContain(sessionCreation, targetCatalog,
            "native layout session must use the producer target catalog");
        RequireArgumentsContain(sessionCreation, "U59NativeLayoutSinkGuards",
            "native layout session must use the catalog guards");
        RequireArgumentsContain(sessionCreation, layout,
            "native layout session must use the canonical layout owner");
        RequireArgumentsContain(sessionCreation, "U59FirstpassAssemblySha256",
            "native layout session must use the verified U59 fingerprint");

        ObjectCreationExpressionSyntax ingressCreation = Creation(
            root, "U59NativeLayoutProducerIngress");
        RequireArgumentsContain(ingressCreation, session,
            "producer ingress must use the native layout session");

        ObjectCreationExpressionSyntax simulationCreation = Creation(
            root, "U59CanonicalSimulationStatePort");
        RequireArgumentsContain(simulationCreation, layout,
            "canonical simulation state must use the exact native layout owner");

        Require(runtimeSource, "new U59NativeLayoutRuntime(catalog)");
        Require(runtimeSource, "_boundary.Install(simulation, _nativeLayout.Ingress)");
        Require(runtimeSource, "_nativeLayout.Simulation");
        Require(layoutRuntimeSource,
            "CreateNativeLayoutProducerTargetCatalog()");
        Require(layoutRuntimeSource, "new U59NativeLayoutProducerIngress(session)");
        Require(layoutRuntimeSource, "new U59NativeLayoutProductionBinding(");
        Require(boundarySource, "InstallPrepared(");
        Require(boundarySource, "U59NativeLayoutProducerIngress");
        Require(boundarySource, "nativeLayoutIngress");
    }

    private static void RequireForbiddenIngressShapes(
        string catalog,
        string bootstrap,
        string callbacks,
        string runtime,
        string boundary)
        => RequireForbiddenIngressShapes(
            catalog, bootstrap, callbacks, runtime, boundary, string.Empty);

    private static void RequireForbiddenIngressShapes(
        string catalog,
        string bootstrap,
        string callbacks,
        string runtime,
        string boundary,
        string layoutRuntime)
    {
        RequireAbsent(catalog, "InternalUpdate");
        RequireAbsent(catalog, "SimAndRenderScheduler.Add");
        RequireAbsent(bootstrap, "InternalUpdate");
        RequireAbsent(bootstrap, "SimAndRenderScheduler.Add");
        RequireAbsent(runtime, "InternalUpdate");
        RequireAbsent(runtime, "SimAndRenderScheduler.Add");
        RequireAbsent(boundary, "InternalUpdate");
        RequireAbsent(boundary, "SimAndRenderScheduler.Add");
        RequireAbsent(layoutRuntime, "SimAndRenderScheduler.Add");

        string[] forbidden =
        {
            "Type.GetType(",
            "Assembly.GetType(",
            "Assembly.Load",
            "Activator.CreateInstance",
            "GetTypes(",
            "GetMethod(",
            "dynamic",
            "NoOp",
            "Noop",
            "Fixture",
            "fallback",
            "Fallback",
            "return null;"
        };
        foreach (string token in forbidden)
        {
            RequireAbsent(bootstrap, token);
            RequireAbsent(callbacks, token);
            RequireAbsent(runtime, token);
            RequireAbsent(boundary, token);
            RequireAbsent(layoutRuntime, token);
        }
    }

    private static string RuntimeOwnerMember(TypeDeclarationSyntax runtime)
    {
        string[] names = runtime.Members
            .OfType<PropertyDeclarationSyntax>()
            .Where(member => member.Type.ToString().EndsWith(
                "U59NativeLayoutProducerIngress", StringComparison.Ordinal))
            .Select(member => member.Identifier.ValueText)
            .Concat(runtime.Members.OfType<FieldDeclarationSyntax>()
                .Where(member => member.Declaration.Type.ToString().EndsWith(
                    "U59NativeLayoutProducerIngress", StringComparison.Ordinal))
                .SelectMany(member => member.Declaration.Variables)
                .Select(variable => variable.Identifier.ValueText))
            .ToArray();
        Equal(1, names.Length,
            "InstalledCallbackRuntime producer ingress owner member count");
        return names[0];
    }

    private static void RequireProducerOwnerClear(string resetSource)
    {
        string[] cleanupTokens =
        {
            "Uninstall", "Teardown", "Dispose", "Reset", "Clear", "Terminate"
        };
        if (!cleanupTokens.Any(token => resetSource.Contains(
                token, StringComparison.Ordinal))
            && !resetSource.Contains("_runtime = null;",
                StringComparison.Ordinal))
            throw new InvalidOperationException(
                "U59 producer ingress owner is not cleared during callback teardown.");
    }

    private static string RequireSingleConstruction(
        CompilationUnitSyntax root,
        string typeName)
    {
        ObjectCreationExpressionSyntax creation = Creation(root, typeName);
        VariableDeclaratorSyntax variable = creation.Ancestors()
            .OfType<VariableDeclaratorSyntax>()
            .FirstOrDefault()
            ?? throw new InvalidOperationException(
                $"U59 production construction of {typeName} must be bound to a named owner.");
        return variable.Identifier.ValueText;
    }

    private static ObjectCreationExpressionSyntax Creation(
        CompilationUnitSyntax root,
        string typeName)
    {
        ObjectCreationExpressionSyntax[] creations = root.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Where(creation => creation.Type.ToString().EndsWith(
                typeName, StringComparison.Ordinal))
            .ToArray();
        Equal(1, creations.Length,
            $"U59 production construction count for {typeName}");
        return creations[0];
    }

    private static void RequireArgumentsContain(
        ObjectCreationExpressionSyntax creation,
        string token,
        string subject)
    {
        if (creation.ArgumentList == null
            || !creation.ArgumentList.Arguments.Any(argument =>
                argument.Expression.ToString().Contains(
                    token, StringComparison.Ordinal)))
            throw new InvalidOperationException(subject + ": " + token);
    }

    private static void RequireNamedArgument(
        InvocationExpressionSyntax invocation,
        string name)
    {
        if (!invocation.ArgumentList.Arguments.Any(argument =>
                argument.NameColon?.Name.Identifier.ValueText == name))
            throw new InvalidOperationException(
                $"U59 native producer Harmony patch must provide {name} callback.");
    }

    private static string StringArgument(
        InvocationExpressionSyntax invocation,
        int index)
    {
        if (invocation.ArgumentList.Arguments.Count <= index
            || invocation.ArgumentList.Arguments[index].Expression
                is not LiteralExpressionSyntax literal
            || literal.Kind() != Microsoft.CodeAnalysis.CSharp.SyntaxKind.StringLiteralExpression)
            throw new InvalidOperationException(
                "U59 native producer target id must be a string literal.");
        return literal.Token.ValueText;
    }

    private static TypeDefinition Type(
        AssemblyDefinition assembly,
        string fullName)
        => AllTypes(assembly.MainModule.Types).SingleOrDefault(type =>
            type.FullName == fullName)
            ?? throw new InvalidOperationException(
                "U59 public ABI type is missing: " + fullName);

    private static MethodDefinition Method(
        TypeDefinition type,
        string name,
        int genericArity)
        => type.Methods.SingleOrDefault(method =>
            method.Name == name &&
            method.GenericParameters.Count == genericArity)
            ?? throw new InvalidOperationException(
                $"U59 public ABI method is missing: {type.FullName}.{name}`{genericArity}");

    private static void RequirePublicU59ProducerAbi()
    {
        string path = Path.Combine(
            FindRepositoryRoot(),
            "PublicisedAssembly",
            "Assembly-CSharp-firstpass_public.dll");
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "U59 public Assembly-CSharp-firstpass evidence is missing: " + path);

        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path);
        TypeDefinition stateUpdater = Type(assembly, "StateMachineUpdater");
        MethodDefinition stateAddBucket = Method(stateUpdater, "AddBucket", 0);
        RequireInstance(stateAddBucket, "StateMachineUpdater.AddBucket");
        RequireVoid(stateAddBucket, "StateMachineUpdater.AddBucket");
        Equal(2, stateAddBucket.Parameters.Count,
            "StateMachineUpdater.AddBucket parameter count");
        RequireTypeSuffix(stateAddBucket.Parameters[0].ParameterType,
            "UpdateRate", "StateMachineUpdater.AddBucket rate");
        RequireTypeSuffix(stateAddBucket.Parameters[1].ParameterType,
            "BaseUpdateBucket", "StateMachineUpdater.AddBucket bucket");

    }

    private static TypeDeclarationSyntax Type(
        CompilationUnitSyntax root,
        string typeName)
        => root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName);

    private static MethodDeclarationSyntax Method(
        CompilationUnitSyntax root,
        string methodName)
        => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName);

    private static MethodDeclarationSyntax Method(
        TypeDeclarationSyntax type,
        string methodName)
        => type.Members.OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName);

    private static void RequireParameterType(
        BaseMethodDeclarationSyntax method,
        string parameterName,
        string expectedType)
    {
        ParameterSyntax parameter = method.ParameterList.Parameters.Single(
            item => item.Identifier.ValueText == parameterName);
        Equal(expectedType, parameter.Type?.ToString(),
            parameterName + " parameter type");
    }

    private static string[] ParameterNames(BaseMethodDeclarationSyntax method)
        => method.ParameterList.Parameters
            .Select(parameter => parameter.Identifier.ValueText)
            .ToArray();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void RequireInstance(MethodDefinition method, string subject)
    {
        if (method.IsStatic)
            throw new InvalidOperationException(subject + " must be instance-bound");
    }

    private static void RequireVoid(MethodDefinition method, string subject)
    {
        if (method.ReturnType.FullName != "System.Void")
            throw new InvalidOperationException(subject + " must return void");
    }

    private static void RequireTypeSuffix(
        TypeReference type,
        string suffix,
        string subject)
    {
        if (!type.FullName.EndsWith(suffix, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"{subject} expected type suffix {suffix}, actual {type.FullName}");
    }

    private static IEnumerable<TypeDefinition> AllTypes(
        IEnumerable<TypeDefinition> roots)
    {
        foreach (TypeDefinition type in roots)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes))
                yield return nested;
        }
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "U59 producer source is missing: " + path);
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
                "U59 native producer contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "U59 native producer contract forbids: " + token);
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
                    "U59 native producer contract is missing or out of order: "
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
        while ((offset = source.IndexOf(token, offset,
                   StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += token.Length;
        }
        Equal(expected, count, token + " occurrence count");
    }

    private static void Equal(int expected, int actual, string subject)
    {
        if (expected != actual)
            throw new InvalidOperationException(
                $"{subject} expected {expected}, actual {actual}");
    }

    private static void Equal<T>(T expected, T actual, string subject)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(
                $"{subject} expected {expected}, actual {actual}");
    }

    private static void EqualSequence<T>(
        IEnumerable<T> expected,
        IEnumerable<T> actual)
    {
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException(
                "U59 native producer contract sequence mismatch: expected ["
                + string.Join(", ", expected)
                + "], actual ["
                + string.Join(", ", actual)
                + "]");
    }
}
