using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

internal static class NativeMoveToolIlTests
{
    public static (string Name, Action Run)[] Cases => new (string, Action)[] {
        ("Actual 744825 move command delegates to monitor/Movable without activating UI or reading a wall clock", Verify),
        ("Compiled MCP MoveObject reaches the native dispatch boundary for both routes", VerifyCompiledBridge),
        ("Compiled utility matcher checks installed Unity lifetime equality before GetComponent", VerifyUtilityLifetime),
        ("Actual 744825 input binding reads avoid Assert and compiled MCP gates native pulses", VerifyInputBindings),
    };
    private static readonly Dictionary<ushort, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(OpCode)).Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(op => unchecked((ushort)op.Value));

    private static void Verify()
    {
        string managed = Environment.GetEnvironmentVariable("ONI_MANAGED") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library/Application Support/Steam/steamapps/common/OxygenNotIncluded/OxygenNotIncluded.app/Contents/Resources/Data/Managed");
        using var stream = File.OpenRead(Path.Combine(managed, "Assembly-CSharp.dll"));
        using var pe = new PEReader(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        Check(metadata.GetGuid(metadata.GetModuleDefinition().Mvid) == new Guid("20cdadc4-12bf-48a5-b773-8fca8b598338"), "Move binding must use the exact installed 744825 module.");
        TypeDefinition type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(def => metadata.GetString(def.Name) == "MoveToLocationTool");
        foreach (string field in new[] { "targetNavigator", "targetMovable" })
            Check(type.GetFields().Select(metadata.GetFieldDefinition).Any(def => metadata.GetString(def.Name) == field && (def.Attributes & FieldAttributes.FieldAccessMask) == FieldAttributes.Private), "Native move context field changed.");
        MethodDefinition setter = type.GetMethods().Select(metadata.GetMethodDefinition).Single(def => metadata.GetString(def.Name) == "SetMoveToLocation");
        Check((setter.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Private && (setter.Attributes & MethodAttributes.Static) == 0
            && metadata.GetBlobBytes(setter.Signature).SequenceEqual(new byte[] { 0x20, 0x01, 0x01, 0x08 }), "Native move setter must be private instance void(int).");
        var setterInstructions = Decode(pe.GetMethodBody(setter.RelativeVirtualAddress).GetILBytes()!, metadata);
        string[] calls = setterInstructions.Where(row => row.Code == OpCodes.Call || row.Code == OpCodes.Callvirt).Select(row => row.Name).ToArray();
        Check(calls.Count(name => name == "MoveToLocation") == 2 && calls.Count(name => name == "GetSMI") == 1, "Native command must retain both move routes.");
        Check(!calls.Any(name => name is "Activate" or "ActivateTool" or "SetActive" or "Pause" or "Unpause" or "get_time"), "Native command introduced UI/clock side effects.");
        TypeDefinition monitor = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(def => metadata.GetString(def.Name) == "MoveToLocationMonitor");
        TypeDefinition instance = monitor.GetNestedTypes().Select(metadata.GetTypeDefinition).Single(def => metadata.GetString(def.Name) == "Instance");
        MethodDefinition move = instance.GetMethods().Select(metadata.GetMethodDefinition).Single(def => metadata.GetString(def.Name) == "MoveToLocation");
        var monitorInstructions = Decode(pe.GetMethodBody(move.RelativeVirtualAddress).GetILBytes()!, metadata);
        Check(monitorInstructions.Count(row => row.Code == OpCodes.Stfld && row.Name == "targetCell") == 1
            && monitorInstructions.Count(row => (row.Code == OpCodes.Call || row.Code == OpCodes.Callvirt) && row.Name == "GoTo") == 2,
            "Native monitor must retain target write and its immediate satisfied/moving transitions.");
        Check(!monitorInstructions.Any(row => row.Name is "get_time" or "GetTime"), "Native monitor introduced another clock boundary.");
    }

    private static void VerifyCompiledBridge()
    {
        string root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "bridge/OniMcp/OniMcp.csproj")))
            root = Directory.GetParent(root)?.FullName ?? throw new Exception("ONI MCP project root unavailable.");
        using var stream = File.OpenRead(Path.Combine(root, "bridge/OniMcp/bin/Release/netstandard2.1/OniAgentMcp.dll"));
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        TypeDefinition type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(def =>
            metadata.GetString(def.Namespace) == "OniAgentMcp" && metadata.GetString(def.Name) == "GameOperations");
        MethodDefinition move = type.GetMethods().Select(metadata.GetMethodDefinition).Single(def => metadata.GetString(def.Name) == "MoveObject");
        var instructions = Decode(pe.GetMethodBody(move.RelativeVirtualAddress).GetILBytes()!, metadata);
        string[] calls = instructions.Where(row => row.Code == OpCodes.Call || row.Code == OpCodes.Callvirt).Select(row => row.Name).ToArray();
        Check(calls.Count(name => name == "Dispatch") == 2 && !calls.Contains("MoveToLocation"),
            "Both compiled MCP routes must dispatch the native tool, never mutate a local monitor/Movable directly.");
    }

    private static void VerifyUtilityLifetime()
    {
        string root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "bridge/OniMcp/OniMcp.csproj")))
            root = Directory.GetParent(root)?.FullName ?? throw new Exception("ONI MCP project root unavailable.");
        using var stream = File.OpenRead(Path.Combine(root, "bridge/OniMcp/bin/Release/netstandard2.1/OniAgentMcp.dll"));
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        TypeDefinition type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(def =>
            metadata.GetString(def.Namespace) == "OniAgentMcp" && metadata.GetString(def.Name) == "GameOperations");
        MethodDefinition matcher = type.GetMethods().Select(metadata.GetMethodDefinition).Single(def => metadata.GetString(def.Name) == "MatchingUtilityItem");
        var instructions = Decode(pe.GetMethodBody(matcher.RelativeVirtualAddress).GetILBytes()!, metadata);
        var calls = instructions.Where(row => row.Code == OpCodes.Call || row.Code == OpCodes.Callvirt).Select(row => row.Name).ToArray();
        int equalityIndex = Array.IndexOf(calls, "op_Equality"), componentIndex = Array.IndexOf(calls, "GetComponent");
        Check(equalityIndex >= 0 && componentIndex > equalityIndex, "Lifetime guard was bypassed with CLR-only null handling.");
        Check(instructions.TakeWhile(row => row.Name != "GetComponent").Count(row => row.Code == OpCodes.Ret) == 1,
            "Destroyed objects must return before the first native component read.");
        MethodDefinition path = type.GetMethods().Select(metadata.GetMethodDefinition).Single(def => metadata.GetString(def.Name) == "BuildUtilityPath");
        Check(Decode(pe.GetMethodBody(path.RelativeVirtualAddress).GetILBytes()!, metadata).Any(row => row.Name == "RequiresConstruction"), "Normal path material preflight changed.");
        string managed = Environment.GetEnvironmentVariable("ONI_MANAGED") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library/Application Support/Steam/steamapps/common/OxygenNotIncluded/OxygenNotIncluded.app/Contents/Resources/Data/Managed");
        using var unityStream = File.OpenRead(Path.Combine(managed, "UnityEngine.CoreModule.dll"));
        using var unityPe = new PEReader(unityStream); var unityMetadata = unityPe.GetMetadataReader();
        var unityObject = unityMetadata.TypeDefinitions.Select(unityMetadata.GetTypeDefinition).Single(def =>
            unityMetadata.GetString(def.Namespace) == "UnityEngine" && unityMetadata.GetString(def.Name) == "Object");
        MethodDefinition equality = unityObject.GetMethods().Select(unityMetadata.GetMethodDefinition).Single(def => unityMetadata.GetString(def.Name) == "op_Equality");
        Check(Decode(unityPe.GetMethodBody(equality.RelativeVirtualAddress).GetILBytes()!, unityMetadata).Any(row => row.Name == "CompareBaseObjects"), "Installed Unity equality no longer checks native object lifetime.");
        MethodDefinition comparison = unityObject.GetMethods().Select(unityMetadata.GetMethodDefinition).Single(def => unityMetadata.GetString(def.Name) == "CompareBaseObjects");
        Check(Decode(unityPe.GetMethodBody(comparison.RelativeVirtualAddress).GetILBytes()!, unityMetadata).Any(row => row.Name == "IsNativeObjectAlive"), "Installed Unity comparison no longer checks native object lifetime.");
    }

    private static void VerifyInputBindings()
    {
        string managed = Environment.GetEnvironmentVariable("ONI_MANAGED") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library/Application Support/Steam/steamapps/common/OxygenNotIncluded/OxygenNotIncluded.app/Contents/Resources/Data/Managed");
        using var nativeStream = File.OpenRead(Path.Combine(managed, "Assembly-CSharp-firstpass.dll"));
        using var nativePe = new PEReader(nativeStream); var nativeMetadata = nativePe.GetMetadataReader();
        Check(nativeMetadata.GetGuid(nativeMetadata.GetModuleDefinition().Mvid) == new Guid("d1331fd2-ec41-4db9-aebd-95f197063e59"), "Input binding evidence must use installed 744825 firstpass.");
        List<(OpCode Code, string Name)> NativeBody(string typeName, string methodName)
        {
            var type = nativeMetadata.TypeDefinitions.Select(nativeMetadata.GetTypeDefinition).Single(def => nativeMetadata.GetString(def.Name) == typeName);
            var method = type.GetMethods().Select(nativeMetadata.GetMethodDefinition).Single(def => nativeMetadata.GetString(def.Name) == methodName);
            return Decode(nativePe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!, nativeMetadata);
        }
        var entries = NativeBody("GameInputMapping", "GetBindingEntries");
        Check(entries.Count(row => row.Code == OpCodes.Ldsfld && row.Name == "KeyBindings") == 1 && !entries.Any(row => row.Code == OpCodes.Call || row.Code == OpCodes.Callvirt),
            "Mapping preflight must be a collection read without asserting lookup.");
        var controller = NativeBody("KInputController", "GetInputForAction");
        Check(controller.Any(row => row.Name == "mBindings") && controller.Any(row => row.Name == "mAction") && controller.Any(row => row.Name == "mKeyCode")
            && !controller.Any(row => row.Name is "Assert" or "QueueControllerEvent" or "FindEntry"), "Controller preflight introduced side effects or an asserting getter.");
        Check(NativeBody("GameInputMapping", "FindEntry").Any(row => row.Name == "Assert"), "The known unsafe lookup boundary changed.");
        string root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "bridge/OniMcp/OniMcp.csproj")))
            root = Directory.GetParent(root)?.FullName ?? throw new Exception("ONI MCP project root unavailable.");
        using var bridgeStream = File.OpenRead(Path.Combine(root, "bridge/OniMcp/bin/Release/netstandard2.1/OniAgentMcp.dll"));
        using var bridgePe = new PEReader(bridgeStream); var metadata = bridgePe.GetMetadataReader();
        var game = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(def => metadata.GetString(def.Namespace) == "OniAgentMcp" && metadata.GetString(def.Name) == "GameOperations");
        List<(OpCode Code, string Name)> BridgeBody(string name)
        {
            var method = game.GetMethods().Select(metadata.GetMethodDefinition).Single(def => metadata.GetString(def.Name) == name);
            return Decode(bridgePe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!, metadata);
        }
        var input = BridgeBody("Input");
        Check(input.Any(row => row.Name == "Partition") && input.Any(row => row.Name == "Press")
            && input.Count(row => row.Name == "GetBindingEntries") == 2, "List and press must read current mappings and reach the guarded production dispatch.");
        var bound = BridgeBody("IsInputBound");
        Check(bound.Any(row => row.Name == "GetInputForAction") && bound.Any(row => row.Name == "mAction") && bound.Any(row => row.Name == "mKeyCode"),
            "Keyboard preflight must check actual mapping and controller bindings.");
        Check(!input.Concat(bound).Any(row => row.Name is "Assert" or "FindEntry" or "CompareActionKeyCodes"), "Preflight called an asserting native lookup.");
    }

    private static List<(OpCode Code, string Name)> Decode(byte[] bytes, MetadataReader metadata)
    {
        var result = new List<(OpCode, string)>();
        for (int offset = 0; offset < bytes.Length;)
        {
            ushort code = bytes[offset++];
            if (code == 0xfe) code = (ushort)(0xfe00 | bytes[offset++]);
            OpCode op = Codes[code]; string name = "";
            if (op.OperandType is OperandType.InlineMethod or OperandType.InlineField)
                name = MemberName(MetadataTokens.EntityHandle(BitConverter.ToInt32(bytes, offset)), metadata);
            int size = op.OperandType switch {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(bytes, offset),
                _ => 4,
            };
            offset += size; result.Add((op, name));
        }
        return result;
    }

    private static string MemberName(EntityHandle handle, MetadataReader metadata) => handle.Kind switch {
        HandleKind.MethodDefinition => metadata.GetString(metadata.GetMethodDefinition((MethodDefinitionHandle)handle).Name),
        HandleKind.FieldDefinition => metadata.GetString(metadata.GetFieldDefinition((FieldDefinitionHandle)handle).Name),
        HandleKind.MemberReference => metadata.GetString(metadata.GetMemberReference((MemberReferenceHandle)handle).Name),
        HandleKind.MethodSpecification => MemberName(metadata.GetMethodSpecification((MethodSpecificationHandle)handle).Method, metadata),
        _ => throw new InvalidOperationException("Unexpected native IL member handle " + handle.Kind),
    };
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
}
