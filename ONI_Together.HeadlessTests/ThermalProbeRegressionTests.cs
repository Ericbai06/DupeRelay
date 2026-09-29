using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ThermalProbeRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/DebugTools/AgentControl");
        SyntaxNode tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "AgentThermalProbe.cs")),
            new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])).GetRoot();
        MethodDeclarationSyntax Method(string name) => tree.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);
        Require(!Method("CaptureObject").DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Any(access => access.Name.Identifier.ValueText == "Temperature"),
            "thermal observation must not call PrimaryElement.Temperature");
        string capture = Method("CaptureObject").ToString();
        Require(capture.Contains("index < _readbackCount", StringComparison.Ordinal)
            && capture.Contains("simData.elementChunks == _readback", StringComparison.Ordinal),
            "thermal readback must validate both pointer identity and handle bounds");
        string census = File.ReadAllText(Path.Combine(root, "AgentGridCellCensus.cs"));
        Require(census.Contains("Rank(anchor, tick) < CensusRowLimit", StringComparison.Ordinal)
            && census.Contains("AgentThermalProbe.Capture()", StringComparison.Ordinal)
            && census.Contains("Remove(\"thermalObjects\")", StringComparison.Ordinal),
            "thermal rows must be captured and re-budgeted on the same four canonical seals");

        var members = new List<string>();
        foreach (string name in new[] { "MaximumObjects", "MaximumSnapshotBytes" })
            members.Add(tree.DescendantNodes().OfType<FieldDeclarationSyntax>().Single(field =>
                field.Declaration.Variables.Any(variable => variable.Identifier.ValueText == name)).ToString());
        foreach (string name in new[] { "AffectsCell", "BoundRows", "TrimSnapshot" }) members.Add(Method(name).ToString());
        string source = "using System; using System.Linq; using System.Collections.Generic; using System.Text;"
            + "using Newtonsoft.Json; using Newtonsoft.Json.Linq; public static class Probe {"
            + string.Join("\n", members) + """
                private static void Check(bool condition) { if(!condition) throw new Exception("thermal probe fixture failed"); }
                public static void Run() {
                    var watched=new HashSet<int> {125405};
                    Check(AffectsCell(125405,124769,watched));
                    Check(AffectsCell(126041,125405,watched));
                    Check(!AffectsCell(126040,125404,watched));
                    var source=new List<JObject>();
                    for(int i=0;i<100;i++) source.Add(new JObject {
                        ["cell"]=i,["prefab"]="Ore",["position"]=new JArray(i,2,3),
                        ["massKgBits"]=i,["internalTemperatureKBits"]=0x43960000,
                        ["simHandle"]=100-i,["receiveOrdinal"]=100-i });
                    JObject first=BoundRows(source);
                    source.Reverse();
                    JObject second=BoundRows(source);
                    Check(first.ToString(Formatting.None)==second.ToString(Formatting.None));
                    Check((int)first["matched"]==100 && (int)first["dropped"]==36
                        && ((JArray)first["objects"]).Count==MaximumObjects);
                    Check((int)first["objects"][0]["cell"]==0
                        && (int)first["objects"][63]["cell"]==63);
                    first["cellOccupants"]=new JArray(new JObject { ["padding"]=new string('x',MaximumSnapshotBytes) });
                    first["occupantsMatched"]=1; first["occupantsDropped"]=0;
                    TrimSnapshot(first);
                    Check((int)first["occupantsDropped"]==1 && ((JArray)first["objects"]).Count==MaximumObjects);
                    Check(Encoding.UTF8.GetByteCount(first.ToString(Formatting.None))<=MaximumSnapshotBytes);
                    source[0]["padding"]=new string('x',MaximumSnapshotBytes);
                    JObject large=BoundRows(new[] {source[0]});
                    Check((int)large["matched"]==1 && (int)large["dropped"]==1
                        && ((JArray)large["objects"]).Count==0);
                }
            }
            """;
        string json = Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Newtonsoft.Json.dll");
        Assembly.LoadFrom(json);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(json).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ThermalProbe_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "thermal probe extraction failed: " + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
