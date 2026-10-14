using Mono.Cecil;
using Mono.Cecil.Cil;

static class InventoryTests
{
    public static void Run()
    {
        using var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("InventoryFixture", new Version(1, 0)), "fixture", ModuleKind.Dll);
        var module = assembly.MainModule;
        var type = new TypeDefinition("Fixture", "Agent", TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(type);
        MethodDefinition Method(string name)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Void);
            type.Methods.Add(method);
            return method;
        }
        MethodReference External(string owner, string name)
        {
            int dot = owner.LastIndexOf('.');
            return new MethodReference(name, module.TypeSystem.Void, new TypeReference(owner[..dot], owner[(dot + 1)..], module, module.TypeSystem.CoreLibrary));
        }
        var contract = new TypeDefinition("Fixture", "IStep", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract, module.TypeSystem.Object);
        module.Types.Add(contract);
        var abstractStep = new MethodDefinition("Step", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual | MethodAttributes.NewSlot, module.TypeSystem.Void);
        contract.Methods.Add(abstractStep);
        var implementation = new TypeDefinition("Fixture", "StepImpl", TypeAttributes.Public, module.TypeSystem.Object);
        implementation.Interfaces.Add(new InterfaceImplementation(contract));
        module.Types.Add(implementation);
        var step = new MethodDefinition("Step", MethodAttributes.Public | MethodAttributes.Virtual, module.TypeSystem.Void);
        implementation.Methods.Add(step);
        step.Body.Instructions.Add(Instruction.Create(OpCodes.Call, External("UnityEngine.Time", "get_fixedDeltaTime")));
        step.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        var root = Method("Sim200ms"); var helper = Method("Helper"); var callback = Method("Callback");
        var render = Method("LateUpdate"); var unrelated = Method("Unreachable");
        var field = new FieldDefinition("Shared", FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Int32);
        type.Fields.Add(field);
        root.Body.Instructions.Add(Instruction.Create(OpCodes.Ldnull));
        root.Body.Instructions.Add(Instruction.Create(OpCodes.Callvirt, abstractStep));
        root.Body.Instructions.Add(Instruction.Create(OpCodes.Call, helper));
        root.Body.Instructions.Add(Instruction.Create(OpCodes.Ldftn, callback));
        root.Body.Instructions.Add(Instruction.Create(OpCodes.Pop));
        root.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        helper.Body.Instructions.Add(Instruction.Create(OpCodes.Call, root)); // Cycle must terminate.
        helper.Body.Instructions.Add(Instruction.Create(OpCodes.Call, External("UnityEngine.Time", "get_deltaTime")));
        helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ldsfld, field));
        helper.Body.Instructions.Add(Instruction.Create(OpCodes.Pop));
        helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        callback.Body.Instructions.Add(Instruction.Create(OpCodes.Call, External("UnityEngine.Random", "Range")));
        callback.Body.Instructions.Add(Instruction.Create(OpCodes.Call, External("UnityEngine.Object", "GetInstanceID")));
        callback.Body.Instructions.Add(Instruction.Create(OpCodes.Call, External("System.Collections.Generic.HashSet`1", "GetEnumerator")));
        callback.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        render.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1));
        render.Body.Instructions.Add(Instruction.Create(OpCodes.Stsfld, field));
        render.Body.Instructions.Add(Instruction.Create(OpCodes.Call, External("UnityEngine.Transform", "set_position")));
        render.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        unrelated.Body.Instructions.Add(Instruction.Create(OpCodes.Call, External("UnityEngine.Time", "get_time")));
        unrelated.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        // Round trip assigns real IL offsets and tests the same serialized representation as game input.
        using var stream = new MemoryStream(); assembly.Write(stream); stream.Position = 0;
        using var input = AssemblyDefinition.ReadAssembly(stream);
        var result = Inventory.Scan(new[] { input });
        Require(result.roots.Length == 2, "Only simulation/render roots should enter graph.");
        Require(result.findings.Length == 7, "Expected all four simulation hazards plus interface implementation and two render writes.");
        Require(result.findings.Any(f => f.method.Contains("StepImpl::Step")), "Interface receiver implementation was not traversed.");
        Require(result.findings.All(f => !f.method.Contains("Unreachable")), "Unreachable time reads must not be classified as reachable.");
        Require(result.findings.Where(f => f.category == "unity-time").All(f => f.callPath.Length == 2), "Transitive evidence path missing.");
        Require(result.findings.Single(f => f.category == "unity-random").callPath.Last().Contains("Callback"), "Delegate callback missing.");
        Require(result.findings.Single(f => f.category == "render-shared-field-write").operand.Contains("Shared"), "Render/simulation shared field overlap missing.");
        Require(result.boundaries.Length == 6, "External dependencies must be explicit analysis boundaries.");
        Require(result.findings.Any(f => f.ilOffset != "IL_0000"), "Instruction offsets were lost.");
        var again = Inventory.Scan(new[] { input });
        Require(System.Text.Json.JsonSerializer.Serialize(result) == System.Text.Json.JsonSerializer.Serialize(again), "Inventory order is unstable.");
        Console.WriteLine("PASS: transitive calls, interface dispatch, cyclic graph, delegate callback, four hazards, render field/Transform writes, unreachable exclusion, boundaries, IL offsets and repeatable output.");
    }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
