using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.HeadlessTests;
internal static partial class NativeDuplicantPolicyApiRegressionTests
{
    internal static int RunCli(){try{Verify();Console.WriteLine("PASS management API uses real canonical bridge/planner/codec and native schedule execution without speculative local writes");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
    internal static void Verify(){
        using var resolver=GameAssemblyResolver.Install();
        string root=Path.Combine(ModAssemblyFixture.RepositoryRoot(),"ONI_Together/Multiplayer/GameBridge/Native");
        string Read(string p)=>File.ReadAllText(Path.Combine(root,p));
        var social=CSharpSyntaxTree.ParseText(Read("Harmony/NativeSocialProposalIngress.cs")).GetRoot();
        string[] names={"Encode","EncodeAssignment","RequireScheduleIndex","ResolveScheduleIndex","NextCausalKey","TryGetSocialRuntime"};
        string methods=string.Join("\n",social.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>names.Contains(m.Identifier.ValueText)));
        string fields=string.Join("\n",social.DescendantNodes().OfType<FieldDeclarationSyntax>().Where(f=>f.Declaration.Variables.Any(v=>new[]{"ScheduleAddCodec","ScheduleDeleteCodec","ScheduleBlockCodec","ScheduleDetailsCodec","ScheduleRowCodec","ScheduleAssignmentCodec","ConsumableMinionCodec"}.Contains(v.Identifier.ValueText))));
        var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p=>!p.EndsWith("ONI_Together.dll",StringComparison.OrdinalIgnoreCase)).Append(typeof(ScheduleBlockProposal).Assembly.Location).Distinct().Select(p=>MetadataReference.CreateFromFile(p));
        string fixture=Fixture.Replace("/* HELPERS */",fields+methods,StringComparison.Ordinal);
        var compilation=CSharpCompilation.Create("DupePolicyApi_"+Guid.NewGuid(),new[]{fixture,Read("Harmony/NativeDuplicantPolicyApi.cs"),Read("Harmony/NativeProposalCausalKeys.cs"),Read("Social/NativeScheduleNativePort.cs")}.Select(s=>CSharpSyntaxTree.ParseText(s)),refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes=new MemoryStream();var emitted=compilation.Emit(bytes);if(!emitted.Success)throw new InvalidOperationException(string.Join(";",emitted.Diagnostics.Where(x=>x.Severity==DiagnosticSeverity.Error)));
        try{Assembly.Load(bytes.ToArray()).GetType("DupePolicyProbe")!.GetMethod("Run")!.Invoke(null,null);}catch(TargetInvocationException e)when(e.InnerException!=null){throw new InvalidOperationException(e.InnerException.Message,e.InnerException);}
    }
}
