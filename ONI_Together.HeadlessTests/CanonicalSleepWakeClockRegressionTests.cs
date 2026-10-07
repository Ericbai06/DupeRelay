using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalSleepWakeClockRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS sleep wake deadlines preserve their clock domain");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL sleep wake clock: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyClockBehavior();
        VerifyInstallContract(ModAssemblyFixture.RepositoryRoot());
        VerifyInstalledGameIl();
    }

    private static void VerifyClockBehavior()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string clockPath = Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalSleepWakeClock.cs");
        var compilation = CSharpCompilation.Create("CanonicalSleepWakeClock_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(File.ReadAllText(clockPath)),
                CSharpSyntaxTree.ParseText(Fixture) },
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "production sleep clock failed to compile: "
            + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
    }

    private static void VerifyInstallContract(string root)
    {
        string catalog = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        string manifest = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        string bootstrap = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs"));
        string patch = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeSleepableWakeClockPatch.cs"));
        Require(catalog.Contains("sleepable.on-work-tick", StringComparison.Ordinal)
            && catalog.Contains("Signature<Sleepable>(\"OnWorkTick\", typeof(bool), false,",
                StringComparison.Ordinal),
            "Sleepable.OnWorkTick is absent from the exact native ABI catalog");
        Require(manifest.Contains("ExpectedInfrastructureTargetCount = 90",
                StringComparison.Ordinal)
            && manifest.Contains("sleepable.on-work-tick", StringComparison.Ordinal),
            "the fail-closed native ABI inventory does not include Sleepable.OnWorkTick");
        Require(bootstrap.Contains("NativeSleepableWakeClockPatch.Install(harmony,",
                StringComparison.Ordinal)
            && bootstrap.Contains("catalog.Get(\"sleepable.on-work-tick\")",
                StringComparison.Ordinal),
            "the canonical sleep wake-clock patch is not installed from its catalog entry");
        Require(patch.Contains("CanonicalSleepWakeClock.Read", StringComparison.Ordinal)
            && patch.Contains("CanonicalSleepWakeClock.Stamp", StringComparison.Ordinal)
            && patch.Contains("timeReads != 2", StringComparison.Ordinal)
            && patch.Contains("randomReads != 1", StringComparison.Ordinal),
            "the transpiler no longer validates and replaces both paired Time.time reads");
    }

    private static void VerifyInstalledGameIl()
    {
        using AssemblyDefinition game = AssemblyDefinition.ReadAssembly(Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        TypeDefinition sleepable = game.MainModule.Types.Single(type => type.Name == "Sleepable");
        MethodDefinition method = sleepable.Methods.Single(candidate =>
            candidate.Name == "OnWorkTick" && candidate.Parameters.Count == 2);
        Instruction[] instructions = method.Body.Instructions.ToArray();
        int timeReads = instructions.Count(instruction => instruction.Operand is MethodReference target
            && target.DeclaringType.FullName == "UnityEngine.Time" && target.Name == "get_time");
        int randomReads = instructions.Count(instruction => instruction.Operand is MethodReference target
            && target.DeclaringType.FullName == "UnityEngine.Random" && target.Name == "get_value");
        int wakeReads = instructions.Count(instruction => instruction.OpCode == OpCodes.Ldfld
            && instruction.Operand is FieldReference field && field.Name == "wakeTime");
        int wakeWrites = instructions.Count(instruction => instruction.OpCode == OpCodes.Stfld
            && instruction.Operand is FieldReference field && field.Name == "wakeTime");
        Require(method.ReturnType.FullName == "System.Boolean"
            && method.Parameters[0].ParameterType.FullName == "WorkerBase"
            && method.Parameters[1].ParameterType.FullName == "System.Single"
            && timeReads == 2 && randomReads == 1 && wakeReads == 1 && wakeWrites == 1,
            "installed Sleepable.OnWorkTick no longer has the validated two-read randomized wake deadline");
        int firstTime = Array.FindIndex(instructions, instruction => instruction.Operand is MethodReference target
            && target.DeclaringType.FullName == "UnityEngine.Time" && target.Name == "get_time");
        int random = Array.FindIndex(instructions, instruction => instruction.Operand is MethodReference target
            && target.DeclaringType.FullName == "UnityEngine.Random" && target.Name == "get_value");
        int lastTime = Array.FindLastIndex(instructions, instruction => instruction.Operand is MethodReference target
            && target.DeclaringType.FullName == "UnityEngine.Time" && target.Name == "get_time");
        Require(firstTime >= 0 && random > lastTime,
            "Sleepable wake-stamp IL order changed; recheck the read/stamp replacement order");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string Fixture = """
        using System;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        public sealed class Sleepable { public float wakeTime; }
        namespace UnityEngine { public static class Time { public static float time; } }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            internal static class CanonicalSessionWindow { internal static bool IsOpen; }
            internal static class CanonicalWallClock {
                internal const float Unavailable=float.NegativeInfinity;
                internal static float Now=Unavailable;
                internal static bool IsReading(float value)=>value>=0f;
            }
        }
        public static class Probe {
            private static void Check(bool value,string message){if(!value)throw new Exception(message);}
            public static void Run(){
                CanonicalSessionWindow.IsOpen=false;CanonicalWallClock.Now=100f;UnityEngine.Time.time=10f;
                var local=new Sleepable();
                Check(CanonicalSleepWakeClock.Stamp(local)==10f,"single-player stamp changed clock");
                local.wakeTime=12f;CanonicalSessionWindow.IsOpen=true;CanonicalWallClock.Now=101f;UnityEngine.Time.time=11f;
                Check(CanonicalSleepWakeClock.Read(local)==11f,"session edge changed an existing Unity-domain timer");

                CanonicalWallClock.Now=200f;UnityEngine.Time.time=900f;var shared=new Sleepable();
                Check(CanonicalSleepWakeClock.Stamp(shared)==200f,"multiplayer timer did not stamp GameClock");
                shared.wakeTime=202.5f;UnityEngine.Time.time=1200f;CanonicalWallClock.Now=201.25f;
                Check(CanonicalSleepWakeClock.Read(shared)==201.25f,"multiplayer wait read Unity time");
                CanonicalSessionWindow.IsOpen=false;CanonicalWallClock.Now=202.5f;
                Check(CanonicalSleepWakeClock.Read(shared)==202.5f,"session edge changed an existing GameClock-domain timer");

                CanonicalSessionWindow.IsOpen=true;CanonicalWallClock.Now=CanonicalWallClock.Unavailable;
                var loading=new Sleepable();
                Check(CanonicalSleepWakeClock.Stamp(loading)==0f,"unavailable GameClock stamp was not relative");
                loading.wakeTime=2.5f;
                Check(float.IsNegativeInfinity(CanonicalSleepWakeClock.Read(loading)),"timer advanced without GameClock");
                Check(loading.wakeTime==2.5f,"unavailable clock consumed its relative delay");
                CanonicalWallClock.Now=300f;
                Check(CanonicalSleepWakeClock.Read(loading)==300f && loading.wakeTime==302.5f,
                    "relative delay was not armed from the first canonical reading");
                CanonicalWallClock.Now=302.499f;
                Check(CanonicalSleepWakeClock.Read(loading)<=loading.wakeTime,"wake deadline fired early");
                CanonicalWallClock.Now=302.501f;
                Check(CanonicalSleepWakeClock.Read(loading)>loading.wakeTime,"wake deadline did not fire when due");
            }
        }
        """;
}
