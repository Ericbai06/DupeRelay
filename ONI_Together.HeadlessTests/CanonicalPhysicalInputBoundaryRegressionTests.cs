using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalPhysicalInputBoundaryRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string Read(string file) => File.ReadAllText(Path.Combine(root, file));
        var options = new CSharpParseOptions(preprocessorSymbols: ["OS_MAC"]);
        var tree = CSharpSyntaxTree.ParseText(Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"), options).GetRoot();
        string Method(string name) => tree.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name).ToString();
        string tick = SourceCommentBlanking.Uncommented(Method("SimEveryTickPrefix"));
        Require(tick.IndexOf("SeedCanonicalRandom(NativeFrameSubStep)", StringComparison.Ordinal)
            < tick.IndexOf("DriveCanonicalCellChanges()", StringComparison.Ordinal), "cell callbacks precede the canonical seed");
        string boundary = Method("RefreshCanonicalEnvironmentPrefix");
        Require(boundary.IndexOf("WaitBeforeSubmission()", StringComparison.Ordinal)
            < boundary.IndexOf("sunlight.UpdateSunlightIntensity()", StringComparison.Ordinal), "region refresh precedes the native wait");
        string wiring = Read("Harmony/NativeHarmonyBootstrap.cs");
        Require(wiring.Contains("catalog.Get(\"cell-change.update\")", StringComparison.Ordinal)
            && wiring.Contains("Method(nameof(ReverseCellChangeUpdate))", StringComparison.Ordinal), "original callback pump is not bound");

        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Runtime.InteropServices;
            using System.Threading.Tasks;
            public class Singleton<T> { public static T Instance; }
            public class CellChangeMonitor {
                public int Position, Published=-1; public bool Fail;
                public readonly List<int> Messages=new();
                public void Pump() {
                    if(Fail)throw new ApplicationException("callback failed");
                    if(Position!=Published){Published=Position;Messages.Add(Position);}
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public class CanonicalSessionWindow { public static bool IsOpen; }
                public class CanonicalNativeSeedMac {
                    public static byte[] ReadMemory(IntPtr p,int n){var b=new byte[n];Marshal.Copy(p,b,0,n);return b;}
                }
                public static class Probe {
                    static void Require(bool value){if(!value)throw new Exception("physical input boundary failed");}
            """ + Method("CanonicalCellChangePrefix") + Method("DriveCanonicalCellChanges") + """
                    static void ReverseCellChangeUpdate(CellChangeMonitor monitor) {
                        Require(CanonicalSubStepWindow.IsDriving);monitor.Pump();
                    }
                    static string RunRenderSchedule(int renderCount) {
                        var monitor=new CellChangeMonitor();Singleton<CellChangeMonitor>.Instance=monitor;
                        CanonicalSessionWindow.IsOpen=true;
                        for(int tick=0;tick<12;tick++) {
                            for(int render=0;render<renderCount;render++)
                                if(CanonicalCellChangePrefix())monitor.Pump();
                            DriveCanonicalCellChanges();
                            Require(!CanonicalSubStepWindow.IsDriving);
                            monitor.Position=tick+1;
                        }
                        return string.Join(",",monitor.Messages);
                    }
                    public static void Run() {
                        Require(RunRenderSchedule(0)==RunRenderSchedule(9));
                        Require(RunRenderSchedule(1)=="0,1,2,3,4,5,6,7,8,9,10,11");
                        Singleton<CellChangeMonitor>.Instance.Fail=true;
                        try {DriveCanonicalCellChanges();throw new Exception("failure swallowed");}
                        catch(ApplicationException) {Require(!CanonicalSubStepWindow.IsDriving);}
                        CanonicalSessionWindow.IsOpen=false;Require(CanonicalCellChangePrefix());
                    }
            #if OS_MAC
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_mutex_init")] static extern int InitMutex(IntPtr p,IntPtr attr);
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_cond_init")] static extern int InitCond(IntPtr p,IntPtr attr);
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_mutex_lock")] static extern int Lock(IntPtr p);
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_mutex_trylock")] static extern int TryLock(IntPtr p);
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_mutex_unlock")] static extern int Unlock(IntPtr p);
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_cond_signal")] static extern int Signal(IntPtr p);
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_mutex_destroy")] static extern int DestroyMutex(IntPtr p);
                    [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="pthread_cond_destroy")] static extern int DestroyCond(IntPtr p);
                    public static void RunNative() {
                        IntPtr sync=Marshal.AllocHGlobal(0xf8),mutex=IntPtr.Add(sync,0x18),cond=IntPtr.Add(sync,0x58);
                        Marshal.Copy(new byte[0xf8],0,sync,0xf8);
                        Require(InitMutex(mutex,IntPtr.Zero)==0 && InitCond(cond,IntPtr.Zero)==0);
                        Marshal.WriteInt64(sync,0,123);Marshal.WriteInt64(sync,8,456);Marshal.WriteByte(sync,0x11,1);
                        Task waiter=null;
                        try {
                            waiter=Task.Run(()=>CanonicalNativeFrameBoundaryMac.WaitForReady(sync));
                            bool returnedBeforeReady=waiter.Wait(50);
                            Require(Lock(mutex)==0);Marshal.WriteByte(sync,0x10,1);Require(Signal(cond)==0 && Unlock(mutex)==0);
                            Require(waiter.Wait(2000) && !returnedBeforeReady);
                            // No buffer exchange or ready reset: the original GameSync still owns both.
                            Require(Marshal.ReadInt64(sync,0)==123 && Marshal.ReadInt64(sync,8)==456 && Marshal.ReadByte(sync,0x10)==1);
                            CanonicalNativeFrameBoundaryMac.WaitForReady(sync);
                            int calls=0;
                            CanonicalNativeFrameBoundaryMac.ExecuteWhenReady(sync,()=> {
                                Require(Marshal.ReadByte(sync,0x10)==1);
                                Require(TryLock(mutex)!=0); // callback owns the same worker boundary mutex
                                calls++;
                            });
                            Require(calls==1 && Marshal.ReadInt64(sync,0)==123
                                && Marshal.ReadInt64(sync,8)==456 && Marshal.ReadByte(sync,0x10)==1);
                            try {CanonicalNativeFrameBoundaryMac.ExecuteWhenReady(sync,()=>throw new ApplicationException("repair failed"));
                                throw new Exception("repair failure swallowed");}
                            catch(ApplicationException) { }
                            Require(Lock(mutex)==0 && Unlock(mutex)==0); // callback failure also releases the lock
                            Marshal.WriteByte(sync,0x11,0);
                            try {CanonicalNativeFrameBoundaryMac.WaitForReady(sync);throw new Exception("uninitialized accepted");}
                            catch(InvalidOperationException) { }
                            Require(Lock(mutex)==0 && Unlock(mutex)==0); // failure released the native lock
                        } finally {
                            if(waiter!=null && !waiter.IsCompleted) {
                                Lock(mutex);Marshal.WriteByte(sync,0x10,1);Signal(cond);Unlock(mutex);waiter.Wait(2000);
                            }
                            DestroyCond(cond);DestroyMutex(mutex);Marshal.FreeHGlobal(sync);
                        }
                    }
            #endif
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("PhysicalBoundary_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalSubStepWindow.cs"), options),
                CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalNativeFrameBoundaryMac.cs"), options),
                CSharpSyntaxTree.ParseText(fixture, options)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Require(result.Success, string.Join("; ", result.Diagnostics));
        Type probe = Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!;
        probe.GetMethod("Run")!.Invoke(null, null);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) probe.GetMethod("RunNative")!.Invoke(null, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
