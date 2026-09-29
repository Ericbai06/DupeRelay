using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class NativeFrameCounterRegressionTests
{
    internal static void Verify()
    {
        object counters = CreateCounters();
        Call(counters, "Reset");
        RequireFields(counters, (0, 0, 0, 0, 0));
        Call(counters, "Submitted", 0f);
        Call(counters, "Processed", 0);
        RequireFields(counters, (1, 0, 0, 1, 0));
        Call(counters, "Submitted", 0.2f);
        Call(counters, "Processed", 3);
        RequireFields(counters, (2, 1, 3, 2, 3));
        using JsonDocument previous = Snapshot(counters);
        Require(previous.RootElement.GetProperty("lastDt").GetSingle() == 0.2f,
            "submitted delta time was lost");
        Call(counters, "Submitted", 0.1f);
        Call(counters, "Processed", 1);
        RequireFields(counters, (3, 2, 4, 3, 1));
        Require(previous.RootElement.GetProperty("issued").GetInt64() == 2,
            "capture retained mutable counters instead of a snapshot");
        Call(counters, "Reset");
        RequireFields(counters, (0, 0, 0, 0, 0));
        using JsonDocument reset = Snapshot(counters);
        Require(reset.RootElement.GetProperty("lastDt").GetSingle() == 0f,
            "reset retained the previous delta time");
    }

    private static void RequireFields(object counters, (long Issued, long Positive, long Processed, long Calls, long Batch) expected)
    {
        using JsonDocument document = Snapshot(counters);
        string[] names = ["issued", "positiveIssued", "processed", "prepareCalls", "lastBatch"];
        long[] values = [expected.Issued, expected.Positive, expected.Processed, expected.Calls, expected.Batch];
        for (int index = 0; index < names.Length; index++)
            Require(document.RootElement.GetProperty(names[index]).GetInt64() == values[index],
                "native frame counter is wrong: " + names[index]);
    }

    private static JsonDocument Snapshot(object counters)
        => JsonDocument.Parse(Call(counters, "Capture")!.ToString()!);

    private static object? Call(object instance, string method, params object[] arguments)
        => instance.GetType().GetMethod(method,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(instance, arguments);

    private static object CreateCounters()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together",
            "DebugTools/AgentControl/AgentNativeFrameTrace.cs");
        SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(path),
            new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])).GetRoot();
        ClassDeclarationSyntax counter = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "AgentNativeFrameCounters")
            .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)));
        string game = System.Xml.Linq.XDocument.Load("Directory.Build.props.user")
            .Descendants("GameLibsFolder").Single().Value;
        string json = Path.Combine(game, "Newtonsoft.Json.dll");
        Assembly.LoadFrom(json);
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(json).Distinct();
        var compilation = CSharpCompilation.Create("NativeFrames_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText("using System; using Newtonsoft.Json.Linq; " + counter.NormalizeWhitespace())],
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "native counter extraction failed: " + string.Join("; ", result.Diagnostics));
        Type type = Assembly.Load(bytes.ToArray()).GetType("AgentNativeFrameCounters")!;
        return Activator.CreateInstance(type, true)!;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
