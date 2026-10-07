using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static partial class AgentMinionThermalCensusRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS read-only minion thermal census, real 744825 fields, phase/query wiring and Release exclusion");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL minion thermal census: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        ActualGameFieldContract();
        CaptureDoesNotMutateOrInvokeCallbacks();
        QueryAndPhaseWiringAndReleaseExclusion();
    }

    private static void ActualGameFieldContract()
    {
        string libs = ModAssemblyFixture.ResolveGameLibs();
        using var game = ModuleDefinition.ReadModule(Path.Combine(libs, "Assembly-CSharp.dll"));
        using var firstpass = ModuleDefinition.ReadModule(Path.Combine(libs, "Assembly-CSharp-firstpass.dll"));
        TypeDefinition Type(ModuleDefinition module, string name) => AllTypes(module.Types).Single(type => type.FullName == name);
        void Fields(ModuleDefinition module, string owner, params string[] names)
        {
            TypeDefinition type = Type(module, owner);
            foreach (string name in names) Require(type.Fields.Any(field => field.Name == name), owner + "." + name + " field changed");
        }
        Fields(game, "Klei.AI.Modifiers", "attributes");
        Fields(game, "Klei.AI.Attributes", "AttributeTable");
        Fields(game, "Klei.AI.AttributeInstance", "Attribute", "Modifiers");
        Fields(game, "Klei.AI.Attribute", "BaseValue");
        Fields(game, "Klei.AI.AttributeModifier", "<Value>k__BackingField", "<UIOnly>k__BackingField",
            "<IsMultiplier>k__BackingField", "Description", "DescriptionCB", "NameCB");
        Fields(game, "Klei.AI.Effects", "effects");
        Fields(game, "Klei.AI.EffectInstance", "effect", "shouldSave", "timeRemaining");
        Fields(game, "Klei.AI.Modifier", "SelfModifiers");
        Fields(firstpass, "Resource", "Id");
        Fields(firstpass, "ArrayRef" + (char)96 + "1", "elements", "sizeImpl");
        Fields(game, "StateMachineController", "stateMachines");
        Fields(game, "StateMachine/Instance", "parameterContexts", "stackSize");
        Fields(game, "StateMachine/Parameter/Context", "parameter");
        Fields(game, "StateMachine/Parameter", "name");
        Fields(game, "StateMachine/BaseState", "longName");
        TypeDefinition generic = AllTypes(game.Types).Single(type => type.Name == "GenericInstance");
        Require(generic.Fields.Any(field => field.Name == "stateStack") && generic.Fields.Any(field => field.Name == "stateEnterTime"), "generic SM cached state fields changed");
        TypeDefinition context = AllTypes(game.Types).Single(type => type.Name == "Context"
            && type.DeclaringType.Name.StartsWith("Parameter" + (char)96, StringComparison.Ordinal));
        Require(context.Fields.Any(field => field.Name == "value"), "typed parameter cached value changed");
        Fields(game, "ColdImmunityMonitor", "coldCountdown");
        Fields(game, "ExternalTemperatureMonitor", "_ColdResistanceDurationRemaining");
        Fields(game, "SimTemperatureTransfer", "simHandle", "deltaKJ", "surfaceArea", "thickness", "groundTransferScale");
        Fields(game, "CreatureSimTemperatureTransfer", "average_kilowatts_exchanged", "lastTemperatureRecordTime");
        Fields(game, "RunningWeightedAverage", "samples", "min", "max", "ignoreZero");
        Fields(game, "RunningWeightedAverage/Entry", "time", "value");
        Fields(firstpass, "RingBuffer" + (char)96 + "1", "data", "index");
        Fields(firstpass, "RingList" + (char)96 + "1", "data");
        Fields(game, "GameClock", "cycle", "timeSinceStartOfCycle");
        // Observe's sole virtual state getter is explicitly audited here.
        MethodDefinition getter = generic.Methods.Single(method => method.Name == "GetCurrentState");
        Require(getter.Body.Instructions.All(instruction => instruction.OpCode.Code is not Code.Stfld
            and not Code.Stsfld and not Code.Call and not Code.Callvirt),
            "SM state getter now mutates or invokes another method");
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (TypeDefinition type in types)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes)) yield return nested;
        }
    }

    private static void CaptureDoesNotMutateOrInvokeCallbacks()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string helper = Path.Combine(root, "ONI_Together/DebugTools/AgentControl/AgentMinionThermalCensus.cs");
        string state = Path.Combine(root, "ONI_Together/DebugTools/AgentControl/AgentDesyncState.cs");
        var options = new CSharpParseOptions(preprocessorSymbols: ["DEBUG"]);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)).ToList();
        string jsonPath = Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Newtonsoft.Json.dll");
        Assembly.LoadFrom(jsonPath);
        references.Add(MetadataReference.CreateFromFile(jsonPath));
        var compilation = CSharpCompilation.Create("MinionCensus_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(helper), options),
             CSharpSyntaxTree.ParseText(File.ReadAllText(state), options), CSharpSyntaxTree.ParseText(Fixture, options)],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!
            .Invoke(null, new object[] { NativeProjectionOracle() });
    }

    private static Func<float, float, float> NativeProjectionOracle()
    {
        using var game = ModuleDefinition.ReadModule(Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        var method = game.Types.Single(type => type.FullName == "Klei.AI.AttributeInstance")
            .Methods.Single(candidate => candidate.Name == "GetTotalValue" && !candidate.IsStatic);
        var instructions = method.Body.Instructions;
        int start = Enumerable.Range(0, instructions.Count - 2).Single(index =>
            instructions[index].OpCode.Code == Code.Ldloc_1
            && instructions[index + 1].OpCode.Code == Code.Ldc_R4
            && Equals(instructions[index + 1].Operand, 0f)
            && instructions[index + 2].OpCode.Code is Code.Beq or Code.Beq_S);
        // Execute the exact native arithmetic tail with caller-supplied totals.
        // Only the audited float Abs primitive is rebound to .NET Math,
        // so the oracle needs no Unity/native runtime or live game objects.
        var oracle = new System.Reflection.Emit.DynamicMethod("NativeAttributeProjection",
            typeof(float), new[] { typeof(float), typeof(float) });
        var il = oracle.GetILGenerator();
        il.DeclareLocal(typeof(float)); il.DeclareLocal(typeof(float));
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
        il.Emit(System.Reflection.Emit.OpCodes.Stloc_0);
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_1);
        il.Emit(System.Reflection.Emit.OpCodes.Stloc_1);
        var tail = instructions.Skip(start).ToArray();
        var labels = tail.ToDictionary(instruction => instruction, _ => il.DefineLabel());
        foreach (var instruction in tail)
        {
            il.MarkLabel(labels[instruction]);
            switch (instruction.OpCode.Code)
            {
                case Code.Ldloc_0: il.Emit(System.Reflection.Emit.OpCodes.Ldloc_0); break;
                case Code.Ldloc_1: il.Emit(System.Reflection.Emit.OpCodes.Ldloc_1); break;
                case Code.Stloc_0: il.Emit(System.Reflection.Emit.OpCodes.Stloc_0); break;
                case Code.Ldc_R4: il.Emit(System.Reflection.Emit.OpCodes.Ldc_R4, (float)instruction.Operand); break;
                case Code.Beq:
                case Code.Beq_S: il.Emit(System.Reflection.Emit.OpCodes.Beq, labels[(Instruction)instruction.Operand]); break;
                case Code.Call:
                    Require(instruction.Operand is MethodReference abs
                        && abs.DeclaringType.FullName == "UnityEngine.Mathf" && abs.Name == "Abs",
                        "native attribute arithmetic calls an unaudited operation");
                    il.Emit(System.Reflection.Emit.OpCodes.Call, typeof(Math).GetMethod("Abs", new[] { typeof(float) })!);
                    break;
                case Code.Mul: il.Emit(System.Reflection.Emit.OpCodes.Mul); break;
                case Code.Add: il.Emit(System.Reflection.Emit.OpCodes.Add); break;
                case Code.Ret: il.Emit(System.Reflection.Emit.OpCodes.Ret); break;
                default: throw new InvalidOperationException("native attribute arithmetic tail changed: " + instruction);
            }
        }
        return oracle.CreateDelegate<Func<float, float, float>>();
    }

    private static void QueryAndPhaseWiringAndReleaseExclusion()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string debug = Path.Combine(root, "ONI_Together/DebugTools");
        string capture = File.ReadAllText(Path.Combine(debug, "AgentControl/AgentDesyncCapture.cs"));
        string query = File.ReadAllText(Path.Combine(debug, "DebugMenu.AgentQueries.cs"));
        Require(query.Contains("\"minion_census\" => AgentControlResponse.Ok(", StringComparison.Ordinal)
            && query.Contains("AgentDesyncState.CaptureMinions()", StringComparison.Ordinal), "single query does not reuse the exact census");
        Require(capture.Contains("? AgentDesyncState.Capture() : AgentDesyncState.CaptureMinions()", StringComparison.Ordinal),
            "PreExecution must capture minions without a second bucket walk");
        foreach (string relative in new[] { "AgentControl/AgentMinionThermalCensus.cs", "AgentControl/AgentDesyncState.cs", "DebugMenu.AgentQueries.cs" })
        {
            var release = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(debug, relative))).GetRoot();
            Require(!release.DescendantNodes().OfType<ClassDeclarationSyntax>().Any(), relative + " leaks into Release");
        }
        string helper = File.ReadAllText(Path.Combine(debug, "AgentControl/AgentMinionThermalCensus.cs"));
        var syntax = CSharpSyntaxTree.ParseText(helper, new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])).GetRoot();
        foreach (InvocationExpressionSyntax call in syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
            Require(!new[] { ".GetProperty", ".Invoke", ".SetValue", ".GetTotalValue", ".GetTimeRemaining",
                ".GetUnweightedAverage", ".ValidRecordsInLastSeconds", ".HasEffect", ".GetSMI" }
                .Any(forbidden => call.Expression.ToString().Contains(forbidden, StringComparison.Ordinal)),
                "census invokes forbidden native getter/mutator: " + call.Expression);
        string dwell = File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalStateDwell.cs"));
        string observe = CSharpSyntaxTree.ParseText(dwell).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Observe").ToString();
        Require(observe.Contains("Records.TryGetValue", StringComparison.Ordinal) && !observe.Contains("Records.GetValue", StringComparison.Ordinal)
            && !observe.Contains("Adopt(", StringComparison.Ordinal), "dwell observation now creates or adopts a record");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
