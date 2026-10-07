using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.HeadlessTests;
internal static partial class NativeAssignmentProposalIngressRegressionTests
{
    internal static int RunCli(){try{Verify();Console.WriteLine("PASS assignment UI: real admission/codec/bridge/permit, native slot release, two peers and lifecycle effects");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
    internal static void Verify(){using var resolver=GameAssemblyResolver.Install();VerifyCore();}
    private static void VerifyCore(){
        string root=ModAssemblyFixture.RepositoryRoot();string Read(string p)=>File.ReadAllText(Path.Combine(root,p));
        string Methods(string source,string name)=>string.Join("\n",CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>m.Identifier.ValueText==name).Select(m=>m.ToString()));
        string Patched(string source,string name,string prefix)=>string.Join("\n",CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>m.Identifier.ValueText==name).Select(m=>{string body=m.ToString();string call=prefix;if(name=="Assign")call=m.ParameterList.Parameters.Count==1?"AssignDefaultPrefix":"AssignSlotPrefix";return body.Insert(body.IndexOf('{')+1," if(!NativeAssignmentProposalIngress."+call+"(this"+(name=="ChangeAssignment"?",new_identity":"")+"))return;");}));
        string nativeRoot="ONI_Together/Multiplayer/GameBridge/Native/";
        string port=Read(nativeRoot+"World/NativeWorldStateCommandPorts.cs");
        var apply=CSharpSyntaxTree.ParseText(port).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.ValueText=="Apply"&&m.ParameterList.Parameters[0].Type!.ToString()=="AssignmentCommit").ToString();
        string source=Fixture.Replace("/* ASSIGN */",Patched(NativeAssignable,"Assign","")).Replace("/* UNASSIGN */",Patched(NativeAssignable,"Unassign","UnassignPrefix"))
            .Replace("/* RESTORE */",Methods(NativeAssignable,"RestoreAssignee")+Methods(NativeAssignable,"GetSavedAssignee")+Methods(NativeAssignable,"GetSavedSlotInstance"))
            .Replace("/* OWNABLE */",Methods(NativeOwnable,"Assign")).Replace("/* SLOT */",Methods(NativeSlot,"Assign")+Methods(NativeSlot,"Unassign")+Methods(NativeSlot,"IsAssigned"))
            .Replace("/* UI */",Patched(NativeAssignableSideScreen,"ChangeAssignment","ChangePrefix"))
            .Replace("/* PORT */",apply+Methods(port,"ResolveAssignee")+Methods(port,"ResolveEntityAssignee")+Methods(port,"ResolveSlot")+Methods(port,"Execute")+Methods(port,"ExecuteAssignment"));
        var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(typeof(AssignmentProposal).Assembly.Location).Append(typeof(Harmony).Assembly.Location).Distinct().Select(p=>MetadataReference.CreateFromFile(p));
        var comp=CSharpCompilation.Create("AssignmentProbe_"+Guid.NewGuid(),new[]{source,Read(nativeRoot+"Harmony/NativeAssignmentProposalIngress.cs"),Read(nativeRoot+"Harmony/NativeProposalCausalKeys.cs")}.Select(s=>CSharpSyntaxTree.ParseText(s)),refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes=new MemoryStream();var result=comp.Emit(bytes);if(!result.Success)throw new InvalidOperationException(string.Join(";",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
        try{Assembly.Load(bytes.ToArray()).GetType("AssignmentProbe")!.GetMethod("Run")!.Invoke(null,null);}catch(TargetInvocationException e)when(e.InnerException!=null){throw new InvalidOperationException(e.InnerException.Message,e.InnerException);}
        string bootstrap=Read(nativeRoot+"Harmony/NativeHarmonyBootstrap.cs");if(!bootstrap.Contains("NativeAssignmentProposalIngress.Install(harmony, catalog);",StringComparison.Ordinal)||!bootstrap.Contains("worldIngress.Require(\"world.assignment.change\")",StringComparison.Ordinal))throw new InvalidOperationException("Assignment installed boundary missing");
    }
}
