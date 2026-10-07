using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.World;
namespace ONI_Together.HeadlessTests;
internal static partial class NativeBuildingEnabledPolicyRegressionTests
{
 internal static int RunCli(){try{Verify();Console.WriteLine("PASS building enabled full UI boundary, real bridge/codec/planner/execution, absolute ordered intents and native completion");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 internal static void Verify(){
  using var resolver=GameAssemblyResolver.Install();VerifyCore();
 }
 private static void VerifyCore(){string root=ModAssemblyFixture.RepositoryRoot();
  string Read(string p)=>File.ReadAllText(Path.Combine(root,p));
  string native=NativeButtonSource;
  var parsed=CSharpSyntaxTree.ParseText(native).GetRoot();string Method(string name)=>parsed.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.ValueText==name).ToString();
  string menu=Method("OnMenuToggle");int brace=menu.IndexOf('{');menu=menu.Insert(brace+1," if (!NativeBuildingEnabledPolicyApi.MenuPrefix(this)) return;");
  var handlers=CSharpSyntaxTree.ParseText(Read("ONI_Together/Multiplayer/GameBridge/Native/World/NativeBuildingConfigurationHandlers.cs")).GetRoot();
  var apply=handlers.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.ValueText=="Apply");
  string route=apply.Body!.Statements.OfType<IfStatementSyntax>().Single(i=>i.Condition.ToString()=="""Matches(commit.ConfigurationId, "QueueToggleable")""").ToString();
  string fixture=Fixture.Replace("/* ACTUAL_APPLY_ROUTE */",route).Replace("/* NATIVE_MENU */",menu).Replace("/* NATIVE_ON_TOGGLE */",Method("OnToggle")).Replace("/* NATIVE_HANDLE */",Method("HandleToggle"));
  var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(typeof(BuildingConfigurationProposal).Assembly.Location).Append(typeof(Harmony).Assembly.Location).Distinct().Select(p=>MetadataReference.CreateFromFile(p));
  var comp=CSharpCompilation.Create("BuildingEnabled_"+Guid.NewGuid(),new[]{fixture,Read("ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeBuildingEnabledPolicyApi.cs"),Read("ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeProposalCausalKeys.cs"),Read("ONI_Together/Multiplayer/GameBridge/Native/World/NativeBuildingConfigurationAdmissionPort.cs")}.Select(s=>CSharpSyntaxTree.ParseText(s,new CSharpParseOptions(preprocessorSymbols:new[]{"DEBUG"}))),refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
  using var bytes=new MemoryStream();var result=comp.Emit(bytes);if(!result.Success)throw new InvalidOperationException(string.Join(";",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
  try{Assembly.Load(bytes.ToArray()).GetType("BuildingEnabledProbe")!.GetMethod("Run")!.Invoke(null,null);}catch(TargetInvocationException e)when(e.InnerException!=null){throw new InvalidOperationException(e.InnerException.Message,e.InnerException);}
  var helper=typeof(BuildingConfigurationProposal).Assembly.GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeBuildingEnabledPolicyApi",true)!;
  Type button=Type.GetType("BuildingEnabledButton, Assembly-CSharp",true)!;
  foreach(var name in new[]{"OnMenuToggle","OnSpawn"}){var method=button.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)!;helper.GetMethod("Validate",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,new object[]{method,PatchProcessor.GetOriginalInstructions(method),name=="OnSpawn"});}
  VerifyTargetDiagnostics(root);
  VerifyInitialIdentityLoad(root);
 }
}
