using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;
internal static partial class CanonicalCarriedTrackerClockRegressionTests
{
    internal static int RunCli()
    { try { Verify();Console.WriteLine("PASS carried thermal tracker: original bones/Start/position, canonical sample before cell pump, multi-item native order, camera/SP/UI/pause/terminal and deferred replacement");return 0; }
      catch(Exception error){Console.Error.WriteLine("FAIL carried tracker: "+error);return 1;} }
    internal static void Verify(){using var resolver=GameAssemblyResolver.Install();VerifyCore();}
    private static void VerifyCore()
    {
        Assembly game=Assembly.LoadFrom(Path.Combine(ModAssemblyFixture.ResolveGameLibs(),"Assembly-CSharp.dll"));
        Assembly mod=Assembly.Load(ModAssemblyFixture.Load().PeImage);
        Type patch=mod.GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeCarriedTrackerClockPatch",true)!;
        var tracker=game.GetType("KBatchedAnimTracker",true)!;
        MethodInfo[] methods=[tracker.GetMethod("Start",BindingFlags.Instance|BindingFlags.NonPublic)!,tracker.GetMethod("SetAnimControllers")!,tracker.GetMethod("OnDestroy",BindingFlags.Instance|BindingFlags.NonPublic)!,tracker.GetMethod("LateUpdate",BindingFlags.Instance|BindingFlags.NonPublic)!];
        patch.GetMethod("Validate",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[methods]);
        var brain=game.GetType("MinionBrain",true)!;
        patch.GetMethod("ValidateItemLifecycle",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[brain.GetMethod("AddAnimTracker",BindingFlags.Instance|BindingFlags.NonPublic)!,brain.GetMethod("RemoveTracker",BindingFlags.Instance|BindingFlags.NonPublic)!]);
        using var built=AssemblyDefinition.ReadAssembly(new MemoryStream(ModAssemblyFixture.Load().PeImage));
        var bootstrap=built.MainModule.GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap");
        var prefix=bootstrap.Methods.Single(method=>method.Name=="SimEveryTickPrefix").Body.Instructions;
        int drive=prefix.ToList().FindIndex(i=>i.Operand is MethodReference m&&m.DeclaringType.Name=="CanonicalCarriedTrackerClock"&&m.Name=="Drive");
        int cells=prefix.ToList().FindIndex(i=>i.Operand is MethodReference m&&m.Name=="DriveCanonicalCellChanges");
        Check(drive>=0&&cells==drive+1,"actual canonical prefix must sample bones directly before native cell pump");
        string root=ModAssemblyFixture.RepositoryRoot();
        string source=File.ReadAllText(Path.Combine(root,"ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalCarriedTrackerClock.cs"));
        Check(!source.Contains(".UpdateAnim(")&&!source.Contains(".UpdateFromSync(")&&!source.Contains(".IsVisible(")&&!source.Contains("InstanceID"),"bone driver must not enter camera/event/render or local-id ordering");
        var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path=>!Path.GetFileName(path).StartsWith("ONI_Together",StringComparison.Ordinal)).Append(typeof(HarmonyLib.Harmony).Assembly.Location).Distinct().Select(path=>MetadataReference.CreateFromFile(path));
        var compilation=CSharpCompilation.Create("CarriedTracker_"+Guid.NewGuid(),new[]{source,Fixture}.Select(s=>CSharpSyntaxTree.ParseText(s)),refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image=new MemoryStream();var emit=compilation.Emit(image);Check(emit.Success,string.Join("\n",emit.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
        try{Assembly.Load(image.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null,null);}catch(TargetInvocationException e)when(e.InnerException!=null){throw new InvalidOperationException(e.InnerException.Message,e.InnerException);}
    }
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
}
