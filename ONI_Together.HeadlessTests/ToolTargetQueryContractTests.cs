using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ToolTargetQueryContractTests
{
    private const int MaximumWindowCells = 289;
    private const int WindowRadius = 8;

    internal static void Verify()
    {
        Type probe = CompileProbe();
        MethodInfo window = probe.GetMethod("WindowCells",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var sample in new[]
                 { (0, 1, 1), (0, 100, 100), (99, 100, 100),
                   (5050, 100, 100), (9999, 100, 100), (4, 3, 2) })
            VerifyWindow(window, sample);
        VerifySelectors(probe.GetMethod("SelectJson")!);
    }

    private static void VerifyWindow(MethodInfo method, (int Center, int Width, int Height) grid)
    {
        object[] arguments = [grid.Center, grid.Width, grid.Height];
        int[] observed = ((IEnumerable<int>)method.Invoke(null, arguments)!)
            .Take(MaximumWindowCells + 1).ToArray();
        int centerX = grid.Center % grid.Width;
        int centerY = grid.Center / grid.Width;
        int[] expected = Enumerable.Range(0, grid.Width * grid.Height)
            .Where(cell => Math.Abs(cell % grid.Width - centerX) <= WindowRadius
                && Math.Abs(cell / grid.Width - centerY) <= WindowRadius).ToArray();
        Require(observed.Length <= MaximumWindowCells, "camera window exceeded its bound");
        Require(observed.Distinct().Count() == observed.Length, "camera window repeats cells");
        Require(observed.Order().SequenceEqual(expected),
            $"camera window wraps or omits cells for {grid}");
        int[] repeated = ((IEnumerable<int>)method.Invoke(null, arguments)!)
            .Take(MaximumWindowCells + 1).ToArray();
        Require(observed.SequenceEqual(repeated), "camera window order is unstable");
    }

    private static void VerifySelectors(MethodInfo select)
    {
        int[] selected = (int[])select.Invoke(null, ["{\"cells\":[5,1,3]}"])!;
        Require(selected.SequenceEqual(new[] { 1, 3, 5 }), "explicit cells are not preserved");
        string maximum = "{\"cells\":[" + string.Join(",", Enumerable.Range(0, 32)) + "]}";
        Require(((int[])select.Invoke(null, [maximum])!).Length == 32,
            "the documented maximum valid selection was refused");
        string tooMany = "{\"cells\":[" + string.Join(",", Enumerable.Range(0, 33)) + "]}";
        foreach (string invalid in new[] { "{\"cells\":[]}", "{\"cells\":[1,1]}",
                     "{\"cells\":[-1]}", "{\"cells\":[10000]}", "{\"cells\":[true]}",
                     "{\"cells\":[1.5]}", "{\"cells\":[\"1\"]}", "{\"other\":1}",
                     "{\"cells\":null}", tooMany })
        {
            try { select.Invoke(null, [invalid]); }
            catch (TargetInvocationException error) when (error.InnerException is ArgumentException)
            { continue; }
            throw new InvalidOperationException("invalid cell selection accepted: " + invalid);
        }
        Require(((int[])select.Invoke(null, ["{}"])!).Length == MaximumWindowCells,
            "omitted cells must select the bounded camera window");
    }

    private static Type CompileProbe()
    {
        string source = File.ReadAllText(Path.Combine(FindRoot(), "ONI_Together",
            "DebugTools", "AgentControl", "AgentToolTargetQuery.cs"));
        SyntaxNode root = CSharpSyntaxTree.ParseText(source,
            new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])).GetRoot();
        var fields = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword));
        var methods = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(node => node.Identifier.ValueText is "WindowCells" or "SelectCells");
        string extracted = "using System; using System.Collections.Generic; "
            + "using System.Linq; using Newtonsoft.Json.Linq; public static class Grid {"
            + "public const int WidthInCells=100, HeightInCells=100, CellCount=10000;}"
            + "public static class Probe {" + string.Join("\n", fields)
            + string.Join("\n", methods)
            + "public static int[] SelectJson(string json) => SelectCells(JObject.Parse(json),5050);}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        string gameLibraries = System.Xml.Linq.XDocument.Load(
            Path.Combine(FindRoot(), "Directory.Build.props.user"))
            .Descendants("GameLibsFolder").Single().Value;
        string jsonAssembly = Path.Combine(gameLibraries, "Newtonsoft.Json.dll");
        Assembly.LoadFrom(jsonAssembly);
        var compilation = CSharpCompilation.Create("ToolTargetWindow_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(extracted)],
            trusted.Append(jsonAssembly)
                .Distinct().Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Require(result.Success, "window extraction failed: "
            + string.Join("; ", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("Probe")!;
    }

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "ONI_Together.HeadlessTests")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("repository root unavailable");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
