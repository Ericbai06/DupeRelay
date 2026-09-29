using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalPresentationCallbackRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        var bootstrap = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"))).GetRoot();
        string prefix = bootstrap.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalPresentationTickDrawPrefix").ToString();
        string finalizer = bootstrap.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalAnimEventDrawFinalizer").ToString();
        string fixture = """
            using System;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            namespace UnityEngine {
                public static class Random {
                    public struct State {public int Value;}
                    public static State state;
                    public static int Draw(){CanonicalDrawCount.Note();int value=state.Value;state=new State{Value=value+1};return value;}
                    public static float FloatDraw(){float value=state.Value/1000f;state=new State{Value=state.Value+1};return value;}
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class CanonicalSubStepWindow {public static bool IsDriving;}
                public static class Probe {
                    class Simulation {public bool IsExecutingCanonicalTick;}
                    class Runtime {public Simulation Simulation=new();}
                    static Runtime _runtime=new();
            """ + prefix + finalizer + """
                    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                    static int Presentation(int draws,bool nested=false,bool fail=false){
                        CanonicalPresentationTickDrawPrefix(out bool state);
                        try{
                            int result=-1;
                            for(int i=0;i<draws;i++)result=UnityEngine.Random.Draw();
                            if(nested){bool inner=CanonicalPresentationDrawBracket.TryEnter();
                                try{UnityEngine.Random.Draw();}finally{CanonicalAnimEventDrawFinalizer(inner);}}
                            if(fail)throw new ApplicationException("voice or FX failed");
                            return result;
                        }finally{CanonicalAnimEventDrawFinalizer(state);}
                    }
                    public static void Run(){
                        // Float Range bypasses the integer draw counter: the negative
                        // control has equal counts but shifted gameplay randomness.
                        CanonicalSubStepWindow.IsDriving=true;CanonicalDrawCount.Take();
                        UnityEngine.Random.state=new UnityEngine.Random.State{Value=400};
                        UnityEngine.Random.FloatDraw();
                        Check(CanonicalDrawCount.Take()==0 && UnityEngine.Random.state.Value==401,"float negative control must evade integer counting");
                        foreach(int blinkCompletions in new[]{0,1,3,9}){
                            UnityEngine.Random.state=new UnityEngine.Random.State{Value=400};
                            _runtime.Simulation.IsExecutingCanonicalTick=true;
                            for(int i=0;i<blinkCompletions;i++){
                                CanonicalPresentationTickDrawPrefix(out bool entered);
                                try{Check(UnityEngine.Random.FloatDraw()==0.4f,"blink timer result changed");}
                                finally{CanonicalAnimEventDrawFinalizer(entered);}
                            }
                            Check(UnityEngine.Random.state.Value==400 && CanonicalDrawCount.Take()==0,"render-dependent blink completion shifted gameplay state");
                        }
                        foreach(bool substep in new[]{false,true})foreach(int cosmeticCalls in new[]{0,1,2,8}){
                            CanonicalPresentationDrawBracket.Reset();CanonicalDrawCount.Take();
                            CanonicalSubStepWindow.IsDriving=substep;_runtime.Simulation.IsExecutingCanonicalTick=true;
                            UnityEngine.Random.state=new UnityEngine.Random.State{Value=100};
                            for(int call=0;call<cosmeticCalls;call++)Check(Presentation(call%2+1)==100+call%2,"original cosmetic return value changed");
                            Check(UnityEngine.Random.Draw()==100,"cosmetic calls shifted the next gameplay draw");
                            Check(CanonicalDrawCount.Take()==(substep?1:0),"cosmetic draws polluted the observed count");
                        }
                        UnityEngine.Random.state=new UnityEngine.Random.State{Value=700};CanonicalSubStepWindow.IsDriving=true;
                        Check(Presentation(2,true)==701 && UnityEngine.Random.state.Value==700,"nested audio bracket did not restore the outer stream");
                        try{Presentation(2,true,true);}catch(ApplicationException){}
                        Check(UnityEngine.Random.state.Value==700 && !CanonicalPresentationDrawBracket.IsBracketed,"throwing callback leaked its draw state");
                        _runtime.Simulation.IsExecutingCanonicalTick=false;CanonicalSubStepWindow.IsDriving=false;
                        Check(Presentation(2)==701 && UnityEngine.Random.state.Value==702,"ordinary rendering was rewound");
                    }
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("PresentationCallbacks_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalPresentationDrawBracket.cs"))),
             CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalDrawCount.cs"))),
             CSharpSyntaxTree.ParseText(fixture)], trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null,null);
    }
}
