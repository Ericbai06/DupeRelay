using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Xml.Linq;
namespace ONI_Together.HeadlessTests;
internal static class NativeBuildingLifecycleIngressContractTests
{
    private const string QueueTarget = "building.queue-deconstruction";
    private const string CancelDeconstructionTarget =
        "building.cancel-deconstruction";
    private const string CancelConstructionTarget =
        "building.cancel-construction";
    internal static int RunCli()
    {
        try
        {
            NativeBuildingLifecycleIngressIsFailClosed();
            Console.WriteLine("PASS Native building lifecycle ingress contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Native building lifecycle ingress contract: " + error);
            return 1;
        }
    }
    internal static void NativeBuildingLifecycleIngressIsFailClosed()
    {
        string targetCatalog = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Tools.cs");
        string productionIngress = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionIngressCatalog.cs");
        string bindings = Source(
            "Multiplayer/GameBridge/Tools/ToolHarmonyIngressBindings.cs");
        string bootstrap = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs");
        string proposalIngress = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeToolProposalIngress.cs");
        string commandPorts = Source(
            "Multiplayer/GameBridge/Native/NativeToolCommandPorts.cs");
        string boundary = RootFile("ONI_Together/ProductionSourceBoundary.props");
        RoslynProposalPrefixContract(proposalIngress);
        RoslynBootstrapToolPatchContract(bootstrap);
        RoslynBuildingLifecyclePermitContract(commandPorts);
        ExactTargetCatalogIsClosed(targetCatalog);
        ProductionRoutesBindTypedLifecycleOutputs(productionIngress);
        BindingsRouteEveryLifecycleAction(bindings);
        BootstrapPatchesOnlyExactTargets(bootstrap);
        ProposalIngressUsesTheTypedBinding(proposalIngress);
        CommandExecutionUsesTheMatchingNativeSeam(commandPorts);
        ProductionSourceExcludesRetiredPatches(boundary);
    }
    private static void RoslynProposalPrefixContract(string source)
    {
        TypeDeclarationSyntax ingress = Type(source, "NativeToolProposalIngress");
        MethodDeclarationSyntax[] prefixes = ingress.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText.EndsWith(
                "Prefix", StringComparison.Ordinal))
            .ToArray();
        (string Name, string ReturnType, (string Name, string Type)[] Parameters)[] expected =
        [
            ("QueueDeconstructionPrefix", "bool",
                [("__instance", "Deconstructable"), ("userTriggered", "bool")]),
            ("CancelDeconstructionPrefix", "bool",
                [("__instance", "Deconstructable")]),
            ("CancelConstructionPrefix", "bool",
                [("__instance", "Constructable"), ("__0", "object")])
        ];
        foreach ((string name, string returnType, (string name, string type)[] parameters)
            in expected)
        {
            MethodDeclarationSyntax method = prefixes.SingleOrDefault(item =>
                item.Identifier.ValueText == name)
                ?? throw Failure("missing exact Native proposal Prefix: " + name);
            Equal(returnType, method.ReturnType.ToString(), name + "return type");
            Equal(parameters.Length, method.ParameterList.Parameters.Count,
                name + "parameter count");
            for (int index = 0; index < parameters.Length; index++)
            {
                ParameterSyntax parameter = method.ParameterList.Parameters[index];
                Equal(parameters[index].name, parameter.Identifier.ValueText,
                    name + "parameter " + index + "name");
                Equal(parameters[index].type, parameter.Type?.ToString()
                    ?? throw Failure(name + "parameter type is missing"),
                    name + "parameter " + index + "type");
            }
            Require(method.Modifiers.Any(modifier => modifier.IsKind(
                    SyntaxKind.StaticKeyword)),
                name + "must remain a static Harmony Prefix");
            RequireInvocation(method, "ShouldRunOriginal", name);
            if (name == "CancelConstructionPrefix")
                Require(method.ToFullString().Contains("_ = __0;", StringComparison.Ordinal),
                    "CancelConstructionPrefix must retain the positional Native argument binding");
        }

        FieldDeclarationSyntax codecField = ingress.Members
            .OfType<FieldDeclarationSyntax>()
            .SingleOrDefault(field => field.Declaration.Variables.Any(variable =>
                variable.Identifier.ValueText == "Codec"))
            ?? throw Failure("typed building lifecycle codec field is missing");
        Equal("BuildingLifecycleProposalCodec",
            codecField.Declaration.Type.ToString(), "proposal codec field type");
        Require(codecField.Modifiers.Any(modifier => modifier.IsKind(
                SyntaxKind.StaticKeyword))
            && codecField.Modifiers.Any(modifier => modifier.IsKind(
                SyntaxKind.ReadOnlyKeyword)),
            "proposal codec must be static readonly");
        VariableDeclaratorSyntax codec = codecField.Declaration.Variables.Single();
        Require(codec.Initializer?.Value is ImplicitObjectCreationExpressionSyntax
                || codec.Initializer?.Value is ObjectCreationExpressionSyntax creation
                    && creation.Type.ToString() == "BuildingLifecycleProposalCodec",
            "proposal codec must be constructed as the typed codec");
        MethodDeclarationSyntax capture = Method(ingress, "Capture");
        Equal("NativeProposal", capture.ReturnType.ToString(), "Capture return type");
        EqualSequence(["action", "gameObject"], ParameterNames(capture),
            "Capture parameters");
        RequireInvocation(capture, "NativeWorldProposalTargetCapture.TryCapture",
            "Capture typed target");
        RequireInvocation(capture, "Codec.Encode", "Capture typed codec");
        RequireInvocation(capture, "NextCausalKey", "Capture causal key");
        RequireObjectCreation(capture, "BuildingLifecycleProposal",
            "Capture typed proposal");
        RequireObjectCreation(capture, "NativeProposal", "Capture native proposal");
        Require(capture.ToFullString().Contains(
                "out SyncTargetId target", StringComparison.Ordinal),
            "Capture must use the typed SyncTargetId out capture");
        RequireOrdered(capture.ToFullString(),
            "CommandScope.Building",
            "out SyncTargetId target",
            "new BuildingLifecycleProposal(target, action)",
            "Codec.Encode(proposal)");

        MethodDeclarationSyntax shouldRun = Method(ingress, "ShouldRunOriginal");
        EqualSequence(["action", "gameObject"], ParameterNames(shouldRun),
            "ShouldRunOriginal parameters");
        Equal("bool", shouldRun.ReturnType.ToString(), "ShouldRunOriginal return type");
        InvocationExpressionSyntax buildingBinding = Invocation(shouldRun,
            "bindings.BuildingLifecycle", "typed lifecycle ingress binding");
        Equal("action", buildingBinding.ArgumentList.Arguments.Single()
            .Expression.ToString(), "typed lifecycle ingress action");
        InvocationExpressionSyntax enter = Invocation(shouldRun,
            "bridge.Enter", "typed Harmony bridge entry");
        Equal("ingress", enter.ArgumentList.Arguments[0].Expression.ToString(),
            "bridge ingress argument");
        InvocationExpressionSyntax captureCall = enter.ArgumentList.Arguments[1]
            .DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
            .SingleOrDefault(invocation => invocation.Expression.ToString() == "Capture")
            ?? throw Failure("bridge.Enter must capture through Capture");
        EqualSequence(["action", "gameObject"], captureCall.ArgumentList.Arguments
            .Select(argument => argument.Expression.ToString()),
            "bridge Capture arguments");
        Require(enter.ArgumentList.Arguments[1].DescendantNodes()
                .Any(node => node is SimpleLambdaExpressionSyntax
                    || node is ParenthesizedLambdaExpressionSyntax),
            "bridge.Enter must receive a typed capture lambda");
    }
    private static void RoslynBootstrapToolPatchContract(string source)
    {
        TypeDeclarationSyntax bootstrap = Type(source, "NativeHarmonyBootstrap");
        MethodDeclarationSyntax patcher = Method(bootstrap, "PatchToolProposalIngress");
        InvocationExpressionSyntax[] patches = patcher.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => invocation.Expression.ToString() == "PatchPrefix")
            .ToArray();
        (string Target, string Prefix)[] expected =
        [
            (QueueTarget, "QueueDeconstructionPrefix"),
            (CancelDeconstructionTarget, "CancelDeconstructionPrefix"),
            (CancelConstructionTarget, "CancelConstructionPrefix")
        ];
        foreach ((string target, string prefix) in expected)
        {
            InvocationExpressionSyntax[] matches = patches
                .Where(invocation => invocation.ArgumentList.Arguments.Count > 1
                    && invocation.ArgumentList.Arguments[1].Expression.ToString()
                        == $"catalog.Get(\"{target}\")")
                .ToArray();
            Equal(1, matches.Length, target + " PatchPrefix count");
            SeparatedSyntaxList<ArgumentSyntax> arguments = matches.Single()
                .ArgumentList.Arguments;
            Equal(4, arguments.Count,
                target + "PatchPrefix argument count");
            Equal("harmony", arguments[0].Expression.ToString(),
                target + "Harmony argument");
            Equal($"catalog.Get(\"{target}\")",
                arguments[1].Expression.ToString(),
                target + "exact catalog target");
            Equal($"nameof(NativeToolProposalIngress.{prefix})",
                arguments[2].Expression.ToString(),
                target + "exact Prefix name");
            Equal("typeof(NativeToolProposalIngress)", arguments[3].Expression.ToString(),
                target + "exact Prefix owner");
        }
    }
    private static void RoslynBuildingLifecyclePermitContract(string source)
    {
        TypeDeclarationSyntax ports = Type(source, "NativeToolCommandPorts");
        MethodDeclarationSyntax apply = ports.Members
            .OfType<MethodDeclarationSyntax>()
            .SingleOrDefault(method => method.Identifier.ValueText == "Apply"
                && method.ParameterList.Parameters.Any(parameter =>
                    parameter.Type?.ToString() == "BuildingLifecycleCommit"))
            ?? throw Failure("building lifecycle command port Apply is missing");
        SwitchStatementSyntax dispatch = apply.DescendantNodes()
            .OfType<SwitchStatementSyntax>().SingleOrDefault()
            ?? throw Failure("building lifecycle command port switch is missing");
        (string Action, string NativeCall)[] expected =
        [
            ("QueueDeconstruction", "QueueDeconstruction"),
            ("CancelDeconstruction", "CancelDeconstruction"),
            ("CancelConstruction", "Trigger")
        ];
        foreach ((string action, string nativeCall) in expected)
        {
            SwitchSectionSyntax section = dispatch.Sections.SingleOrDefault(candidate =>
                candidate.Labels.OfType<CaseSwitchLabelSyntax>().Any(label =>
                    label.Value.ToString() == "BuildingLifecycleAction." + action))
                ?? throw Failure("missing lifecycle switch case: " + action);
            UsingStatementSyntax permit = section.DescendantNodes()
                .OfType<UsingStatementSyntax>().SingleOrDefault()
                ?? throw Failure(action + "must execute through a permit using statement");
            InvocationExpressionSyntax permitCall = permit.Expression?
                .DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                .SingleOrDefault(invocation => invocation.Expression.ToString()
                    == "_permits.PermitExecution")
                ?? throw Failure(action + "permit call is missing");
            Equal(1, permitCall.ArgumentList.Arguments.Count,
                action + "permit argument count");
            Equal("_ingress.BuildingLifecycle(commit.Action)",
                permitCall.ArgumentList.Arguments[0].Expression
                    .WithoutTrivia().ToString(),
                action + "permit expression");
            Require(permit.Statement.DescendantNodesAndSelf()
                    .OfType<InvocationExpressionSyntax>()
                    .Any(invocation => invocation.Expression.ToString()
                        .EndsWith("." + nativeCall, StringComparison.Ordinal)),
                action + "native call must be inside its permit");
        }
    }
    private static void ExactTargetCatalogIsClosed(string source)
    {
        RequireOrdered(source,
            "Register(\"building.queue-deconstruction\", Signature<Deconstructable>(",
            "nameof(Deconstructable.QueueDeconstruction), typeof(void), false,",
            "typeof(bool)).WithParameterNames(\"userTriggered\"));",
            "Register(\"building.cancel-deconstruction\", Signature<Deconstructable>(",
            "nameof(Deconstructable.CancelDeconstruction), typeof(void), false));",
            "Register(\"building.cancel-construction\", Signature<Constructable>(",
            "\"OnCancel\", typeof(void), false, typeof(object))\n                .WithParameterNames(\"_\"));" );

        foreach (string target in new[]
        {
            QueueTarget, CancelDeconstructionTarget, CancelConstructionTarget
        })
        {
            Equal(1, Count(source, $"Register(\"{target}\""),
                $"target catalog registration count for {target}");
            Equal(0, Count(source, $"RegisterNative(\"{target}\""),
                $"native registration leaked for {target}");
        }
    }
    private static void ProductionRoutesBindTypedLifecycleOutputs(string source)
    {
        RequireOrdered(source,
            "ToolRoute(\"building.queue-deconstruction\",",
            "NativeToolRegistrationIds.BuildingLifecycleProposal,",
            "NativeToolRegistrationIds.BuildingQueueDeconstructionCommit),",
            "ToolRoute(\"building.cancel-deconstruction\",",
            "NativeToolRegistrationIds.BuildingLifecycleProposal,",
            "NativeToolRegistrationIds.BuildingCancelDeconstructionCommit),",
            "ToolRoute(\"building.cancel-construction\",",
            "NativeToolRegistrationIds.BuildingLifecycleProposal,",
            "NativeToolRegistrationIds.BuildingCancelConstructionCommit)," );

        foreach (string target in new[]
        {
            QueueTarget, CancelDeconstructionTarget, CancelConstructionTarget
        })
            Equal(1, Count(source, $"ToolRoute(\"{target}\""),
                $"production route count for {target}");
    }
    private static void BindingsRouteEveryLifecycleAction(string source)
    {
        RequireOrdered(source,
            "BuildingLifecycleAction.QueueDeconstruction =>",
            "Require(\"building.queue-deconstruction\")",
            "BuildingLifecycleAction.CancelDeconstruction =>",
            "Require(\"building.cancel-deconstruction\")",
            "BuildingLifecycleAction.CancelConstruction => CancelConstruction");
        Require(source,
            "public HarmonyIngressBinding CancelConstruction\n            => Require(\"building.cancel-construction\");");
        Require(source,
            "_ = BuildingLifecycle(BuildingLifecycleAction.QueueDeconstruction);");
        Require(source,
            "_ = BuildingLifecycle(BuildingLifecycleAction.CancelDeconstruction);");
        Require(source, "if (_bindings.Count != 20)");
    }
    private static void BootstrapPatchesOnlyExactTargets(string source)
    {
        RequireOrdered(source,
            "private static void PatchToolProposalIngress(",
            "catalog.Get(\"building.queue-deconstruction\")",
            "nameof(NativeToolProposalIngress.QueueDeconstructionPrefix)",
            "catalog.Get(\"building.cancel-deconstruction\")",
            "nameof(NativeToolProposalIngress.CancelDeconstructionPrefix)",
            "catalog.Get(\"building.cancel-construction\")",
            "nameof(NativeToolProposalIngress.CancelConstructionPrefix)");
        foreach (string target in new[]
        {
            QueueTarget, CancelDeconstructionTarget, CancelConstructionTarget
        })
            Equal(1, Count(source, $"catalog.Get(\"{target}\")"),
                $"bootstrap patch lookup count for {target}");
        RequireAbsent(source, "Type.GetType(");
        RequireAbsent(source, "Activator.CreateInstance");
    }
    private static void ProposalIngressUsesTheTypedBinding(string source)
    {
        RequireOrdered(source,
            "private static bool ShouldRunOriginal(",
            "ToolHarmonyIngressBindings bindings",
            "HarmonyIngressBinding ingress = bindings.BuildingLifecycle(action);",
            "bridge.Enter(ingress, () => Capture(action, gameObject))");
        RequireOrdered(source,
            "QueueDeconstructionPrefix(",
            "if (!userTriggered)",
            "BuildingLifecycleAction.QueueDeconstruction");
        Require(source, "BuildingLifecycleAction.CancelDeconstruction");
        Require(source, "BuildingLifecycleAction.CancelConstruction");
        RequireAbsent(source, "ToolProposalSubmission");
        RequireAbsent(source, "MultiplayerSession");
    }
    private static void CommandExecutionUsesTheMatchingNativeSeam(string source)
    {
        RequireOrdered(source,
            "case BuildingLifecycleAction.QueueDeconstruction:",
            "_ingress.BuildingLifecycle(commit.Action)",
            "deconstructable.QueueDeconstruction(true);",
            "case BuildingLifecycleAction.CancelDeconstruction:",
            "_ingress.BuildingLifecycle(commit.Action)",
            "deconstructable.CancelDeconstruction();",
            "case BuildingLifecycleAction.CancelConstruction:",
            "gameObject.Trigger(2127324410);");
        Require(source, "private readonly ToolHarmonyIngressBindings _ingress;");
        Require(source, "private readonly IHarmonyExecutionPermitIssuer _permits;");
        RequireAbsent(source, "ToolProposalSubmission");
        RequireAbsent(source, "MultiplayerSession");
    }
    private static void ProductionSourceExcludesRetiredPatches(string source)
    {
        XDocument boundary = XDocument.Parse(source);
        XElement ownershipGroup = boundary.Descendants("ItemGroup")
            .SingleOrDefault(group => group.Attribute("Label")?.Value
                == "session production source ownership")
            ?? throw Failure("session production source ownership item group is missing");
        EqualSequence(
            [
                "Configuration.cs",
                "Diagnostics/**/*.cs",
                "Multiplayer/**/*.cs",
                "MultiplayerMod.cs",
                "STRINGS.cs",
                "STRINGS.MultiplayerScreen.cs"
            ],
            ownershipGroup.Elements("Compile")
                .Select(compile => compile.Attribute("Include")?.Value
                    ?? throw Failure("compile item has no Include")),
            "session production source ownership");
        XElement steamGroup = boundary.Descendants("ItemGroup")
            .SingleOrDefault(group => group.Attribute("Label")?.Value
                == "Steam production source ownership")
            ?? throw Failure("Steam production source ownership item group is missing");
        string[] steamIncludes =
        [
            "Networking/Transport/Steamworks/SteamLobby*.cs",
            "Networking/Transport/Steamworks/SteamRichPresence.cs",
            "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle*.cs",
            "Networking/LobbyListEntry.cs",
            "Misc/PasswordHelper.cs"
        ];
        EqualSequence(
            steamIncludes,
            steamGroup.Elements("Compile")
                .Select(compile => compile.Attribute("Include")?.Value
                    ?? throw Failure("Steam compile item has no Include")),
            "Steam production source ownership");
        XElement debugGroup = boundary.Descendants("ItemGroup")
            .SingleOrDefault(group => group.Attribute("Condition")?.Value
                == "'$(Configuration)' == 'Debug'")
            ?? throw Failure("Debug-only source ownership item group is missing");
        Require(debugGroup.Elements("Compile").Any(compile =>
                compile.Attribute("Include")?.Value == "DebugTools/DebugConsole.cs"),
            "Debug-only source ownership must remain separate from  sources");

        Require(source, "<EnableDefaultCompileItems>false</EnableDefaultCompileItems>");
        Require(source, "<Compile Include=\"Multiplayer/**/*.cs\" />");
        Require(source, "StartsWith('Patches/')");
        Require(source, "Retired or test source re-entered the  production graph");
        string[] compileIncludes = boundary.Descendants("Compile")
            .Select(compile => compile.Attribute("Include")?.Value
                ?? throw Failure("compile item has no Include"))
            .ToArray();
        string[] unownedNetworkingIncludes = compileIncludes
            .Where(include => include.StartsWith("Networking/", StringComparison.Ordinal)
                && !steamIncludes.Contains(include, StringComparer.Ordinal))
            .ToArray();
        Require(unownedNetworkingIncludes.Length == 0,
            "unowned Networking source entered the production graph: "
                + string.Join(", ", unownedNetworkingIncludes));
        RequireAbsent(source, "<Compile Include=\"Patches/");
        RequireAbsent(source, "<Compile Include=\"Scripts/");
        RequireAbsent(source, "<Compile Include=\"Tests/");
    }
    private static string Source(string relativePath)
        => RootFile(Path.Combine("ONI_Together", relativePath));
    private static string RootFile(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "Native building lifecycle contract source is missing: " + path);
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
            if (Directory.Exists(Path.Combine(current.FullName, "ONI_Together")) &&
                Directory.Exists(Path.Combine(current.FullName, "Shared")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }
    private static int Count(string source, string token)
    {
        int count = 0;
        int offset = 0;
        while ((offset = source.IndexOf(token, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += token.Length;
        }
        return count;
    }
    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "Native building lifecycle contract is missing or out of order: " + token);
            previous = current;
        }
    }
    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Native building lifecycle contract is missing: " + token);
    }
    private static void Require(bool condition, string subject)
    {
        if (!condition)
            throw Failure(subject);
    }
    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Native building lifecycle contract contains forbidden token: " + token);
    }
    private static void Equal<T>(T expected, T actual, string subject)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(
                $"{subject}: expected {expected}, actual {actual}");
    }
    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
    private static TypeDeclarationSyntax Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .SingleOrDefault(node => node.Identifier.ValueText == typeName)
            ?? throw Failure("source type is missing: " + typeName);
    private static MethodDeclarationSyntax Method(
        TypeDeclarationSyntax type, string methodName)
        => type.Members.OfType<MethodDeclarationSyntax>()
            .SingleOrDefault(method => method.Identifier.ValueText == methodName)
            ?? throw Failure("source method is missing: " + methodName);
    private static string[] ParameterNames(MethodDeclarationSyntax method)
        => method.ParameterList.Parameters
            .Select(parameter => parameter.Identifier.ValueText).ToArray();
    private static void EqualSequence(
        IEnumerable<string> expected,
        IEnumerable<string> actual,
        string subject)
    {
        string[] expectedValues = expected.ToArray();
        string[] actualValues = actual.ToArray();
        if (!expectedValues.SequenceEqual(actualValues, StringComparer.Ordinal))
            throw Failure(subject + "changed: [" + string.Join(", ", actualValues) + "]");
    }
    private static InvocationExpressionSyntax Invocation(
        MethodDeclarationSyntax method, string expression, string subject)
        => method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .SingleOrDefault(invocation => invocation.Expression.ToString() == expression)
            ?? throw Failure(subject + "invocation is missing: " + expression);
    private static void RequireInvocation(
        MethodDeclarationSyntax method, string expression, string subject)
    {
        if (!method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(invocation => invocation.Expression.ToString() == expression))
            throw Failure(subject + "invocation is missing: " + expression);
    }
    private static void RequireObjectCreation(
        MethodDeclarationSyntax method, string typeName, string subject)
    {
        if (!method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Any(creation => creation.Type.ToString() == typeName))
            throw Failure(subject + "object creation is missing: " + typeName);
    }
    private static InvalidOperationException Failure(string message)
        => new("Native building lifecycle contract: " + message);
}
