using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalElementChunkRegistrationRegressionTests
{
    internal static void Verify()
    {
        string source = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalElementChunkRegistration.cs");
        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            public enum SimHashes { Oxygen, Iron }
            public class KPrefabID { public int InstanceID; public bool conflicted; }
            public class KPrefabIDTracker {
                public static KPrefabIDTracker singleton=new(); public static KPrefabIDTracker Get()=>singleton;
                public Dictionary<int,KPrefabID> entries=new();
                public KPrefabID GetInstance(int id)=>entries.TryGetValue(id,out var p)?p:null;
            }
            public class SimTemperatureTransfer {
                public KPrefabID prefab; public float liveTemperature;
                public T GetComponent<T>() where T:class => prefab as T;
            }
            public class HandleVector<T> { public struct Handle { public int index; } }
            public class Game {
                public static Game Instance=new();
                public struct ComplexCallbackInfo<T> {public object callbackData;}
                public class Manager {
                    public Dictionary<int,ComplexCallbackInfo<int>> entries=new();
                    public ComplexCallbackInfo<int> GetItem(HandleVector<ComplexCallbackInfo<int>>.Handle h)=>entries[h.index];
                }
                public Manager simComponentCallbackManager=new();
            }
            public static class SimMessages {
                public record Sent(int Id,int Cell,SimHashes Element,float Mass,float Temperature,float Surface,float Thickness,float Ground,int Callback);
                public static List<Sent> sent=new(); public static bool fail;
                public static void AddElementChunk(int gameCell,SimHashes element,float mass,float temperature,
                    float surface_area,float thickness,float ground_transfer_scale,int cb_handle) {
                    if(!CanonicalElementChunkRegistration.Prefix(gameCell,element,mass,temperature,surface_area,thickness,ground_transfer_scale,cb_handle))return;
                    if(fail)throw new ApplicationException("native send failed");
                    var owner=(SimTemperatureTransfer)Game.Instance.simComponentCallbackManager.entries[cb_handle].callbackData;
                    sent.Add(new(owner.prefab.InstanceID,gameCell,element,mass,temperature,surface_area,thickness,ground_transfer_scale,cb_handle));
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class CanonicalSessionWindow {public static bool IsOpen;}
                public static class LoadedPrefabIdentity {
                    public static bool TryGetSavedId(KPrefabID p,out int id){id=p.InstanceID;return false;}
                    public static void Validate(KPrefabID p,int id){}
                }
                public static class Probe {
                    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                    static SimTemperatureTransfer Owner(int id,int cb) {
                        var p=new KPrefabID{InstanceID=id};KPrefabIDTracker.Get().entries[id]=p;
                        var o=new SimTemperatureTransfer{prefab=p};
                        Game.Instance.simComponentCallbackManager.entries[cb]=new Game.ComplexCallbackInfo<int>{callbackData=o};return o;
                    }
                    static void Send(int cb,float temperature=301.25f)=>SimMessages.AddElementChunk(234,SimHashes.Iron,3.5f,temperature,10f,0.01f,-0f,cb);
                    static int[] Order(bool reverse) {
                        CanonicalElementChunkRegistration.ResetWorld();SimMessages.sent.Clear();CanonicalSessionWindow.IsOpen=true;
                        Owner(124,reverse?88:1);Owner(2622,reverse?17:2);
                        if(reverse){Send(17);Send(88);}else{Send(1);Send(2);}
                        Check(SimMessages.sent.Count==0,"registration escaped its frame batch");
                        CanonicalElementChunkRegistration.Flush();
                        return SimMessages.sent.Select(s=>s.Id).ToArray();
                    }
                    public static void Run() {
                        Check(Order(false).SequenceEqual(Order(true)),"spawn/callback allocation order leaked into native registration order");
                        Check(SimMessages.sent.Select(s=>s.Callback).SequenceEqual(new[]{88,17}),"callback handle was reassigned");
                        SimMessages.sent.Clear();var a=Owner(14,3);Send(3,302.5f);a.liveTemperature=900;
                        Send(3,299.25f);CanonicalSessionWindow.IsOpen=false;CanonicalElementChunkRegistration.Flush();
                        Check(SimMessages.sent.Select(s=>s.Temperature).SequenceEqual(new[]{302.5f,299.25f}),"captured values or repeat registration order changed");
                        Check(SimMessages.sent.All(s=>s.Cell==234 && s.Element==SimHashes.Iron && s.Mass==3.5f
                            && s.Surface==10f && s.Thickness==0.01f && BitConverter.SingleToInt32Bits(s.Ground)==int.MinValue),"payload bits changed");
                        SimMessages.sent.Clear();Send(3);Check(SimMessages.sent.Count==1,"single-player registration was deferred");
                        CanonicalSessionWindow.IsOpen=true;SimMessages.sent.Clear();Send(3);CanonicalElementChunkRegistration.ResetWorld();
                        CanonicalElementChunkRegistration.Flush();Check(SimMessages.sent.Count==0,"old world registration survived cleanup");
                        Send(3);Owner(14,4);bool duplicate=false;
                        try{Send(4);}catch(InvalidOperationException){duplicate=true;}
                        Check(duplicate,"distinct objects with the same identity were accepted");CanonicalElementChunkRegistration.ResetWorld();
                        var bad=Owner(20,5);bad.prefab.conflicted=true;bool invalid=false;
                        try{Send(5);}catch(InvalidOperationException){invalid=true;}Check(invalid,"conflicted identity accepted");
                        Owner(30,6);Send(6);SimMessages.fail=true;
                        try{CanonicalElementChunkRegistration.Flush();}catch(ApplicationException){}
                        SimMessages.fail=false;SimMessages.sent.Clear();Send(6);
                        Check(SimMessages.sent.Count==0,"failed flush left bypass enabled");
                        CanonicalElementChunkRegistration.Flush();Check(SimMessages.sent.Count==1,"failed batch was replayed or lost next batch");
                    }
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("ChunkRegistration_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(source)), CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null, null);
    }
}
