using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;
internal static partial class AgentNavigationDecisionRegressionTests
{
    internal static int RunCli()
    { try { Verify(); Console.WriteLine("PASS readonly navigation decisions: actual 744825 IL, original results/scope/exception and bounded evidence"); return 0; }
      catch (Exception error) { Console.Error.WriteLine("FAIL navigation decisions: " + error); return 1; } }
    internal static void Verify() { using var resolver = GameAssemblyResolver.Install(); VerifyCore(); }
    private static void VerifyCore()
    {
        string libs = ModAssemblyFixture.ResolveGameLibs();
        using var game = ModuleDefinition.ReadModule(Path.Combine(libs, "Assembly-CSharp.dll"));
        void Fields(string owner, params string[] names)
        { var type = game.Types.Single(type => type.Name == owner); foreach (string name in names) Check(type.Fields.Any(field => field.Name == name), owner + "." + name); }
        Fields("NavTactic", "_overlapPenalty", "_preferredRange", "_rangePenalty", "_pathCostPenalty", "_pathXCostPenalty", "_preferredX", "_pathYCostPenalty", "_preferredY");
        Fields("Navigator", "cachedCell", "reservedCell", "tactic", "CurrentNavType", "path", "<target>k__BackingField", "<targetOffsets>k__BackingField");
        Fields("NavigationReservations", "Instance", "cellOccupancyDensity");
        var path = game.Types.Single(type => type.Name == "PathFinder").NestedTypes.Single(type => type.Name == "Path");
        Check(path.IsValueType && path.Fields.Any(field => field.Name == "nodes") && path.Fields.Any(field => field.Name == "cost"), "Path field ABI");
        var node = path.NestedTypes.Single(type => type.Name == "Node");
        Check(new[] { "cell", "navType", "transitionId" }.All(name => node.Fields.Any(field => field.Name == name)), "node field ABI");
        Assembly assembly = Assembly.LoadFrom(Path.Combine(libs, "Assembly-CSharp.dll"));
        Assembly firstpass = Assembly.LoadFrom(Path.Combine(libs, "Assembly-CSharp-firstpass.dll"));
        Type NativeType(string name) => assembly.GetType(name) ?? firstpass.GetType(name) ?? throw new InvalidOperationException("missing native cached context type: " + name);
        Check(HarmonyLib.AccessTools.Field(NativeType("StateMachineController"), "stateMachines") != null,
            "actual controller must expose the existing cached machine list");
        foreach (string name in new[] { "BreathMonitor+Instance", "RecoverBreathChore+StatesInstance" })
            Check(HarmonyLib.AccessTools.Field(NativeType(name), "navigator") != null
                && HarmonyLib.AccessTools.Field(NativeType(name), "parameterContexts")?.FieldType.IsArray == true,
                "actual existing recovery owner/cache fields: " + name);

        foreach (var signature in new[] { ("NavTactic", "GetCellPreferences", "System.Int32", new[] { "System.Int32", "CellOffset[]", "Navigator" }),
             ("Navigator", "SetReservedCell", "System.Void", new[] { "System.Int32" }), ("Navigator", "GetNavigationCost", "System.Int32", new[] { "System.Int32" }),
             ("Navigator", "CanReach", "System.Boolean", new[] { "System.Int32" }), ("Navigator", "ValidatePath", "System.Boolean", new[] { "PathFinder+Path&", "System.Boolean&" }) })
        {
            var method = assembly.GetType(signature.Item1, true)!.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(method => method.Name == signature.Item2 && method.GetParameters().Select(parameter => parameter.ParameterType.FullName!).SequenceEqual(signature.Item4));
            Check(method.ReturnType.FullName == signature.Item3 && HarmonyLib.PatchProcessor.GetOriginalInstructions(method).Any(), "actual native method/IL " + signature.Item2);
        }
        string root = ModAssemblyFixture.RepositoryRoot(); string dir = Path.Combine(root, "ONI_Together/DebugTools/AgentControl");
        string helper = File.ReadAllText(Path.Combine(dir, "AgentNavigationDecisionTrace.cs"));
        string chunk = File.ReadAllText(Path.Combine(dir, "AgentElementChunkIdentity.cs"));
        Check(!helper.Contains("navigator.GetNavigationCost(") && !helper.Contains("navigator.CanReach(") && !helper.Contains(".GetCellPreferences(")
            && !helper.Contains(".IsValid(") && !helper.Contains(".SetValue("), "diagnostics rerun or mutate original state");
        string json = Path.Combine(libs, "Newtonsoft.Json.dll"); Assembly.LoadFrom(json);
        string fixture = AgentElementChunkIdentityRegressionTests.Fixture.Replace("public static class Probe", "public static class OldChunkProbe")
            .Replace("public static class Grid {", "public static partial class Grid {")
            .Replace("public void Patch(MethodBase method,HarmonyMethod prefix,HarmonyMethod postfix)", "public void Patch(MethodBase method,HarmonyMethod prefix=null,HarmonyMethod postfix=null,HarmonyMethod finalizer=null)");
        var sources = new[] { chunk, helper, fixture, NavigationFixture, ActualTactic };
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(json).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("NavDecision_" + Guid.NewGuid(), sources.Select(source => CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(preprocessorSymbols: new[] { "DEBUG" }))),
            refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Check(result.Success, string.Join(";", result.Diagnostics.Where(value => value.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("NavigationProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null) { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
        Check(!CSharpSyntaxTree.ParseText(helper).GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Any(), "navigation helper leaked outside DEBUG");
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    // Exact actual744825 GetCellPreferences loop; inputs/returns are instrumented by the real helper, never recomputed by it.
    private const string ActualTactic = """
using UnityEngine;
public class NavTactic {
 private int _overlapPenalty=3,_preferredRange,_rangePenalty=2,_pathCostPenalty=1,_pathXCostPenalty,_preferredX,_pathYCostPenalty,_preferredY;
 public int GetCellPreferences(int root,CellOffset[] offsets,Navigator navigator){int result=NavigationReservations.InvalidReservation;int num=int.MaxValue;
 for(int i=0;i<offsets.Length;i++){int num2=Grid.OffsetCell(root,offsets[i]);int num3=0;
 num3+=_overlapPenalty*NavigationReservations.Instance.GetOccupancyCount(num2);
 num3+=_rangePenalty*Mathf.Abs(_preferredRange-Grid.GetCellDistance(root,num2));num3+=_pathCostPenalty*Mathf.Max(navigator.GetNavigationCost(num2),0);
 num3+=_pathXCostPenalty*Mathf.Abs(_preferredX-Mathf.Abs(Grid.CellColumn(root)-Grid.CellColumn(num2)));
 num3+=_pathYCostPenalty*Mathf.Abs(_preferredY-Mathf.Abs(Grid.CellRow(root)-Grid.CellRow(num2)));
 if(num3<num&&navigator.CanReach(num2)){num=num3;result=num2;}}
 return result;}
}
""";
}
