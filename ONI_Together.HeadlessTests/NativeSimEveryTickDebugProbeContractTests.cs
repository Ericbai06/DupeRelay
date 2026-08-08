using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// 契约测试：Debug-only、只读的 Native SimEveryTick 诊断探针
/// <see cref="NativeSimEveryTickDebugProbe" />。固定其输出格式与编译边界，
/// 防止 Release 泄漏 marker 或探针被用于推进模拟状态。
/// </summary>
internal static class NativeSimEveryTickDebugProbeContractTests
{
    private const string ProbeTypeName = "NativeSimEveryTickDebugProbe";
    private const string DebugOnlyMarker = "[DEBUG-SIM-EVERY-TICK]";

    // 探针单行输出必须携带的全部字段。
    private static readonly string[] RequiredFormatTokens =
    [
        "decision=",
        "dt_before=",
        "dt_after=",
        "pre_generation=",
        "native_layout=",
        "runtime=",
        "game=",
    ];

    // 探针必须从实时状态读取，而非硬编码：决策对象、pre-generation 事实源、
    // canonical live bucket graph port，以及 Game 实例存在性。
    private static readonly string[] RequiredLiveReferences =
    [
        "SimulationTickStart",
        "NativePreGenerationNativeTickFactsSource",
        "NativeCanonicalSimulationStatePort",
    ];

    // 程序集级泄漏检查只使用 marker 与不与其他生产字符串冲突的字段 token；
    // runtime=/game=/decision= 过于通用（如 DebugTools 单测含 runtime=）。
    private static readonly string[] AssemblySurfaceTokens =
    [
        DebugOnlyMarker,
        "dt_before=",
        "dt_after=",
        "pre_generation=",
        "native_layout=",
    ];

    // 探针只读：不得推进或变更任何模拟状态机。
    private static readonly string[] ForbiddenMutationInvocations =
    [
        "BeginSimEveryTick",
        "CompleteSimEveryTick",
        "AbortSimEveryTick",
        "ExecuteArmedCanonicalInvocation",
        "BeginExecution",
        "CompleteExecution",
        "AbortExecution",
        "BeginOrdinaryInvocation",
        "PumpActivationAfterGameUpdate",
        "Commit",
        "Abort",
    ];

    internal static int RunCli()
    {
        try
        {
            NativeSimEveryTickDebugProbeContractIsOperational();
            Console.WriteLine("PASS Native SimEveryTick debug probe contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Native SimEveryTick debug probe contract: " + error);
            return 1;
        }
    }

    internal static void NativeSimEveryTickDebugProbeContractIsOperational()
    {
        string source = FindProbeSource();
        ProbeSourceIsDebugOnly(source);
        ProbeFormatCarriesRequiredFields(source);
        ProbeIsReadOnly(source);
        SimEveryTickDoesNotRunOnDefaultHarmonyHotPath();
        ReleaseAssemblyExcludesDebugOnlySurface();
    }

    private static void ProbeSourceIsDebugOnly(string source)
    {
        CompilationUnitSyntax debugTree = Parse(source, debugDefined: true);
        TypeDeclarationSyntax[] declarations = debugTree.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Where(type => type.Identifier.ValueText == ProbeTypeName)
            .ToArray();
        Require(declarations.Length == 1,
            "expected exactly one " + ProbeTypeName
                + "declaration in the Debug compilation");
        Require(declarations[0].Modifiers.Any(modifier =>
                modifier.IsKind(SyntaxKind.StaticKeyword)),
            ProbeTypeName + "must be static");

        // DEBUG 未定义时，探针代码与全部探针字符串必须落入非活动分支。
        CompilationUnitSyntax releaseTree = Parse(source, debugDefined: false);
        IReadOnlyList<SourceSpan> inactive = InactiveBranches(releaseTree);
        RequireInsideInactive(source, inactive,
            "class " + ProbeTypeName,
            ProbeTypeName + "code is not inside #if DEBUG");
        foreach (string token in new[] { DebugOnlyMarker }
            .Concat(RequiredFormatTokens))
            RequireInsideInactive(source, inactive, token,
                "probe string '" + token + "' is not inside #if DEBUG");
    }

    private static void ProbeFormatCarriesRequiredFields(string source)
    {
        CompilationUnitSyntax tree = Parse(source, debugDefined: true);
        string[] literals = StringLiteralValues(tree);
        Require(literals.Any(literal =>
                literal.Contains(DebugOnlyMarker, StringComparison.Ordinal)),
            "probe marker string literal is missing: " + DebugOnlyMarker);
        foreach (string token in RequiredFormatTokens)
            Require(literals.Any(literal =>
                    literal.Contains(token, StringComparison.Ordinal)),
                "probe format is missing field token: " + token);

        // 格式字段必须来自实时状态，而非硬编码。
        foreach (string reference in RequiredLiveReferences)
            Require(tree.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(identifier =>
                        identifier.Identifier.ValueText == reference),
                "probe format must be sourced from live state: missing "
                    + reference + "reference");
        Require(tree.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(member =>
                    member.Expression is IdentifierNameSyntax
                        { Identifier.ValueText: "Game" }
                    && member.Name.Identifier.ValueText == "Instance"),
            "probe format must include Game instance presence via Game.Instance");
    }

    private static void ProbeIsReadOnly(string source)
    {
        CompilationUnitSyntax tree = Parse(source, debugDefined: true);
        string[] invocations = Invocations(tree);
        foreach (string forbidden in ForbiddenMutationInvocations)
            Require(!invocations.Contains(forbidden, StringComparer.Ordinal),
                "probe must be read-only: forbids " + forbidden);
        string[] assignments = tree.DescendantNodes(descendIntoTrivia: true)
            .OfType<AssignmentExpressionSyntax>()
            .Where(assignment =>
                assignment.Left is IdentifierNameSyntax identifier
                && (identifier.Identifier.ValueText == "dt"
                    || identifier.Identifier.ValueText == "deltaTime"))
            .Select(assignment => assignment.Left.ToString())
            .ToArray();
        Require(assignments.Length == 0,
            "probe must be read-only: forbids assigning "
                + string.Join(", ", assignments));
    }

    private static void SimEveryTickDoesNotRunOnDefaultHarmonyHotPath()
    {
        string prefixSource = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        CompilationUnitSyntax debugTree = Parse(prefixSource, debugDefined: true);
        MethodDeclarationSyntax[] prefixMethods = debugTree.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == "SimEveryTickPrefix")
            .ToArray();
        Require(prefixMethods.Length == 1,
            "expected exactly one SimEveryTickPrefix in "
                + "NativeHarmonyBootstrap.SimEveryTick.cs");
        Require(!prefixMethods[0].ToFullString().Contains(
                ProbeTypeName, StringComparison.Ordinal),
            "SimEveryTickPrefix must not run the synchronous debug probe");
        Require(prefixMethods[0].ToFullString().Contains(
                "BeginSimEveryTick", StringComparison.Ordinal),
            "SimEveryTickPrefix lost the real simulation begin call");

        Require(!prefixSource.Contains(ProbeTypeName, StringComparison.Ordinal),
            "SimEveryTickPrefix source still references the debug probe");

        string bootstrapSource = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs");
        CompilationUnitSyntax bootstrapTree = Parse(
            bootstrapSource, debugDefined: true);
        foreach (string methodName in new[]
        {
            "SimEveryTickPostfix",
            "SimEveryTickFinalizer",
        })
        {
            MethodDeclarationSyntax[] methods = bootstrapTree.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Where(method => method.Identifier.ValueText == methodName)
                .ToArray();
            Require(methods.Length == 1,
                "expected exactly one " + methodName + " in NativeHarmonyBootstrap.cs");
            Require(!methods[0].ToFullString().Contains(
                    ProbeTypeName, StringComparison.Ordinal),
                methodName + " must not run the synchronous debug probe");
        }
        Require(bootstrapSource.Contains(
                "CompleteSimEveryTick", StringComparison.Ordinal),
            "SimEveryTickPostfix lost the real simulation completion call");
        Require(bootstrapSource.Contains(
                "AbortSimEveryTick", StringComparison.Ordinal),
            "SimEveryTickFinalizer lost the real simulation abort call");
    }

    private static void ReleaseAssemblyExcludesDebugOnlySurface()
    {
        (string debugPath, string releasePath) = AssemblyPaths();
        using (var releaseImage = new AssemblyImage(releasePath))
        {
            string[] leaked = releaseImage.UserStrings
                .Where(IsDebugOnlySurfaceString)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            Require(leaked.Length == 0,
                "Release ONI_Together.dll contains debug-only SimEveryTick "
                    + "probe strings: " + string.Join(", ", leaked));
        }

        // 正控：Debug 程序集必须包含 marker，否则探针未编译进 Debug。
        using (var debugImage = new AssemblyImage(debugPath))
        {
            string[] present = debugImage.UserStrings
                .Where(value => value.Contains(
                    DebugOnlyMarker, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            Require(present.Length > 0,
                "Debug ONI_Together.dll is missing the SimEveryTick probe "
                    + "marker; the probe is not compiled into the Debug build.");
        }
    }

    private static bool IsDebugOnlySurfaceString(string value)
        => AssemblySurfaceTokens.Any(token =>
            value.Contains(token, StringComparison.Ordinal));

    private static (string Debug, string Release) AssemblyPaths()
    {
        string output = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", "bin");
        string debug = Path.Combine(
            output, "Debug", "netstandard2.1", "ONI_Together.dll");
        string release = Path.Combine(
            output, "Release", "netstandard2.1", "ONI_Together.dll");
        Require(File.Exists(debug), "Debug assembly is missing: " + debug);
        Require(File.Exists(release), "Release assembly is missing: " + release);
        return (debug, release);
    }

    private static CompilationUnitSyntax Parse(
        string source, bool debugDefined)
    {
        CSharpParseOptions options = CSharpParseOptions.Default
            .WithPreprocessorSymbols(debugDefined
                ? new[] { "DEBUG" }
                : Array.Empty<string>());
        return CSharpSyntaxTree.ParseText(source, options)
            .GetCompilationUnitRoot();
    }

    private static string[] StringLiteralValues(CompilationUnitSyntax tree)
    {
        // Roslyn 4.8 的 raw string token kind 与新版不同，因此按
        // LiteralExpressionSyntax 节点取值，兼容普通/verbatim/raw 字符串。
        return tree.DescendantNodes(descendIntoTrivia: true)
            .OfType<LiteralExpressionSyntax>()
            .Select(literal => literal.Token.ValueText)
            .Concat(tree.DescendantNodes(descendIntoTrivia: true)
                .OfType<InterpolatedStringExpressionSyntax>()
                .SelectMany(interpolated => interpolated.Contents
                    .OfType<InterpolatedStringTextSyntax>()
                    .Select(part => part.TextToken.ValueText)))
            .ToArray();
    }

    private static string[] Invocations(CompilationUnitSyntax tree)
        => tree.DescendantNodes(descendIntoTrivia: true)
            .Where(node => node is InvocationExpressionSyntax
                || node is ObjectCreationExpressionSyntax)
            .Select(node => node switch
            {
                InvocationExpressionSyntax invocation =>
                    invocation.Expression switch
                    {
                        MemberAccessExpressionSyntax member =>
                            member.Name.Identifier.ValueText,
                        IdentifierNameSyntax identifier =>
                            identifier.Identifier.ValueText,
                        _ => string.Empty
                    },
                ObjectCreationExpressionSyntax creation =>
                    creation.Type.ToString(),
                _ => string.Empty
            })
            .ToArray();

    private static IReadOnlyList<SourceSpan> InactiveBranches(
        CompilationUnitSyntax root)
    {
        // 这里验证的是源码边界，而不是 Roslyn 对某个配置的语义结果。
        // ToFullString 保留 directive trivia，按原文配对 #if DEBUG/#endif，
        // 避免把 IfDirectiveTriviaSyntax.IsActive 误当成条件分支是否成立。
        string source = root.ToFullString();
        var branches = new List<SourceSpan>();
        int searchStart = 0;
        const string ifToken = "#if DEBUG";
        const string endToken = "#endif";
        while (searchStart < source.Length)
        {
            int ifStart = source.IndexOf(
                ifToken, searchStart, StringComparison.Ordinal);
            if (ifStart < 0)
                break;
            int endStart = source.IndexOf(
                endToken, ifStart + ifToken.Length, StringComparison.Ordinal);
            Require(endStart >= 0,
                "#if DEBUG has no matching #endif in source contract");
            branches.Add(new SourceSpan(ifStart, endStart + endToken.Length));
            searchStart = endStart + endToken.Length;
        }
        return branches;
    }

    private static void RequireInsideInactive(
        string source,
        IReadOnlyList<SourceSpan> inactive,
        string token,
        string failure)
    {
        int[] positions = Occurrences(source, token);
        Require(positions.Length > 0,
            "expected occurrence of '" + token + "' in source");
        foreach (int position in positions)
            Require(inactive.Any(branch => branch.Contains(position)),
                failure + " (occurrence at offset " + position + ")");
    }

    private static int[] Occurrences(string source, string token)
    {
        var positions = new List<int>();
        int index = 0;
        while ((index = source.IndexOf(
                token, index, StringComparison.Ordinal)) >= 0)
        {
            positions.Add(index);
            index += token.Length;
        }
        return positions.ToArray();
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        Require(File.Exists(path), "source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindProbeSource()
    {
        string nativeDirectory = Path.Combine(
            FindRepositoryRoot(), "ONI_Together",
            "Multiplayer", "GameBridge", "Native");
        string[] matches = Directory.EnumerateFiles(
                nativeDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains(
                "class " + ProbeTypeName, StringComparison.Ordinal))
            .ToArray();
        Require(matches.Length > 0,
            "Native SimEveryTick debug probe is missing: expected a type "
                + ProbeTypeName + "under " + nativeDirectory);
        Require(matches.Length == 1,
            "Native SimEveryTick debug probe must be unique: found "
                + string.Join(", ", matches));
        return File.ReadAllText(matches[0]);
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

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(
                "Native SimEveryTick debug probe contract violation: " + message);
    }

    private sealed record SourceSpan(int Start, int End)
    {
        internal bool Contains(int position)
            => position >= Start && position < End;
    }
}
