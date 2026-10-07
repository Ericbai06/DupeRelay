using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeOxygenAirTimerRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS native oxygen air timer paired clocks, pause and load rearm"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL native oxygen air timer: " + error); return 1; }
    }

    internal static void Verify()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string managed = ModAssemblyFixture.ResolveGameLibs();
        VerifyNativeIl(managed);
        string[] sources = {
            File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalWallClock.cs")),
            File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalOxygenAirTimer.cs")),
            File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeOxygenAirTimerPatch.cs")),
            Fixture
        };
        string bootstrap = File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs"));
        Require(bootstrap.Contains("NativeOxygenAirTimerPatch.Install(harmony, catalog.Get(\"oxygen.sim-200ms\"))", StringComparison.Ordinal),
            "oxygen clock must be installed through its exact production target");
        Require(!sources[1].Contains("Time.time", StringComparison.Ordinal) && !sources[1].Contains("CanonicalSessionWindow", StringComparison.Ordinal)
            && !sources[2].Contains("#if DEBUG", StringComparison.Ordinal), "oxygen clock cannot mix a wall-clock domain or depend on Debug");
        var compilation = CSharpCompilation.Create("OxygenAirClock_" + Guid.NewGuid(), sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Append(Path.Combine(managed, "0Harmony.dll")).Distinct().Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "production oxygen clock fixture did not compile: " + string.Join("; ", result.Diagnostics));
        using var resolver = GameAssemblyResolver.Install();
        try { Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }

    private static void VerifyNativeIl(string managed)
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp.dll"));
        using var firstpass = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp-firstpass.dll"));
        TypeDefinition breather = game.MainModule.Types.Single(type => type.FullName == "OxygenBreather");
        FieldDefinition timerField = breather.Fields.Single(field => field.Name == "hasAirTimer");
        FieldDefinition airField = breather.Fields.Single(field => field.Name == "hasAir");
        Require(timerField.IsPrivate && timerField.FieldType.FullName == "Timer" && !Serialized(timerField)
            && airField.IsPrivate && !Serialized(airField), "native air timer and hasAir must remain load-created runtime state");
        MethodDefinition ctor = breather.Methods.Single(method => method.IsConstructor && !method.IsStatic);
        var init = ctor.Body.Instructions.ToList();
        int newTimer = init.FindIndex(instruction => instruction.Operand is MethodReference call && call.DeclaringType.FullName == "Timer" && call.Name == ".ctor");
        int trueAir = init.FindIndex(instruction => instruction.OpCode == OpCodes.Stfld && instruction.Operand is FieldReference field && field.Name == "hasAir");
        Require(newTimer >= 0 && init[newTimer + 1].Operand is FieldReference timerStore && timerStore.Name == "hasAirTimer"
            && trueAir > 0 && init[trueAir - 1].OpCode == OpCodes.Ldc_I4_1, "native load constructor must create a fresh timer with hasAir=true");
        MethodDefinition sim = breather.Methods.Single(method => method.Name == "Sim200ms" && method.Parameters.Count == 1);
        Require(sim.Parameters[0].ParameterType.FullName == "System.Single", "native oxygen tick signature changed");
        var body = sim.Body.Instructions.ToList();
        foreach (string name in new[] { "Start", "TryStop", "Stop" })
        {
            int[] sites = body.Select((instruction, index) => (instruction, index)).Where(entry => entry.instruction.Operand is MethodReference call
                && call.DeclaringType.FullName == "Timer" && call.Name == name).Select(entry => entry.index).ToArray();
            Require(sites.Length == 1, "native oxygen timer call count changed for " + name);
            int receiver = sites[0] - (name == "TryStop" ? 2 : 1);
            Require(receiver > 0 && body[receiver].OpCode == OpCodes.Ldfld && body[receiver].Operand is FieldReference field
                && field.Name == "hasAirTimer" && body[receiver - 1].OpCode == OpCodes.Ldarg_0, "native oxygen timer receiver changed");
            if (name == "TryStop") Require(body[sites[0] - 1].OpCode == OpCodes.Ldc_R4
                && body[sites[0] - 1].Operand is float delay && delay == 2f, "native oxygen availability delay changed");
        }
        Require(breather.Methods.Where(method => method.HasBody).SelectMany(method => method.Body.Instructions)
            .Count(instruction => instruction.Operand is FieldReference field && field.Name == "hasAirTimer" && instruction.OpCode == OpCodes.Ldfld) == 3,
            "another native oxygen timer consumer needs clock-domain review");
        Require(body.Any(instruction => instruction.Operand is MethodReference call && call.Name == "ConsumeGas")
            && body.Any(instruction => instruction.Operand is MethodReference call && call.Name == "SpawnBreath")
            && body.Any(instruction => instruction.OpCode == OpCodes.Stfld && instruction.Operand is FieldReference field && field.Name == "hasAir"),
            "native gas consumption, CO2 and air-state writes must be preserved");
        TypeDefinition timer = firstpass.MainModule.Types.Single(type => type.FullName == "Timer");
        foreach ((string field, string type) in new[] { ("startTime", "System.Single"), ("isStarted", "System.Boolean") })
            Require(timer.Fields.Any(candidate => candidate.Name == field && candidate.IsPrivate && candidate.FieldType.FullName == type), "native Timer field ABI changed");
        foreach (string method in new[] { "Start", "GetElapsed" })
            Require(timer.Methods.Single(candidate => candidate.Name == method).Body.Instructions.Any(instruction => instruction.Operand is MethodReference call
                && call.DeclaringType.FullName == "UnityEngine.Time" && call.Name == "get_time"), "native Timer clock premise changed");
        MethodDefinition stop = timer.Methods.Single(method => method.Name == "Stop");
        Require(stop.Body.Instructions.Count(instruction => instruction.OpCode == OpCodes.Stfld) == 1
            && stop.Body.Instructions.Any(instruction => instruction.Operand is FieldReference field && field.Name == "isStarted")
            && !stop.Body.Instructions.Any(instruction => instruction.Operand is MethodReference), "native Stop must clear only its flag without a clock");
        MethodDefinition attempt = timer.Methods.Single(method => method.Name == "TryStop");
        Require(attempt.Body.Instructions.Any(instruction => instruction.Operand is MethodReference call && call.Name == "GetElapsed")
            && attempt.Body.Instructions.Any(instruction => instruction.Operand is MethodReference call && call.Name == "Stop"), "native Timer elapsed/stop semantics changed");
    }

    private static bool Serialized(FieldDefinition field) => field.CustomAttributes.Any(attribute =>
        attribute.AttributeType.FullName is "KSerialization.Serialize" or "KSerialization.SerializeAttribute" or "UnityEngine.SerializeField");
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
