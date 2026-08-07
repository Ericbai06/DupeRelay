using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.HeadlessTests;

internal static partial class GenerationOperationalOwnerRuntimeTests
{
    private const string ScheduleShiftTargetId = "social.schedule.shift";

    private static void NonVoidNativeIngressOwnsUniqueReturnAdapters()
    {
        using var context = new SteamManagedLoadContext(
            SteamManagedDirectory, AppContext.BaseDirectory);
        Assembly production = context.LoadFromAssemblyPath(
            typeof(SocialContractIds).Assembly.Location);
        Type catalogType = IsolatedType(production,
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyTargetCatalog");
        object catalog = InvokeIsolated(catalogType.GetMethod(
            "Create", BindingFlags.Public | BindingFlags.Static)!, null)!;

        BindProductionIngresses(production, catalog);
        var bindings = (IDictionary)ReadIsolatedField(catalog, "_bindings");
        var adapters = new HashSet<string>(StringComparer.Ordinal);
        int nonVoidCount = 0;

        foreach (DictionaryEntry entry in bindings)
        {
            string targetId = (string)entry.Key;
            var method = (MethodInfo)InvokeIsolated(catalogType.GetMethod(
                "Get", BindingFlags.Public | BindingFlags.Instance)!, catalog, targetId)!;
            if (method.ReturnType == typeof(void))
                continue;

            nonVoidCount++;
            object binding = entry.Value
                ?? throw new InvalidOperationException("Native ingress binding is null");
            object descriptor = ReadIsolated(binding, "Descriptor")!;
            string adapter = (string)ReadIsolated(
                descriptor, "ProposalReturnAdapterId")!;
            Require(!string.IsNullOrWhiteSpace(adapter),
                "non-void Native ingress has no stable return adapter: " + targetId);
            Require(adapters.Add(adapter),
                "non-void Native ingress return adapter is not unique: " + adapter);
        }

        Require(nonVoidCount > 0, "exact Native ingress catalog has no non-void targets");
        object shift = bindings[ScheduleShiftTargetId]
            ?? throw new InvalidOperationException("schedule shift ingress is unbound");
        object shiftDescriptor = ReadIsolated(shift, "Descriptor")!;
        Require((string)ReadIsolated(
                shiftDescriptor, "ProposalReturnAdapterId")!
            == SocialContractIds.ScheduleShiftProposalReturnAdapter,
            "schedule shift descriptor has the wrong return adapter");
        Console.WriteLine("INFO steam-abi non-void-ingress=" + nonVoidCount
            + "unique-return-adapters=" + adapters.Count);
    }

    private static void ScheduleShiftPrefixCarriesRefBoolResult()
    {
        using var context = new SteamManagedLoadContext(
            SteamManagedDirectory, AppContext.BaseDirectory);
        Assembly production = context.LoadFromAssemblyPath(
            typeof(SocialContractIds).Assembly.Location);
        Type ingress = IsolatedType(production,
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSocialProposalIngress");
        MethodInfo prefix = ingress.GetMethod("ShiftTimetablePrefix",
                BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(
                ingress.FullName, "ShiftTimetablePrefix");
        ParameterInfo[] parameters = prefix.GetParameters();
        Require(prefix.ReturnType == typeof(bool),
            "schedule shift Prefix does not return bool");
        Require(parameters.Length > 0,
            "schedule shift Prefix has no parameters");
        ParameterInfo result = parameters[^1];
        Require(result.Name == "__result",
            "schedule shift Prefix last parameter is not Harmony __result");

        Require(result.ParameterType == typeof(bool).MakeByRefType(),
            "schedule shift Prefix __result is not ref bool");
        Require(!result.IsOut,
            "schedule shift Prefix __result is out bool instead of ref bool");
        RequireBootstrapInstallsShiftPrefix(production, ingress, prefix);
    }

    private static void BindProductionIngresses(
        Assembly production, object catalog)
    {
        InvokeIsolated(IsolatedType(production,
                "ONI_Together.Multiplayer.GameBridge.Native.Composition.NativeProductionIngressCatalog")
            .GetMethod("BindTools", BindingFlags.NonPublic | BindingFlags.Static)!,
            null, catalog);
        InvokeIsolated(IsolatedType(production,
                "ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldIngressCatalog")
            .GetMethod("Bind", BindingFlags.Public | BindingFlags.Static)!,
            null, catalog);
        InvokeIsolated(IsolatedType(production,
                "ONI_Together.Multiplayer.GameBridge.Native.Composition.NativeProductionIngressCatalog")
            .GetMethod("BindSocial", BindingFlags.NonPublic | BindingFlags.Static)!,
            null, catalog);
    }

    private static Type IsolatedType(Assembly assembly, string fullName)
        => assembly.GetType(fullName, throwOnError: true)!;

    private static void RequireBootstrapInstallsShiftPrefix(
        Assembly production,
        Type ingress,
        MethodInfo prefix)
    {
        Type bootstrap = IsolatedType(production,
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap");
        MethodInfo install = bootstrap.GetMethod("InstallPrepared",
                BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException(bootstrap.FullName, "InstallPrepared");
        MethodInfo patchOwner = bootstrap.GetMethod("PatchSocialProposalIngress",
                BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(
                bootstrap.FullName, "PatchSocialProposalIngress");
        MethodInfo patchPrefix = bootstrap.GetMethod("PatchPrefix",
                BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(bootstrap.FullName, "PatchPrefix");

        Require(IlCalls(install, patchOwner),
            "Native bootstrap does not install the social patch owner");
        Require(IlCalls(patchOwner, patchPrefix),
            "Native social patch owner does not install a Harmony Prefix");
        Require(IlReferencesType(patchOwner, ingress),
            "Native social patch owner does not reference its production ingress type");
        Require(IlContainsString(patchOwner, ScheduleShiftTargetId),
            "Native social patch owner does not target schedule shift");
        Require(IlContainsString(patchOwner, prefix.Name),
            "Native social patch owner does not reference ShiftTimetablePrefix");
    }

    private static bool IlCalls(MethodInfo owner, MethodInfo expected)
        => ReadIl(owner).Any(instruction =>
            instruction.OpCode.OperandType == OperandType.InlineMethod
            && owner.Module.ResolveMethod(instruction.Token) == expected);

    private static bool IlReferencesType(MethodInfo owner, Type expected)
        => ReadIl(owner).Any(instruction =>
            instruction.OpCode == OpCodes.Ldtoken
            && owner.Module.ResolveType(instruction.Token) == expected);

    private static bool IlContainsString(MethodInfo owner, string expected)
        => ReadIl(owner).Any(instruction =>
            instruction.OpCode == OpCodes.Ldstr
            && owner.Module.ResolveString(instruction.Token) == expected);

    private static IEnumerable<IlInstruction> ReadIl(MethodInfo method)
    {
        byte[] bytes = method.GetMethodBody()?.GetILAsByteArray()
            ?? throw new InvalidOperationException(
                "compiled method has no IL body: " + method.Name);
        int offset = 0;
        while (offset < bytes.Length)
        {
            OpCode opCode = ReadOpCode(bytes, ref offset);
            int token = opCode.OperandType is OperandType.InlineMethod
                or OperandType.InlineString or OperandType.InlineType
                or OperandType.InlineTok
                ? BitConverter.ToInt32(bytes, offset)
                : 0;
            yield return new IlInstruction(opCode, token);
            offset += OperandSize(opCode.OperandType, bytes, offset);
        }
    }

    private static OpCode ReadOpCode(byte[] bytes, ref int offset)
    {
        byte first = bytes[offset++];
        if (first != 0xFE)
            return SingleByteOpCodes[first];
        return MultiByteOpCodes[bytes[offset++]];
    }

    private static int OperandSize(
        OperandType operandType, byte[] bytes, int offset) => operandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI
            or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI or OperandType.InlineBrTarget
            or OperandType.InlineField or OperandType.InlineMethod
            or OperandType.InlineSig or OperandType.InlineString
            or OperandType.InlineTok or OperandType.InlineType
            or OperandType.ShortInlineR => 4,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + BitConverter.ToInt32(bytes, offset) * 4,
        _ => throw new InvalidOperationException(
            "unknown IL operand type: " + operandType)
    };

    private static readonly OpCode[] SingleByteOpCodes = BuildOpCodes(false);
    private static readonly OpCode[] MultiByteOpCodes = BuildOpCodes(true);

    private static OpCode[] BuildOpCodes(bool multiByte)
    {
        var result = new OpCode[256];
        foreach (FieldInfo field in typeof(OpCodes).GetFields(
                     BindingFlags.Public | BindingFlags.Static))
        {
            var opCode = (OpCode)field.GetValue(null)!;
            ushort value = unchecked((ushort)opCode.Value);
            if ((value > byte.MaxValue) == multiByte)
                result[value & byte.MaxValue] = opCode;
        }
        return result;
    }

    private readonly record struct IlInstruction(OpCode OpCode, int Token);

    private static object ReadIsolatedField(object target, string field)
        => target.GetType().GetField(field,
                BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(target)
            ?? throw new MissingFieldException(target.GetType().FullName, field);
}
