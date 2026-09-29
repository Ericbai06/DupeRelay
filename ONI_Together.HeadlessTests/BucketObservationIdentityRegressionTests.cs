using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class BucketObservationIdentityRegressionTests
{
    internal static void Verify()
    {
        string path = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/DebugTools/AgentControl/AgentBucketLayoutQuery.cs");
        SyntaxNode tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path),
            new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])).GetRoot();
        string Method(string name) => tree.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name).ToString();
        string source = "using System; using System.Linq; using System.Collections.Generic;"
            + "public class StateMachineUpdater { public class BaseUpdateBucket { public string origin; } }"
            + "public class StateMachine { public class BaseState { public string name; public List<UpdateAction> updateActions; }"
            + "public struct UpdateAction { public int updateTableIdx; public StateMachineUpdater.BaseUpdateBucket[] buckets; }"
            + "public List<BaseState> states=new List<BaseState>(); public string[] GetStateNames()=>states.Select(s=>s.name).ToArray();"
            + "public BaseState GetState(string name)=>states.Single(s=>s.name==name); }"
            + "public static class Probe {"
            + Method("FindStateBucketOrigin") + Method("OrderOrdinalRows") + Method("FormatDispatchOrder")
            + Method("OrdinalBucketKeys")
            + "private static string SlotRow(StateMachineUpdater.BaseUpdateBucket bucket)=>\"Transition|Instance@17\";"
            + "private static string StateBucketOrigin(StateMachineUpdater.BaseUpdateBucket bucket)=>bucket.origin;"
            + """
                private static void Check(bool value) { if(!value) throw new Exception("bucket identity fixture failed"); }
                public static void Run() {
                    var fresh=new StateMachineUpdater.BaseUpdateBucket();
                    var stale=new StateMachineUpdater.BaseUpdateBucket();
                    var machine=new StateMachine();
                    fresh.origin="|state=root.drown/action=0/bucket=0";
                    stale.origin="|state=root.drown_pst/action=0/bucket=0";
                    Check(OrdinalBucketKeys(new[]{fresh})[fresh]
                        ==OrdinalBucketKeys(new[]{fresh,stale})[fresh]);
                    machine.states.Add(new StateMachine.BaseState { name="Fresh", updateActions=new List<StateMachine.UpdateAction> {
                        new StateMachine.UpdateAction {updateTableIdx=999,buckets=new[] {new StateMachineUpdater.BaseUpdateBucket()}},
                        new StateMachine.UpdateAction {updateTableIdx=1000,buckets=new[] {fresh}} }});
                    machine.states.Add(new StateMachine.BaseState { name="Stale", updateActions=new List<StateMachine.UpdateAction> {
                        new StateMachine.UpdateAction {updateTableIdx=8000,buckets=new[] {stale}} }});
                    string f="Rot|Rottable+Instance@2"+FindStateBucketOrigin(machine,fresh);
                    string s="Rot|Rottable+Instance@2"+FindStateBucketOrigin(machine,stale);
                    Check(f.EndsWith("|state=Fresh/action=1/bucket=0")
                        && s.EndsWith("|state=Stale/action=0/bucket=0") && f!=s);
                    var a=new KeyValuePair<string,List<string>>(f,new List<string>{"75239","79212"});
                    var b=new KeyValuePair<string,List<string>>(s,new List<string>{"32685","35224","42993"});
                    string first=string.Join("\n",OrderOrdinalRows(new[]{a,b}));
                    Check(first==string.Join("\n",OrderOrdinalRows(new[]{b,a})));
                    string dispatch=string.Join("\n",FormatDispatchOrder(new[]{
                        new KeyValuePair<int,string>(2,f),new KeyValuePair<int,string>(2,s)}));
                    Check(dispatch!=string.Join("\n",FormatDispatchOrder(new[]{
                        new KeyValuePair<int,string>(2,s),new KeyValuePair<int,string>(2,f)})));
                    a.Value.Reverse();
                    Check(first!=string.Join("\n",OrderOrdinalRows(new[]{a,b})));
                    // Unresolved duplicate identities remain explicitly marked,
                    // but a reporting sort must not randomly permute the blocks.
                    var x=new KeyValuePair<string,List<string>>("Rot|state=unresolved",new List<string>{"1","2"});
                    var y=new KeyValuePair<string,List<string>>("Rot|state=unresolved",new List<string>{"3"});
                    Check(string.Join("\n",OrderOrdinalRows(new[]{x,y}))
                        ==string.Join("\n",OrderOrdinalRows(new[]{y,x})));
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("BucketIdentity_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)], trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException("bucket identity extraction failed: "
            + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
    }
}
