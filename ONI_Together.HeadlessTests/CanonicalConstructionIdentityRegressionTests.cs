using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalConstructionIdentityRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS canonical construction identity: completed revision, startup utilities, exact handles and snapshot restore"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL canonical construction identity: " + error); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        SyntaxNode Source(string name) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, name))).GetRoot();
        string Method(SyntaxNode source, string name, Func<MethodDeclarationSyntax, bool>? predicate = null)
            => source.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == name
                && (predicate == null || predicate(method))).ToString();
        var adapter = Source("NativeLifecyclePatchAdapter.cs");
        var construction = Source("NativeLifecyclePatchAdapter.Construction.cs");
        var targets = Source("NativeTargetHandlePort.cs");
        string fixture = HostGenesisMinionAdmissionRegressionTests.Fixture
            .Replace("/* PREPARE */", Method(adapter, "PrepareHostGenesisMinionIdentities"), StringComparison.Ordinal)
            .Replace("/* ADMIT */", Method(adapter, "AdmitHostGenesisMinions"), StringComparison.Ordinal)
            .Replace("/* NATIVE_BIND */", Method(targets, "Bind"), StringComparison.Ordinal)
            .Replace("/* NATIVE_CAPTURE */", Method(targets, "TryCapture", method => method.ParameterList.Parameters[0].Type!.ToString() == "GameObject"), StringComparison.Ordinal)
            .Replace("/* TO_TARGET */", Method(targets, "ToTarget"), StringComparison.Ordinal)
            .Replace("/* OBSERVE_BINDING */", Method(targets, "ObserveBinding") + Method(targets, "ClearBinding")
                + Method(targets, "OnPrefabInit") + Method(targets, "OnConstructionCompleted"), StringComparison.Ordinal)
            .Replace("static void PrepareConstructionIdentityPrefab(EntityLifecycleIdentity identity,GameObject gameObject){}",
                Method(targets, "PrepareConstructionIdentityPrefab"), StringComparison.Ordinal)
            .Replace("int AdmitHostGenesisCompletedUtilities(bool validateOnly=false)=>0;", Method(construction, "AdmitHostGenesisCompletedUtilities")
                + Method(construction, "OnConstructionCompleted"), StringComparison.Ordinal);
        fixture = fixture.Replace("public sealed class KPrefabID", NativeTypes + "\npublic sealed class KPrefabID", StringComparison.Ordinal)
            .Replace("public int World, PrefabHash; public bool Destroyed;", "public int World, PrefabHash, Cell; public bool Destroyed;" + EventDispatcher, StringComparison.Ordinal)
            .Replace("public sealed class NativeIdentity {", "public sealed class NativeIdentity:KMonoBehaviour {private static readonly HashSet<NativeIdentity> CraftViews=new HashSet<NativeIdentity>();", StringComparison.Ordinal)
            .Replace("components.Add(typeof(T),value);", "components.Add(typeof(T),value);if(value is KMonoBehaviour mono){mono.gameObject=this;mono.OnPrefabInit();}", StringComparison.Ordinal)
            .Replace("public static Minions LiveMinionIdentities=new Minions();", "public static Minions LiveMinionIdentities=new Minions(); public sealed class Buildings {public List<BuildingComplete> Items=new List<BuildingComplete>();} public static Buildings BuildingCompletes=new Buildings();", StringComparison.Ordinal)
            .Replace("readonly Dictionary<long,NativeTargetHandle> _handles=new Dictionary<long,NativeTargetHandle>();",
                "readonly Dictionary<long,NativeTargetHandle> _handles=new Dictionary<long,NativeTargetHandle>();" + Method(targets, "Forget"), StringComparison.Ordinal)
            .Replace("public static NativeLifecyclePatchAdapter Current;", "public static NativeLifecyclePatchAdapter Current; static NativeLifecyclePatchAdapter _installed=>Current; readonly INativeLifecycleObservationSink _observations;", StringComparison.Ordinal)
            .Replace("_nativeTargets=handles;Current=this;", "_nativeTargets=handles;Current=this;_observations=new ONI_Together.Multiplayer.Integration.Bootstrap.ProductionNativeLifecycleObservationSink(life);", StringComparison.Ordinal)
            + Probe;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(typeof(LifecycleRegistry).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ConstructionIdentity_" + Guid.NewGuid(), [CSharpSyntaxTree.ParseText(fixture)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var emitted = compilation.Emit(bytes);
        Require(emitted.Success, string.Join("; ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("ConstructionIdentityProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
        VerifyNativeEvent();
    }

    private static void VerifyNativeEvent()
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        var method = game.MainModule.GetType("Constructable").Methods.Single(method => method.Name == "FinishConstruction");
        var body = method.Body.Instructions;
        int trigger = body.ToList().FindIndex(instruction => instruction.Operand is MethodReference call && call.Name == "Trigger"
            && instruction.Previous?.Previous?.Operand is int value && value == 2121280625);
        Require(trigger >= 3 && body[trigger - 2].Operand is int eventId && eventId == 2121280625
            && body[trigger - 1].OpCode.Code == Mono.Cecil.Cil.Code.Ldarg_0,
            "native completion event is not NewConstruction with the exact original Constructable payload");
        Require(body.Skip(trigger + 1).Any(instruction => instruction.Operand is MethodReference call && call.Name == "DeleteObject"),
            "completion identity transition no longer runs before blueprint cleanup");
        using var mod = AssemblyDefinition.ReadAssembly(typeof(LifecycleRegistry).Assembly.Location);
        var identity = mod.MainModule.GetType("ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity");
        var init = identity.Methods.Single(method => method.Name == "OnPrefabInit");
        Require(init.Body.Instructions.Any(instruction => instruction.Operand is int value && value == 2121280625)
            && init.Body.Instructions.Any(instruction => instruction.Operand is MethodReference call && call.Name == "Subscribe")
            && identity.Methods.Single(method => method.Name == "OnConstructionCompleted").Body.Instructions
                .Any(instruction => instruction.Operand is MethodReference call && call.Name == "OnConstructionCompleted"
                    && call.DeclaringType.Name == "NativeLifecyclePatchAdapter"),
            "identity prefab does not subscribe to and forward the native completion event");
    }

    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
