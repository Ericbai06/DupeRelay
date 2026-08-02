using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class U59NativeLayoutProducerContractTests
{
    internal static int RunCli()
    {
        try
        {
            U59NativeLayoutProducerAndSessionContractsAreOperational();
            Console.WriteLine("PASS U59 native layout producer/session contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL U59 native layout producer/session contract: " + error);
            return 1;
        }
    }

    internal static void U59NativeLayoutProducerAndSessionContractsAreOperational()
    {
        ProducerIngressIsOneExactBucketObservation();
        BucketRegistrationCarriesOnlyExactLayoutFacts();
        ProductionSessionOwnsCollectionAndSealIdentity();
        ProductionBindingOwnsExactLayoutIdentity();
        LayoutPortRejectsStaleEpochAndScopeReuse();
    }

    internal static void U59NativeLayoutProducerAndSessionContractsAreFailClosed()
        => U59NativeLayoutProducerAndSessionContractsAreOperational();

    private static void ProducerIngressIsOneExactBucketObservation()
    {
        string source = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProducerIngress.cs");
        TypeDeclarationSyntax contract = Type(
            source, "IU59NativeLayoutProducerIngress");
        MethodDeclarationSyntax[] contractMethods = contract.Members
            .OfType<MethodDeclarationSyntax>()
            .ToArray();
        Equal(2, contractMethods.Length,
            "native layout ingress interface method count");
        MethodDeclarationSyntax contractMethod = contractMethods.Single(method =>
            method.Identifier.ValueText == "ObserveBucketRegistration");
        MethodDeclarationSyntax abortMethod = contractMethods.Single(method =>
            method.Identifier.ValueText == "AbortBucketRegistration");
        RequireParameterType(contractMethod, "target", "MethodInfo");
        RequireParameterType(contractMethod, "updater", "StateMachineUpdater");
        RequireParameterType(contractMethod, "rate", "UpdateRate");
        RequireParameterType(contractMethod, "bucket",
            "StateMachineUpdater.BaseUpdateBucket");
        RequireParameterType(abortMethod, "target", "MethodInfo");
        RequireParameterType(abortMethod, "updater", "StateMachineUpdater");
        RequireParameterType(abortMethod, "rate", "UpdateRate");
        RequireParameterType(abortMethod, "bucket",
            "StateMachineUpdater.BaseUpdateBucket");
        RequireParameterType(abortMethod, "failure", "Exception");
        EqualSequence(
            new[]
            {
                "target",
                "updater",
                "rate",
                "bucket"
            },
            ParameterNames(contractMethod));
        EqualSequence(
            new[]
            {
                "target",
                "updater",
                "rate",
                "bucket",
                "failure"
            },
            ParameterNames(abortMethod));

        TypeDeclarationSyntax ingress = Type(
            source, "U59NativeLayoutProducerIngress");
        Require(ingress.BaseList?.ToFullString() ?? string.Empty,
            "IU59NativeLayoutProducerIngress");
        ConstructorDeclarationSyntax constructor = ConstructorNode(
            ingress, "U59NativeLayoutProducerIngress");
        RequireParameterType(constructor, "session",
            "U59NativeLayoutProductionSession");
        Require(ingress.ToFullString(),
            "public U59NativeLayoutProductionSession Session");
        RequireAbsent(ingress.ToFullString(), "ObserveOrdinaryScheduler");
        RequireAbsent(ingress.ToFullString(), "ObserveBatchScheduler");
        RequireAbsent(ingress.ToFullString(), "ObserveStateMachine");
        RequireAbsent(ingress.ToFullString(), "U59NativeLayoutProducerFamily");

        MethodDeclarationSyntax observation = ingress.Members
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText
                == "ObserveBucketRegistration");
        RequireInvocation(observation, "TryCapture");
        RequireInvocation(observation, "RequireActiveGeneration");
        RequireInvocation(observation, "RequireRegisteredTarget");
        RequireInvocationAny(observation,
            "CreateBucketContext", "CreateBucketRegistration");
        RequireInvocationOrder(observation,
            "TryCapture",
            "RequireActiveGeneration",
            "RequireRegisteredTarget");
        RequireInvocation(observation, "RecordBucketRegistration");
        RequireInvocation(observation, "MarkRecoveryRequired");
        MethodDeclarationSyntax abort = ingress.Members
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText
                == "AbortBucketRegistration");
        RequireInvocation(abort, "MarkRecoveryRequired");
        RequireOrdered(abort.ToFullString(),
            "MarkRecoveryRequired",
            "failure ?? throw");

        RequireDirectValidationAndRecord();
    }

    private static void RequireDirectValidationAndRecord()
    {
        string guardsSource = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutSinkGuards.cs");
        string sessionSource = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProductionSession.cs");
        TypeDeclarationSyntax guards = Type(guardsSource, "U59NativeLayoutSinkGuards");
        string validate = Method(guards, "Validate");
        RequireInvocationOrder(validate,
            "RequireRegisteredTarget",
            "U59NativeLayoutRegistration");
        RequireAbsent(validate, "U59NativeLayoutSinkPermit");
        RequireAbsent(validate, "U59NativeLayoutSinkStage");

        TypeDeclarationSyntax transaction = Type(
            guardsSource, "U59NativeLayoutProducerTransaction");
        string record = Method(transaction, "Record");
        RequireOrdered(record,
            "_guards.Validate(",
            "_stableKeys.Add(",
            "_registrations.Add(",
            "U59NativeLayoutRegistration.Decode(");
        RequireAbsent(record, "U59NativeLayoutSinkPermit");
        RequireAbsent(record, "U59NativeLayoutSinkStage");

        TypeDeclarationSyntax session = Type(
            sessionSource, "U59NativeLayoutProductionSession");
        string sessionRecord = Method(session, "RecordBucketRegistration");
        RequireInvocation(sessionRecord, "Record");
        RequireAbsent(sessionSource, "EnterStateMachineSink");
        RequireAbsent(sessionSource, "EnterBucketGroupSink");
        RequireAbsent(sessionSource, "U59NativeLayoutSinkStage");
        RequireAbsent(sessionSource, "U59NativeLayoutSinkPermit");
    }

    private static void BucketRegistrationCarriesOnlyExactLayoutFacts()
    {
        string contextSource = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProducerContext.cs");
        string manifestSource = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutManifest.cs");
        string sinkSource = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutSinkGuards.cs");
        string combined = contextSource + "\n" + manifestSource + "\n" + sinkSource;
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(manifestSource)
            .GetCompilationUnitRoot();
        TypeDeclarationSyntax registration = root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText is
                "U59NativeLayoutRegistration" or
                "NativeBucketLayoutRegistration");
        string text = registration.ToFullString();
        Require(text, "BucketType");
        RequireAny(text, "BucketName", "Name");
        Require(text, "Rate");
        Require(text, "GroupIndex");
        Require(text, "Frame");
        Require(text, "FrameLocalSlot");
        Require(text, "ObservationKind");
        Require(text, "U59NativeLayoutObservationKind.BucketRegistration");
        RequireAbsent(text, "OrdinaryScheduler");
        RequireAbsent(text, "BatchScheduler");
        foreach (string forbidden in new[]
        {
            "ProducerSlot",
            "UpdateTableIndex",
            "ActionOrdinal",
            "BucketCount",
            "ProducerFamily",
            "BaseStateLongName",
            "BucketKey"
        })
            RequireAbsent(combined, forbidden);
    }

    private static void ProductionSessionOwnsCollectionAndSealIdentity()
    {
        string source = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProductionSession.cs");
        TypeDeclarationSyntax session = Type(
            source, "U59NativeLayoutProductionSession");
        ConstructorDeclarationSyntax constructor = ConstructorNode(
            session, "U59NativeLayoutProductionSession");
        RequireParameterType(constructor, "targets",
            "U59NativeLayoutProducerTargetCatalog");
        RequireParameterType(constructor, "guards",
            "U59NativeLayoutSinkGuards");
        RequireParameterType(constructor, "layout", "U59NativeLayoutPort");
        RequireParameterType(constructor, "assemblyFingerprint", "string");
        RequireOrdered(constructor.ToFullString(),
            "targets ?? throw",
            "guards ?? throw",
            "layout ?? throw",
            "string.IsNullOrWhiteSpace(assemblyFingerprint)");

        Require(session.ToFullString(), "Detached");
        Require(session.ToFullString(), "FreshCollecting");
        Require(session.ToFullString(), "FreshSealed");
        Require(session.ToFullString(), "Terminal");

        string fresh = Method(session, "BeginFreshCollection");
        RequireInvocationOrder(fresh,
            "RequireState",
            "RequireProducerTargets",
            "U59NativeLayoutProducerTransaction",
            "BindFreshTransaction");
        RequireOrdered(fresh,
            "_transaction = transaction",
            "_state = U59NativeLayoutProductionSessionState.FreshCollecting");

        string sealFresh = Method(session, "SealFresh");
        RequireInvocationOrder(sealFresh,
            "RequirePositiveGeneration",
            "RequireState",
            "SealFresh",
            "RequireManifestIdentity");
        RequireOrdered(sealFresh,
            "_manifest = manifest",
            "_generation = generation",
            "_state = U59NativeLayoutProductionSessionState.FreshSealed");

        string terminate = Method(session, "Terminate");
        RequireInvocationOrder(terminate,
            "RequirePositiveGeneration",
            "RequireActiveGeneration");
        RequireOrdered(terminate,
            "_state = U59NativeLayoutProductionSessionState.Terminating",
            "_transaction = null",
            "_transitionScope = null",
            "_state = U59NativeLayoutProductionSessionState.Detached");
        RequireAbsent(session.ToFullString(), "new U59NativeLayoutPort");
        RequireAbsent(session.ToFullString(), "P13WirePayload");
        RequireAbsent(session.ToFullString(), "CanonicalAuthorityEnvelope");
    }

    private static void ProductionBindingOwnsExactLayoutIdentity()
    {
        string source = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProductionSession.cs");
        TypeDeclarationSyntax binding = Type(
            source, "U59NativeLayoutProductionBinding");
        ConstructorDeclarationSyntax constructor = ConstructorNode(
            binding, "U59NativeLayoutProductionBinding");
        RequireParameterType(constructor, "session",
            "U59NativeLayoutProductionSession");
        RequireParameterType(constructor, "simulation",
            "U59CanonicalSimulationStatePort");
        RequireParameterType(constructor, "cursorProvider",
            "Func<U59NativeLayoutCursorState>");
        RequireOrdered(constructor.ToFullString(),
            "session ?? throw",
            "simulation ?? throw",
            "_cursorProvider = cursorProvider",
            "ReferenceEquals(_simulation.LayoutState, _session.Layout)");

        string fresh = Method(binding, "BindFreshCollection");
        RequireOrdered(fresh,
            "_freshBound",
            "_session.BeginFreshCollection(_cursorProvider)",
            "_freshBound = true");
        string successor = Method(binding, "BindSuccessor");
        RequireInvocation(successor, "Add");
        RequireInvocation(successor, "BeginSuccessor");
        RequireOrdered(successor,
            "_successorEpochs.Add(transition.SuccessorLayoutEpoch)",
            "_session.BeginSuccessor(transition, _cursorProvider)");
        RequireInvocation(Method(binding, "Terminate"), "Terminate");
    }

    private static void LayoutPortRejectsStaleEpochAndScopeReuse()
    {
        string source = Source(
            "Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutTransition.cs");
        TypeDeclarationSyntax transition = Type(
            source, "U59NativeLayoutTransition");
        string constructor = Constructor(
            transition, "U59NativeLayoutTransition");
        RequireOrdered(constructor,
            "canonicalGeneration.Value <= 0",
            "priorLayoutEpoch <= 0",
            "successorLayoutEpoch != priorLayoutEpoch + 1",
            "globalCutSequence <= 0",
            "PriorManifestDigest");

        TypeDeclarationSyntax port = Type(source, "U59NativeLayoutPort");
        string begin = Method(port, "BeginSuccessor");
        string seal = Method(port, "SealSuccessor");
        string scope = Method(port, "RequireActiveScope");
        RequireOrdered(begin,
            "current.CanonicalGeneration != transition.CanonicalGeneration",
            "current.LayoutEpoch != transition.PriorLayoutEpoch",
            "!current.Digest.Equals(transition.PriorManifestDigest)",
            "_transitionScope != null",
            "_transitionScope = new U59NativeLayoutTransitionScope");
        RequireInvocationOrder(seal,
            "RequireActiveScope",
            "Seal");
        RequireOrdered(seal,
            "_transitionScope = null",
            "scope.Consumed = true");
        RequireOrdered(scope,
            "!ReferenceEquals(_transitionScope, scope)",
            "scope.Consumed");
    }

    private static TypeDeclarationSyntax Type(string source, string typeName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName);

    private static string Method(TypeDeclarationSyntax type, string methodName)
        => type.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Constructor(
        TypeDeclarationSyntax type,
        string typeName)
        => ConstructorNode(type, typeName).ToFullString();

    private static ConstructorDeclarationSyntax ConstructorNode(
        TypeDeclarationSyntax type,
        string typeName)
        => type.Members.OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName);

    private static void RequireParameterType(
        BaseMethodDeclarationSyntax method,
        string parameterName,
        string expectedType)
    {
        ParameterSyntax parameter = method.ParameterList.Parameters.Single(
            item => item.Identifier.ValueText == parameterName);
        Equal(expectedType, parameter.Type?.ToString());
    }

    private static string[] ParameterNames(BaseMethodDeclarationSyntax method)
        => method.ParameterList.Parameters
            .Select(parameter => parameter.Identifier.ValueText)
            .ToArray();

    private static void RequireInvocation(SyntaxNode source, string methodName)
    {
        if (!Invocations(source).Contains(methodName, StringComparer.Ordinal))
            throw new InvalidOperationException(
                "U59 native layout producer contract is missing invocation: "
                + methodName);
    }

    private static void RequireInvocation(string source, string methodName)
        => RequireInvocation(ParseMethodSource(source), methodName);

    private static void RequireInvocationAny(
        SyntaxNode source,
        params string[] methodNames)
    {
        if (!methodNames.Any(methodName => Invocations(source).Contains(
                methodName, StringComparer.Ordinal)))
            throw new InvalidOperationException(
                "U59 native layout producer contract is missing invocation alternatives: "
                + string.Join(", ", methodNames));
    }

    private static void RequireInvocationOrder(
        SyntaxNode source,
        params string[] methodNames)
    {
        string[] actual = Invocations(source).ToArray();
        int previous = -1;
        foreach (string methodName in methodNames)
        {
            int current = Array.IndexOf(actual, methodName, previous + 1);
            if (current < 0)
                throw new InvalidOperationException(
                    "U59 native layout producer invocation is missing or out of order: "
                    + methodName);
            previous = current;
        }
    }

    private static void RequireInvocationOrder(
        string source,
        params string[] methodNames)
        => RequireInvocationOrder(ParseMethodSource(source), methodNames);

    private static SyntaxNode ParseMethodSource(string source)
        => CSharpSyntaxTree.ParseText(
            "class ContractProbe { " + source + " }")
            .GetCompilationUnitRoot();

    private static IEnumerable<string> Invocations(SyntaxNode source)
        => source.DescendantNodes()
            .Where(node => node is InvocationExpressionSyntax
                || node is ObjectCreationExpressionSyntax)
            .Select(node => node switch
            {
                InvocationExpressionSyntax invocation => invocation.Expression switch
                {
                    MemberAccessExpressionSyntax member =>
                        member.Name.Identifier.ValueText,
                    IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
                    _ => string.Empty
                },
                ObjectCreationExpressionSyntax creation => creation.Type.ToString(),
                _ => string.Empty
            });

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "U59 native layout producer source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together.csproj")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "U59 native layout producer contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "U59 native layout producer contract forbids: " + token);
    }

    private static void RequireAny(string source, params string[] tokens)
    {
        if (!tokens.Any(token => source.Contains(token, StringComparison.Ordinal)))
            throw new InvalidOperationException(
                "U59 native layout producer contract is missing all alternatives: "
                + string.Join(", ", tokens));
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
                    "U59 native layout producer contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }

    private static void Equal<T>(
        T expected,
        T actual,
        string subject = "native layout producer contract value")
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
                "U59 native layout producer contract sequence mismatch: expected ["
                + string.Join(", ", expected)
                + "], actual ["
                + string.Join(", ", actual)
                + "]");
    }
}
