using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class MultiplayerLocalizationRegistrationTests
{
    private const string ModTypeName = "ONI_Together.MultiplayerMod";
    private const string LocalizationTypeName =
        "PeterHan.PLib.Database.PLocalization";
    private const string OniRootTypeName = "ONI_Together.STRINGS";
    private const string ScreenTypeName =
        "ONI_Together.STRINGS/UI/MP_SCREEN";

    internal static int RunCli()
    {
        try
        {
            MultiplayerLocalizationUsesAssemblyRegistrationLifecycle();
            Console.WriteLine(
                "PASS multiplayer localization assembly registration");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL multiplayer localization registration (red): "
                + error.Message);
            return 1;
        }
    }

    internal static void MultiplayerLocalizationUsesAssemblyRegistrationLifecycle()
    {
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
            Path.Combine(AppContext.BaseDirectory, "ONI_Together.dll"));
        MethodDefinition onLoad = RequireMethod(
            RequireType(assembly, ModTypeName), "OnLoad");
        RequireNoSingleScreenRegistration(assembly);
        int oniRegistration = RequireOniRootRegistration(onLoad);
        int keyCreation = RequireOniRootKeyCreation(onLoad);
        int poRegistration = RequireAssemblyLocalizationRegistration(onLoad);
        Require(oniRegistration < keyCreation && keyCreation < poRegistration,
            "MultiplayerMod.OnLoad localization order must be "
            + "RegisterForTranslation(typeof(STRINGS)), "
            + "CreateLocStringKeys(typeof(STRINGS), null), then "
            + "PLocalization.Register(Assembly).");
        RequireLocStringDefinitions(RequireType(assembly, ScreenTypeName));
    }

    private static int RequireOniRootRegistration(MethodDefinition onLoad)
    {
        var instructions = onLoad.Body.Instructions;
        for (int index = 2; index < instructions.Count; index++)
        {
            if (!Calls(instructions[index], "Localization",
                    "RegisterForTranslation", "System.Type"))
                continue;
            if (!Calls(instructions[index - 1], "System.Type",
                    "GetTypeFromHandle", "System.RuntimeTypeHandle"))
                continue;
            if (instructions[index - 2].OpCode.Code == Code.Ldtoken
                && instructions[index - 2].Operand is TypeReference root
                && string.Equals(root.FullName, OniRootTypeName,
                    StringComparison.Ordinal))
                return index;
        }

        throw new InvalidOperationException(
            "MultiplayerMod.OnLoad is missing "
            + "Localization.RegisterForTranslation(typeof(ONI_Together.STRINGS)); "
            + "ONI LocString keys must be created from the ONI root type.");
    }

    private static int RequireOniRootKeyCreation(MethodDefinition onLoad)
    {
        var instructions = onLoad.Body.Instructions;
        for (int index = 3; index < instructions.Count; index++)
        {
            if (!CallsCreateLocStringKeys(instructions[index]))
                continue;
            if (instructions[index - 1].OpCode.Code != Code.Ldnull)
                continue;
            if (!Calls(instructions[index - 2], "System.Type",
                    "GetTypeFromHandle", "System.RuntimeTypeHandle"))
                continue;
            if (instructions[index - 3].OpCode.Code == Code.Ldtoken
                && instructions[index - 3].Operand is TypeReference root
                && string.Equals(root.FullName, OniRootTypeName,
                    StringComparison.Ordinal))
                return index;
        }

        throw new InvalidOperationException(
            "MultiplayerMod.OnLoad is missing "
            + "LocString.CreateLocStringKeys(typeof(ONI_Together.STRINGS), null); "
            + "prefab keys remain MISSING.STRINGS.UI.MP_SCREEN.*.");
    }

    private static int RequireAssemblyLocalizationRegistration(
        MethodDefinition onLoad)
    {
        bool constructsLocalization = onLoad.Body.Instructions.Any(
            instruction => instruction.OpCode.Code == Code.Newobj
                && instruction.Operand is MethodReference method
                && IsPLocalizationMethod(method, ".ctor"));
        int registerIndex = onLoad.Body.Instructions
            .Select((instruction, index) => (instruction, index))
            .Where(candidate => candidate.instruction.OpCode.Code
                is Code.Call or Code.Callvirt)
            .Where(candidate => candidate.instruction.Operand
                is MethodReference method
                && IsPLocalizationMethod(method, "Register")
                && method.Parameters.Count == 1
                && string.Equals(method.Parameters[0].ParameterType.FullName,
                    "System.Reflection.Assembly", StringComparison.Ordinal))
            .Select(candidate => candidate.index)
            .DefaultIfEmpty(-1)
            .First();

        Require(constructsLocalization && registerIndex >= 0,
            "MultiplayerMod.OnLoad is missing "
            + "PeterHan.PLib.Database.PLocalization.Register; expected it "
            + "to construct PLocalization and register the compiled assembly.");
        return registerIndex;
    }

    private static bool IsPLocalizationMethod(
        MethodReference method, string expectedName)
        => string.Equals(method.DeclaringType.FullName, LocalizationTypeName,
                StringComparison.Ordinal)
            && string.Equals(method.Name, expectedName,
                StringComparison.Ordinal);

    private static bool Calls(
        Instruction instruction,
        string declaringType,
        string methodName,
        string parameterType)
        => instruction.OpCode.Code is Code.Call or Code.Callvirt
            && instruction.Operand is MethodReference method
            && string.Equals(method.DeclaringType.FullName, declaringType,
                StringComparison.Ordinal)
            && string.Equals(method.Name, methodName, StringComparison.Ordinal)
            && method.Parameters.Count == 1
            && string.Equals(method.Parameters[0].ParameterType.FullName,
                parameterType, StringComparison.Ordinal);

    private static bool CallsCreateLocStringKeys(Instruction instruction)
        => instruction.OpCode.Code is Code.Call or Code.Callvirt
            && instruction.Operand is MethodReference method
            && string.Equals(method.DeclaringType.FullName, "LocString",
                StringComparison.Ordinal)
            && string.Equals(method.Name, "CreateLocStringKeys",
                StringComparison.Ordinal)
            && method.Parameters.Count == 2
            && string.Equals(method.Parameters[0].ParameterType.FullName,
                "System.Type", StringComparison.Ordinal);

    private static void RequireNoSingleScreenRegistration(
        AssemblyDefinition assembly)
    {
        bool loadsScreenType = AllTypes(assembly.MainModule.Types)
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions)
            .Any(instruction => instruction.OpCode.Code == Code.Ldtoken
                && instruction.Operand is TypeReference type
                && string.Equals(type.FullName, ScreenTypeName,
                    StringComparison.Ordinal));
        Require(!loadsScreenType,
            "Production assembly hard-codes typeof(STRINGS.UI.MP_SCREEN); "
            + "localization must register the ONI STRINGS root and then use "
            + "whole-assembly PLocalization.Register.");
    }

    private static TypeDefinition RequireType(
        AssemblyDefinition assembly, string expectedName)
    {
        TypeDefinition? type = AllTypes(assembly.MainModule.Types)
            .SingleOrDefault(candidate => string.Equals(
                candidate.FullName, expectedName, StringComparison.Ordinal));
        return type ?? throw new InvalidOperationException(
            "Production assembly is missing required type " + expectedName + ".");
    }

    private static MethodDefinition RequireMethod(
        TypeDefinition type, string methodName)
    {
        MethodDefinition? method = type.Methods.SingleOrDefault(candidate =>
            string.Equals(candidate.Name, methodName, StringComparison.Ordinal));
        return method ?? throw new InvalidOperationException(
            type.FullName + " is missing method " + methodName + ".");
    }

    private static void RequireLocStringDefinitions(TypeDefinition screen)
    {
        int count = AllTypes(new[] { screen })
            .SelectMany(type => type.Fields)
            .Count(field => string.Equals(field.FieldType.FullName,
                "LocString", StringComparison.Ordinal));
        Require(count > 0,
            "STRINGS.UI.MP_SCREEN contains no compiled LocString fields.");
    }

    private static IEnumerable<TypeDefinition> AllTypes(
        IEnumerable<TypeDefinition> roots)
    {
        foreach (TypeDefinition type in roots)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes))
                yield return nested;
        }
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition)
            throw new InvalidOperationException(failure);
    }
}
