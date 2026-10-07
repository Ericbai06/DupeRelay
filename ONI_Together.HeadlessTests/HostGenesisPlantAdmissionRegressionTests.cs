using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.HeadlessTests;

internal static partial class HostGenesisPlantAdmissionRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS loaded plant identity: unbound native view, host saved-id admission, fractional cell, exact client restore and fail-closed batch"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL loaded plant identity: " + error); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        SyntaxNode Source(string name) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, name))).GetRoot();
        string Method(SyntaxNode source, string name, Func<MethodDeclarationSyntax, bool>? filter = null)
            => source.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == name
                && (filter == null || filter(method))).ToString();
        var adapter = Source("NativeLifecyclePatchAdapter.cs");
        var targets = Source("NativeTargetHandlePort.cs");
        string fixture = HostGenesisMinionAdmissionRegressionTests.Fixture
            .Replace("/* PREPARE */", Method(adapter, "PrepareHostGenesisMinionIdentities"))
            .Replace("/* ADMIT */", Method(adapter, "AdmitHostGenesisMinions"))
            .Replace("int AdmitHostGenesisLoadedPlants(bool validateOnly=false)=>0;", Method(Source("NativeLifecyclePatchAdapter.LoadedPlants.cs"), "AdmitHostGenesisLoadedPlants"))
            .Replace("int AdmitHostGenesisCompletedUtilities(bool validateOnly=false)=>0;", "public static int UtilityCount; int AdmitHostGenesisCompletedUtilities(bool validateOnly=false)=>UtilityCount;")
            .Replace("/* NATIVE_BIND */", Method(targets, "Bind"))
            .Replace("/* NATIVE_CAPTURE */", Method(targets, "TryCapture", method => method.ParameterList.Parameters[0].Type!.ToString() == "GameObject"))
            .Replace("/* TO_TARGET */", Method(targets, "ToTarget"))
            .Replace("/* OBSERVE_BINDING */", Method(targets, "ObserveBinding"))
            .Replace("public int World, PrefabHash; public bool Destroyed;", "public int World, PrefabHash, LocalInstance; public float X=56.5f,Y=124.01f; public bool Destroyed;")
            .Replace("public static Minions LiveMinionIdentities=new Minions();", "public static Minions LiveMinionIdentities=new Minions(); public static Plants Uprootables=new(); public static Buildings BuildingCompletes=new(); public sealed class Plants{public List<Uprootable> Items=new();} public sealed class Buildings{public List<BuildingComplete> Items=new();}");
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(LifecycleRegistry).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("GenesisPlants_" + Guid.NewGuid(),
            new[] { fixture, PlantFixture }.Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException("real admission/registry/handle fixture: "
            + string.Join("; ", result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("GenesisPlantProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }
}
