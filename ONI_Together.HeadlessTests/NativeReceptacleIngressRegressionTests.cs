using System.Reflection;
using System.Reflection.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using ONI_Together.Multiplayer.GameBridge.World;
namespace ONI_Together.HeadlessTests;
internal static partial class NativeReceptacleIngressRegressionTests
{
    internal static int RunCli()
    {
        try { Verify();Console.WriteLine("PASS ordinary planting captures outer order/cancel and preserves confirmed native effects");return 0; }
        catch(Exception e){Console.Error.WriteLine("FAIL receptacle ingress: "+e);return 1;}
    }
    internal static void Verify()
    {
        using var resolver=GameAssemblyResolver.Install();
        VerifyNativeIl();
        string root=Path.Combine(ModAssemblyFixture.RepositoryRoot(),"ONI_Together/Multiplayer");
        string Read(string p)=>File.ReadAllText(Path.Combine(root,p));
        var handlers=CSharpSyntaxTree.ParseText(Read("GameBridge/Native/World/NativeBuildingConfigurationHandlers.cs")).GetRoot();
        string Method(string name)=>handlers.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.ValueText==name).ToString();
        var planning=CSharpSyntaxTree.ParseText(Read("GameBridge/World/WorldPlanning.cs")).GetRoot();
        string planner=planning.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c=>c.Identifier.ValueText=="BuildingConfigPlanner").ToString();
        string[] sources=[Fixture.Replace("/* SUPPORTED */",Method("IsSupportedReceptacleOrder"))
            .Replace("/* APPLY */",Method("ApplyConfirmedReceptacle")).Replace("/* PLANNER */",planner),
            Read("GameBridge/Native/Harmony/NativeProposalCausalKeys.cs"),
            Read("GameBridge/Native/Harmony/NativeReceptacleProposalIngress.cs")];
        var references=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(BuildingConfigurationProposal).Assembly.Location).Append(HarmonyPath())
            .Distinct().Select(p=>MetadataReference.CreateFromFile(p));
        var compilation=CSharpCompilation.Create("Receptacle_"+Guid.NewGuid(),sources.Select(s=>CSharpSyntaxTree.ParseText(s)),references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes=new MemoryStream();var result=compilation.Emit(bytes);
        Require(result.Success,"fixture compilation: "+string.Join("; ",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
        try{Assembly.Load(bytes.ToArray()).GetType("ReceptacleProbe")!.GetMethod("Run")!.Invoke(null,null);}
        catch(TargetInvocationException e)when(e.InnerException!=null){throw new InvalidOperationException(e.InnerException.Message,e.InnerException);}
        VerifyCompiledInstaller();
    }
    private static string HarmonyPath()=>typeof(HarmonyLib.Harmony).Assembly.Location;
    private static void VerifyNativeIl()
    {
        using var game=AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(),"Assembly-CSharp.dll"));
        var receptacle=game.MainModule.Types.Single(t=>t.Name=="SingleEntityReceptacle");
        var plot=game.MainModule.Types.Single(t=>t.Name=="PlantablePlot");
        var ui=game.MainModule.Types.Single(t=>t.Name=="PlanterSideScreen");
        var order=plot.Methods.Single(m=>m.Name=="CreateOrder");
        var effects=order.Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>().ToArray();
        Require(effects.First().Name=="SetPreview"&&effects.Count(m=>m.Name=="CreateOrder"&&m.DeclaringType.Name=="SingleEntityReceptacle")==1,
            "native outer order no longer previews before base");
        foreach(string field in new[]{"requestedEntityTag","requestedEntityAdditionalFilterTag"})
            Require(receptacle.Fields.Single(f=>f.Name==field).CustomAttributes.Any(a=>a.AttributeType.Name=="Serialize"),"native request field is not serialized: "+field);
        var uiMethod=ui.Methods.Single(m=>m.Name=="LoadTargetSubSpeciesRequest");
        Require(uiMethod.Body.Instructions.Count(i=>i.OpCode.Code==Mono.Cecil.Cil.Code.Stfld&&i.Operand is FieldReference f&&f.Name=="requestedEntityAdditionalFilterTag")==1,"precise UI write changed");
        Assembly actual=Assembly.LoadFrom(Path.Combine(ModAssemblyFixture.ResolveGameLibs(),"Assembly-CSharp.dll"));
        Type patch=typeof(BuildingConfigurationProposal).Assembly.GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeReceptacleProposalIngress",true)!;
        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        foreach(var pair in new[]{("SingleEntityReceptacle","CreateOrder","ValidateProposal"),("PlantablePlot","CreateOrder","ValidateProposal"),("SingleEntityReceptacle","CancelActiveRequest","ValidateProposal"),("SingleEntityReceptacle","OnSpawn","ValidateEffects"),("SingleEntityReceptacle","OnCleanUp","ValidateEffects"),("SingleEntityReceptacle","OnOccupantDestroyed","ValidateEffects"),("PlantablePlot","OnCopySettings","ValidateEffects"),("PlantablePlot","OnValidChanged","ValidateEffects"),("PlanterSideScreen","LoadTargetSubSpeciesRequest","ValidateUi"),("ReceptacleSideScreen","OnOccupantValidChanged","ValidateUiValidity"),("ReceptacleSideScreen","Render1000ms","ValidateRender")})
        {
            MethodInfo target=actual.GetType(pair.Item1,true)!.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly).Single(m=>m.Name==pair.Item2);
            var code=HarmonyLib.PatchProcessor.GetOriginalInstructions(target);
            patch.GetMethod(pair.Item3,flags)!.Invoke(null,[target,code]);
            if(pair.Item3=="ValidateUiValidity")
            {
                var output=((IEnumerable<HarmonyLib.CodeInstruction>)patch.GetMethod("IsolateUiValidityCancellation",flags)!.Invoke(null,[code,target])!).ToArray();
                Require(output.Count(i=>i.operand is MethodInfo m&&m.Name=="CancelUiInvalidSelection")==1,"UI cancel exact replacement missing");
                Require(!output.Any(i=>i.operand is MethodInfo m&&m.Name=="CancelActiveRequest"),"UI callback still cancels confirmed request");
                try{patch.GetMethod("ValidateUiValidity",flags)!.Invoke(null,[target,output]);throw new Exception("changed UI cancellation accepted");}
                catch(TargetInvocationException e)when(e.InnerException is InvalidOperationException){}
            }
            if(pair.Item3=="ValidateUi")
            {
                var rewritten=(IEnumerable<HarmonyLib.CodeInstruction>)patch.GetMethod("IsolateUiSubspeciesWrite",flags)!.Invoke(null,[code,target])!;
                var output=rewritten.ToArray();
                Require(output.Count(i=>i.operand is MethodInfo m&&m.Name=="SetUiSubspeciesRequest")==1,"UI exact replacement missing");
                Require(!output.Any(i=>i.opcode==OpCodes.Stfld&&i.operand is FieldInfo f&&f.Name=="requestedEntityAdditionalFilterTag"),"UI field still writable");
                // The native CreateOrder writes are untouched; a foreign/missing
                // UI store must reject rather than silently install a partial patch.
                try{patch.GetMethod("ValidateUi",flags)!.Invoke(null,[target,output]);throw new Exception("changed UI body accepted");}
                catch(TargetInvocationException e)when(e.InnerException is InvalidOperationException){}
            }
        }
        var screen=game.MainModule.Types.Single(t=>t.Name=="ReceptacleSideScreen");
        var calls=screen.Methods.Concat(screen.NestedTypes.SelectMany(t=>t.Methods)).Where(m=>m.HasBody).SelectMany(m=>m.Body.Instructions).Select(i=>i.Operand).OfType<MethodReference>();
        Require(calls.Any(m=>m.Name=="CreateOrder")&&calls.Any(m=>m.Name=="CancelActiveRequest"),"ordinary buttons changed");
    }
    private static void VerifyCompiledInstaller()
    {
        using var asm=AssemblyDefinition.ReadAssembly(typeof(BuildingConfigurationProposal).Assembly.Location);
        const string ns="ONI_Together.Multiplayer.GameBridge.Native.Harmony.";
        Type actual=typeof(BuildingConfigurationProposal).Assembly.GetType(ns+"NativeReceptacleProposalIngress",true)!;
        Type validator=typeof(BuildingConfigurationProposal).Assembly.GetType(ns+"NativeHarmonyIngressValidator",true)!;
        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        foreach(var pair in new[]{("world.config.receptacle-order","CreateOrderPrefix"),("world.config.plantable-order","PlantableOrderPrefix"),("world.config.receptacle-cancel","CancelPrefix")})
        {
            var prefix=actual.GetMethod(pair.Item2,flags)!;
            Require((bool)validator.GetMethod("IsProposalPrefix",flags)!.Invoke(null,[prefix])!,"compiled classifier excludes "+pair.Item2);
            Require((bool)validator.GetMethod("IsExpectedIngressType",flags)!.Invoke(null,[pair.Item1,prefix])!,"wrong exact owner");
            foreach(string other in new[]{"world.config.receptacle-order","world.config.plantable-order","world.config.receptacle-cancel"}.Where(id=>id!=pair.Item1))
                Require(!(bool)validator.GetMethod("IsExpectedIngressType",flags)!.Invoke(null,[other,prefix])!,"prefix accepted another exact target");
        }
        var owner=asm.MainModule.GetType(ns+"NativeReceptacleProposalIngress");
        Require(owner.Methods.Single(m=>m.Name=="InstallProposal").Body.Instructions.Any(i=>i.Operand is MethodReference m&&m.Name=="RecordProposalPrefix"),"installer does not record prefix");
        var bootstrap=asm.MainModule.GetType(ns+"NativeHarmonyBootstrap").Methods.Single(m=>m.Name=="InstallPrepared");
        Require(bootstrap.Body.Instructions.Any(i=>i.Operand is MethodReference m&&m.DeclaringType.FullName==ns+"NativeReceptacleProposalIngress"&&m.Name=="Install"),"bootstrap does not install helper");
    }
    private static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
}
