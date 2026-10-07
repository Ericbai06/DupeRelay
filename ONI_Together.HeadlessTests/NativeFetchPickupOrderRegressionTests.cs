using System.Reflection;
using System.Reflection.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeFetchPickupOrderRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS native fetch comparer ties use portable state and validated saved identities");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL native fetch pickup ordering: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        using AssemblyDefinition game = AssemblyDefinition.ReadAssembly(Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        TypeDefinition manager = game.MainModule.Types.Single(t => t.Name == "FetchManager");
        VerifyPortableTagHash(game);
        MethodDefinition including = Comparer(manager, "PickupComparerIncludingPriority");
        MethodDefinition without = Comparer(manager, "PickupComparerNoPriority");
        Require(manager.Methods.Single(m => m.Name == "UpdatePickups").Body.Instructions.Any(i =>
            i.Operand is FieldReference field && field.DeclaringType.Name == "PickupComparerNoPriority"
            && field.Name == "CompareInst"), "the global native Sort must use the patched no-priority delegate");
        TypeDefinition groups = manager.NestedTypes.Single(t => t.Name == "FetchablesByPrefabId");
        Require(groups.Methods.Single(m => m.Name == "UpdatePickups").Body.Instructions.Any(i =>
            i.Operand is FieldReference field && field.DeclaringType.Name == "PickupComparerIncludingPriority"
            && field.Name == "CompareInst"), "the per-prefab native Sort must use the patched priority delegate");
        VerifyJobCandidateBoundary(manager, groups);
        VerifyCraftPipeline(game);

        string root = ModAssemblyFixture.RepositoryRoot();
        string patch = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeFetchPickupOrderPatch.cs"));
        string identity = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/LoadedPrefabIdentity.cs"));
        string views = File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/NativeTargetHandlePort.cs"));
        views = views.Substring(0, views.IndexOf("    public sealed class NativeTargetHandlePort", StringComparison.Ordinal)) + "}";
        string craft = File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeCraftedPickupIdentityPatch.cs"));
        string restore = File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native/NativeRestoreIdentityPrefabPort.cs"));
        Assembly.LoadFrom(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp-firstpass.dll"));
        var compilation = CSharpCompilation.Create("FetchOrder_" + Guid.NewGuid(),
            new[] { Fixture, patch, identity, views, craft, restore, CraftedFixture }.Select(s => CSharpSyntaxTree.ParseText(s)),
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Append(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp-firstpass.dll"))
                .Append(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "UnityEngine.CoreModule.dll"))
                .Distinct().Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success)
            throw new InvalidOperationException("production fetch postfix fixture failed to compile: "
                + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        Assembly fixture = Assembly.Load(bytes.ToArray());
        Type pickup = fixture.GetType("FetchManager+Pickup")!;
        Delegate nativeIncluding = EmitNativeComparer(including, pickup);
        Delegate nativeWithout = EmitNativeComparer(without, pickup);
        try
        {
            fixture.GetType("FetchOrderProbe")!.GetMethod("Run")!.Invoke(null, [nativeIncluding, nativeWithout]);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(error.InnerException.Message, error.InnerException);
        }
    }

    private static void VerifyCraftPipeline(AssemblyDefinition game)
    {
        TypeDefinition fabricator = game.MainModule.Types.Single(t => t.Name == "ComplexFabricator");
        MethodDefinition complete = fabricator.Methods.Single(m => m.Name == "CompleteWorkingOrder");
        MethodDefinition spawn = fabricator.Methods.Single(m => m.Name == "SpawnOrderProduct");
        Require(complete.IsPublic && complete.IsVirtual && spawn.IsFamily && spawn.IsVirtual
            && spawn.ReturnType.FullName == "System.Collections.Generic.List`1<UnityEngine.GameObject>", "exact craft targets changed");
        Require(complete.Body.Instructions.Count(i => i.Operand is MethodReference call && call.Name == "SpawnOrderProduct") == 1,
            "one whole native working order must produce one result batch");
        Require(spawn.Body.Instructions.Any(i => i.Operand is FieldReference f && f.Name == "results")
            && spawn.Body.Instructions.Any(i => i.Operand is MethodReference call && call.Name == "Add" && call.DeclaringType.FullName.StartsWith("System.Collections.Generic.List`1")),
            "original product ordinal must follow recipe result iteration");
        TypeDefinition pickup = game.MainModule.Types.Single(t => t.Name == "Pickupable");
        Require(pickup.Methods.Single(m => m.Name == "Take").Body.Instructions.Any(i => i.Operand is FieldReference f && f.Name == "OnTake"),
            "native whole-unit Take contract changed");
        string state = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native/Simulation/NativeCanonicalSimulationStatePort.cs"));
        Require(state.Contains("native.sim-step.v8") && state.Contains("NativeIdentity.WriteCanonicalCraftState(writer);"), "birth decisions absent from sealed sim-step domain");
    }

    private static void VerifyJobCandidateBoundary(TypeDefinition manager, TypeDefinition groups)
    {
        MethodDefinition gather = groups.Methods.Single(m => m.Name == "GatherPickupablesWhichCanBePickedUp");
        Require(gather.Body.Instructions.Any(i => i.Operand is FieldReference field && field.Name == "fetchables")
            && gather.Body.Instructions.Any(i => i.Operand is MethodReference call && call.Name == "GetDataList")
            && gather.Body.Instructions.Any(i => i.Operand is FieldReference field
                && field.DeclaringType.FullName == "FetchManager/Fetchable" && field.Name == "pickupable"),
            "native job candidates must originate from the exact fetchables registry captured by the prefix");
        foreach (string name in new[] { "GatherPickupablesWhichCanBePickedUp", "GatherReachablePickups", "UpdateOffsetTables", "UpdatePickups" })
        {
            MethodDefinition method = groups.Methods.Single(m => m.Name == name);
            Require(!method.Body.Instructions.Any(i => i.Operand is MethodReference call
                && (call.Name == "AddPickupable" || call.Name == "RemovePickupable" || call.Name == "SpawnResource")),
                "native pickup job pipeline introduced a registry mutation requiring a new snapshot boundary");
        }
        MethodDefinition global = manager.Methods.Single(m => m.Name == "UpdatePickups");
        var calls = global.Body.Instructions.Where(i => i.Operand is MethodReference).ToArray();
        int[] jobs = calls.Select((instruction, index) => (instruction, index)).Where(p =>
            p.instruction.Operand is MethodReference call && call.DeclaringType.Name == "GlobalJobManager"
            && call.Name == "Run").Select(p => p.index).ToArray();
        int sort = Array.FindLastIndex(calls, i => i.Operand is MethodReference call && call.Name == "Sort");
        Require(jobs.Length == 2 && jobs.All(index => index < sort),
            "both native job batches must finish before global sorting and the caller return boundary");
        using AssemblyDefinition firstPass = AssemblyDefinition.ReadAssembly(Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp-firstpass.dll"));
        TypeDefinition jobManager = firstPass.MainModule.Types.Single(t => t.Name == "JobManager");
        MethodDefinition worker = jobManager.NestedTypes.Single(t => t.Name == "WorkerThread")
            .Methods.Single(m => m.Name == "Run");
        Require(worker.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Catch
                && h.CatchType.FullName == "System.Exception")
            && worker.Body.Instructions.Any(i => i.Operand is MethodReference call
                && call.Name == "DecrementActiveWorkerThreadCount"),
            "native job exception handling contract changed");
        MethodDefinition run = jobManager.Methods.Single(m => m.Name == "Run");
        Require(run.Body.Instructions.Any(i => i.Operand is MethodReference call && call.Name == "WaitOne")
            && run.Body.Instructions.Any(i => i.Operand is MethodReference call && call.Name == "PrintExceptions")
            && !run.Body.Instructions.Any(i => i.OpCode.Code is Code.Throw or Code.Rethrow),
            "native jobs must be treated as logging failures rather than forwarding comparer exceptions");
    }

    private static void VerifyPortableTagHash(AssemblyDefinition game)
    {
        using AssemblyDefinition firstPass = AssemblyDefinition.ReadAssembly(Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp-firstpass.dll"));
        TypeDefinition tag = firstPass.MainModule.Types.Single(t => t.FullName == "Tag");
        MethodDefinition constructor = tag.Methods.Single(m => m.IsConstructor
            && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.String");
        Require(constructor.Body.Instructions.Any(i => i.Operand is MethodReference call
            && call.DeclaringType.Name == "Hash" && call.Name == "SDBMLower"),
            "Tag(string) must derive its hash from deterministic name hashing");
        MethodDefinition getHash = tag.Methods.Single(m => m.Name == "GetHash");
        Require(getHash.Body.Instructions.Any(i => i.Operand is FieldReference field && field.Name == "hash")
            && !getHash.Body.Instructions.Any(i => i.Operand is MethodReference),
            "Tag.GetHash must return the cached name hash, without process-local lookup");
        TypeDefinition prefab = firstPass.MainModule.Types.Single(t => t.Name == "KPrefabID");
        MethodDefinition update = prefab.Methods.Single(m => m.Name == "UpdateTagsHash");
        Require(update.Body.Instructions.Any(i => i.OpCode.Code == Code.Xor)
            && update.Body.Instructions.Any(i => i.Operand is MethodReference call
                && call.DeclaringType.Name == "Tag" && call.Name == "GetHash"),
            "KPrefabID tags hash must combine stable name hashes with order-independent XOR");
        TypeDefinition manager = game.MainModule.Types.Single(t => t.Name == "FetchManager");
        MethodDefinition add = manager.NestedTypes.Single(t => t.Name == "FetchablesByPrefabId")
            .Methods.Single(m => m.Name == "AddPickupable");
        Require(add.Body.Instructions.Any(i => i.Operand is MethodReference call
            && call.DeclaringType.Name == "KPrefabID" && call.Name == "GetTagsHash"),
            "fetch tagBitsHash must come from KPrefabID name hashes rather than TagBits registration indices");
        TypeDefinition tracker = firstPass.MainModule.Types.Single(t => t.Name == "KPrefabIDTracker");
        foreach (string method in new[] { "Get", "GetInstance" })
        {
            MethodDefinition target = tracker.Methods.Single(m => m.Name == method);
            Require(!target.Body.Instructions.Any(i => i.Operand is MethodReference call
                && call.DeclaringType.Namespace.StartsWith("UnityEngine", StringComparison.Ordinal)),
                "fetch saved identity tracker must avoid Unity APIs on worker jobs");
            Require(target.Body.Instructions.Where(i => i.Operand is MethodReference)
                .Select(i => (MethodReference)i.Operand).All(call =>
                    call.DeclaringType.FullName == "KPrefabIDTracker"
                    || (call.DeclaringType.FullName.StartsWith("System.Collections.Generic.Dictionary`2", StringComparison.Ordinal)
                        && call.Name == "TryGetValue")), "tracker introduced an unreviewed fetch-worker call");
        }
    }

    private static MethodDefinition Comparer(TypeDefinition manager, string name)
    {
        TypeDefinition type = manager.NestedTypes.Single(t => t.Name == name);
        MethodDefinition method = type.Methods.Single(m => m.Name == "Compare");
        Require(method.IsStatic && method.ReturnType.FullName == "System.Int32"
            && method.Parameters.All(p => p.ParameterType.FullName == "FetchManager/Pickup"),
            "native comparer signature changed");
        MethodDefinition initializer = type.Methods.Single(m => m.IsConstructor && m.IsStatic);
        Require(initializer.Body.Instructions.Any(i => i.OpCode.Code == Code.Ldftn
            && i.Operand is MethodReference target && target.FullName == method.FullName),
            "native CompareInst must point to this exact Compare method");
        Require(initializer.Body.Instructions.Any(i => i.OpCode.Code == Code.Stsfld
            && i.Operand is FieldReference field && field.Name == "CompareInst"),
            "native comparer initializer must store its Sort delegate");
        return method;
    }

    // Execute the installed 744825 method body, mapped only to an inert Pickup
    // struct. Every opcode, branch and primitive CompareTo call is retained.
    private static Delegate EmitNativeComparer(MethodDefinition source, Type pickup)
    {
        var method = new DynamicMethod(source.DeclaringType.Name, typeof(int), [pickup, pickup], true);
        ILGenerator il = method.GetILGenerator();
        foreach (VariableDefinition variable in source.Body.Variables)
        {
            Require(variable.VariableType.FullName == "System.Int32", "native comparer introduced an unreviewed local");
            il.DeclareLocal(typeof(int));
        }
        Dictionary<Instruction, Label> labels = source.Body.Instructions.ToDictionary(i => i, _ => il.DefineLabel());
        var opcodes = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(System.Reflection.Emit.OpCode))
            .Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);
        foreach (Instruction instruction in source.Body.Instructions)
        {
            il.MarkLabel(labels[instruction]);
            System.Reflection.Emit.OpCode opcode = opcodes[instruction.OpCode.Value];
            switch (instruction.Operand)
            {
                case null: il.Emit(opcode); break;
                case ParameterDefinition parameter: il.Emit(opcode, checked((byte)parameter.Index)); break;
                case VariableDefinition variable: il.Emit(opcode, checked((byte)variable.Index)); break;
                case Instruction target: il.Emit(opcode, labels[target]); break;
                case FieldReference field:
                    Require(field.DeclaringType.FullName == "FetchManager/Pickup", "unreviewed native comparer field");
                    il.Emit(opcode, pickup.GetField(field.Name)!); break;
                case MethodReference call:
                    Type primitive = call.DeclaringType.FullName switch
                    {
                        "System.Int32" => typeof(int), "System.UInt16" => typeof(ushort),
                        _ => throw new InvalidOperationException("unreviewed native comparer call: " + call)
                    };
                    Require(call.Name == "CompareTo" && call.Parameters.Count == 1,
                        "unreviewed native comparer method");
                    il.Emit(opcode, primitive.GetMethod("CompareTo", [primitive])!); break;
                default: throw new InvalidOperationException("unreviewed native comparer operand: " + instruction);
            }
        }
        return method.CreateDelegate(typeof(Comparison<>).MakeGenericType(pickup));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
