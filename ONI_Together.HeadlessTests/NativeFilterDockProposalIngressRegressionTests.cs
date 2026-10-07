using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeFilterDockProposalIngressRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS filter/dock UI: real admission, codec, bridge, permits, native bodies and two peers"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        VerifyCore();
    }

    private static void VerifyCore()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        SyntaxNode Tree(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();
        string Method(string source, string name) => Tree(source).DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name).ToString();
        string Prefix(string method, string prefix, string arguments = "") => method.Insert(
            method.IndexOf('{') + 1, " if (!NativeFilterDockProposalIngress." + prefix + "(this" + arguments + ")) return;");
        var selected = Tree(NativeFilterable).DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.ValueText == "SelectedTag");
        var setter = selected.AccessorList!.Accessors.Single(a => a.Keyword.ValueText == "set");
        var patchedSetter = setter.WithBody(setter.Body!.WithStatements(setter.Body.Statements
            .Insert(0, SyntaxFactory.ParseStatement("if (!NativeFilterDockProposalIngress.FilterEffectPrefix(this)) return;"))
            .Add(SyntaxFactory.ParseStatement("NativeFilterDockProposalIngress.FilterPresentationPostfix(this, true);"))));
        string property = selected.ReplaceNode(setter, patchedSetter).ToString();
        var setTarget = Tree(NativeSuitLockerSideScreen).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "SetTarget");
        var lambdas = setTarget.DescendantNodes().OfType<AnonymousMethodExpressionSyntax>().Take(3).ToArray();
        if (lambdas.Length != 3) throw new InvalidOperationException("Native dock UI lambda shape changed.");
        string[] names = ["InitialRequest", "InitialNone", "RegularRequest"];
        string[] prefixes = ["InitialRequestPrefix", "InitialNonePrefix", "RegularRequestPrefix"];
        string dockUi = string.Join("\n", lambdas.Select((lambda, i) => Prefix("public void " + names[i] + "()" + lambda.Block, prefixes[i])));
        const string nativeRoot = "ONI_Together/Multiplayer/GameBridge/Native/";
        string port = Read(nativeRoot + "World/NativeWorldStateCommandPorts.cs");
        string apply = Tree(port).DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m =>
            m.Identifier.ValueText == "Apply" && m.ParameterList.Parameters[0].Type!.ToString() == "BuildingConfigurationCommit").ToString();
        string handlers = Read(nativeRoot + "World/NativeBuildingConfigurationHandlers.cs");
        var handlersApply = Tree(handlers).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "Apply");
        string branch = handlersApply.Body!.Statements.OfType<IfStatementSyntax>()
            .Single(s => s.Condition.ToString().Contains("NativeFilterDockProposalIngress.IsConfiguration", StringComparison.Ordinal)).ToString();
        string source = Fixture.Replace("/* FILTER PROPERTY */", property)
            .Replace("/* FILTER METHODS */", Method(NativeFilterable, "OnCopySettings") + Method(NativeFilterable, "OnFilterChanged"))
            .Replace("/* FILTER UI */", Prefix(Method(NativeFilterSideScreen, "ItemRowClicked"), "FilterClickPrefix", ",rowClicked") + Method(NativeFilterSideScreen, "SetFilterTag"))
            .Replace("/* DOCK UI */", dockUi)
            .Replace("/* DOCK METHODS */", Prefix(Method(NativeSuitLocker, "ConfigRequestSuit"), "RequestEffectPrefix")
                + Prefix(Method(NativeSuitLocker, "ConfigNoSuit"), "CancelEffectPrefix") + Method(NativeSuitLocker, "UnequipFrom"))
            .Replace("/* PORT */", apply).Replace("/* HANDLERS BRANCH */", branch);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(BuildingConfigurationProposal).Assembly.Location).Append(typeof(Harmony).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("FilterDockProbe_" + Guid.NewGuid(),
            new[] { source, Read(nativeRoot + "Harmony/NativeFilterDockProposalIngress.cs"), Read(nativeRoot + "Harmony/NativeProposalCausalKeys.cs") }
                .Select(s => CSharpSyntaxTree.ParseText(s)), references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join(";", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("FilterDockProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
        VerifyActualUiShapes();
    }

    // The probe inserts production prefixes into the original native bodies; it does not install Unity wrappers.
    // Inspect real game IL separately so renamed lambda models cannot hide a changed native ABI.
    private static void VerifyActualUiShapes()
    {
        Assembly game = Assembly.Load("Assembly-CSharp");
        Type filter = game.GetType("FilterSideScreen", true)!;
        Type dock = game.GetType("SuitLockerSideScreen", true)!;
        foreach (var shape in new[] { (filter, "ItemRowClicked", "FilterSideScreen", "SetFilterTag", 1),
                     (dock, "<SetTarget>b__11_0", "SuitLocker", "ConfigRequestSuit", 1),
                     (dock, "<SetTarget>b__11_1", "SuitLocker", "ConfigNoSuit", 1),
                     (dock, "<SetTarget>b__11_2", "SuitLocker", "ConfigRequestSuit", 1),
                     (dock, "<SetTarget>b__11_2", "SuitLocker", "ConfigNoSuit", 1) })
        {
            MethodInfo method = shape.Item1.GetMethod(shape.Item2, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new InvalidOperationException("Missing real native UI target: " + shape.Item2);
            if (method.IsStatic || method.ReturnType != typeof(void) || PatchProcessor.GetOriginalInstructions(method).Count(i =>
                    i.operand is MethodInfo called && called.DeclaringType?.Name == shape.Item3 && called.Name == shape.Item4) != shape.Item5)
                throw new InvalidOperationException("Real native filter/dock UI shape changed: " + shape.Item2);
        }
    }
}
