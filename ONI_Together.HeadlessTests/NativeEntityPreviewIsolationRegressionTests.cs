using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeEntityPreviewIsolationRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS native preview pre-spawn thermal and identity isolation"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL native preview isolation: " + error); return 1; }
    }

    internal static void Verify()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string source = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/NativeEntityPreviewIsolation.cs"));
        VerifyNativeBoundary();
        VerifyInstall(root);
        var compilation = CSharpCompilation.Create("NativePreview_" + Guid.NewGuid(),
            new[] { source, Fixture }.Select(text => CSharpSyntaxTree.ParseText(text)),
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "production preview isolation fixture failed: " + string.Join("; ", result.Diagnostics));
        Assembly assembly = Assembly.Load(bytes.ToArray());
        try { assembly.GetType("Probe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }

    private static void VerifyNativeBoundary()
    {
        string managed = ModAssemblyFixture.ResolveGameLibs();
        using AssemblyDefinition game = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp.dll"));
        using AssemblyDefinition firstpass = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp-firstpass.dll"));
        TypeDefinition templates = game.MainModule.Types.Single(type => type.Name == "EntityTemplates");
        MethodDefinition factory = templates.Methods.Single(method => method.Name == "CreateAndRegisterPreview");
        Require(factory.IsStatic && factory.ReturnType.FullName == "UnityEngine.GameObject"
            && factory.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(new[] {
                "System.String", "KAnimFile", "System.String", "ObjectLayer", "System.Int32", "System.Int32" }),
            "native preview factory exact ABI drifted");
        Require(Calls(factory, "EntityTemplates", "CreatePlacedEntity") && Calls(factory, "Assets", "AddPrefab"),
            "native preview factory no longer creates and registers the placed-entity prefab");
        var removals = factory.Body.Instructions.Select(instruction => instruction.Operand)
            .OfType<GenericInstanceMethod>().Where(method => method.Name == "UpdateComponentRequirement")
            .SelectMany(method => method.GenericArguments).Select(type => type.Name).ToArray();
        Require(removals.Contains("KSelectable") && removals.Contains("SaveLoadRoot") && !removals.Contains("SimTemperatureTransfer"),
            "native preview component-removal baseline changed; re-audit its physical effects");
        MethodDefinition createTemplates = templates.Methods.Single(method => method.Name == "CreateTemplates");
        Require(createTemplates.Body.Instructions.Select(instruction => instruction.Operand).OfType<GenericInstanceMethod>()
            .Any(method => method.Name == "AddComponent" && method.GenericArguments.Single().Name == "SimTemperatureTransfer"),
            "native base entity no longer contributes the preview's thermal component");
        MethodDefinition setPreview = game.MainModule.Types.Single(type => type.Name == "PlantablePlot")
            .Methods.Single(method => method.Name == "SetPreview");
        Require(Calls(setPreview, "GameUtil", "KInstantiate") && Calls(setPreview, "GameObject", "SetActive"),
            "native plant preview no longer clones and activates its preview prefab");
        foreach (MethodDefinition method in new[] { factory, createTemplates,
            templates.Methods.Single(candidate => candidate.Name == "ConfigBasicEntity"),
            templates.Methods.Single(candidate => candidate.Name == "ConfigPlacedEntity") })
            Require(!method.Body.Instructions.Any(instruction => instruction.OpCode == OpCodes.Stfld
                && instruction.Operand is FieldReference field
                && (field.Name == "instantiateFn" || field.Name == "prefabInitFn" || field.Name == "prefabSpawnFn")),
                "native preview construction added an unreviewed spawn/instantiate callback");
        MethodDefinition assetRegistration = game.MainModule.Types.Single(type => type.Name == "Assets")
            .Methods.Single(method => method.Name == "AddPrefab");
        Require(!Calls(assetRegistration, "GameObject", "SetActive") && !Calls(assetRegistration, "KMonoBehaviour", "Spawn"),
            "Assets.AddPrefab must not activate or spawn a preview before factory isolation");
        MethodDefinition uiState = game.MainModule.Types.Single(type => type.Name == "ReceptacleSideScreen")
            .Methods.Single(method => method.Name == "UpdateState");
        var uiInstructions = uiState.Body.Instructions;
        int previewCall = uiInstructions.ToList().FindIndex(instruction => instruction.Operand is MethodReference call && call.Name == "SetPreview");
        int depositTest = uiInstructions.ToList().FindLastIndex(instruction => instruction.Operand is MethodReference call && call.Name == "CanDepositEntity");
        Require(previewCall >= 0 && depositTest > previewCall,
            "native selected row must create its preview before checking seed availability/Plant eligibility");
        TypeDefinition transfer = game.MainModule.Types.Single(type => type.Name == "SimTemperatureTransfer");
        Require(Calls(transfer.Methods.Single(method => method.Name == "OnSpawn"), "SimTemperatureTransfer", "SimRegister")
            && Calls(transfer.Methods.Single(method => method.Name == "SimRegister"), "SimMessages", "AddElementChunk"),
            "native preview thermal registration path changed");
        TypeDefinition util = firstpass.MainModule.Types.Single(type => type.FullName == "Util");
        MethodDefinition instantiate = util.Methods.Single(method => method.Name == "KInstantiate" && method.Parameters.Count == 7);
        Require(instantiate.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(new[] {
                "UnityEngine.GameObject", "UnityEngine.Vector3", "UnityEngine.Quaternion", "UnityEngine.GameObject", "System.String", "System.Boolean", "System.Int32" })
            && instantiate.Parameters[5].Name == "initialize_id", "native preview instantiation exact ABI drifted");
        Require(Calls(instantiate, "KPrefabID", "GetUniqueID") && Calls(instantiate, "KPrefabIDTracker", "Register"),
            "native instantiated preview no longer consumes and registers gameplay identity");
        Require(Calls(instantiate, "KPrefabID", "RunInstantiateFn") && !Calls(instantiate, "GameObject", "SetActive"),
            "native clone must run instantiate callbacks and return before activation");
        MethodDefinition requirement = util.Methods.Single(method => method.Name == "UpdateComponentRequirement");
        Require(Calls(requirement, "Object", "DestroyImmediate"), "preview removal must happen synchronously before activation");
    }

    private static void VerifyInstall(string root)
    {
        string bootstrap = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs"));
        string catalog = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        Require(bootstrap.Contains("NativeEntityPreviewIsolation.Install(harmony, catalog);", StringComparison.Ordinal)
            && catalog.Contains("RegisterInfrastructure(\"preview.factory\"", StringComparison.Ordinal)
            && catalog.Contains("RegisterInfrastructure(\"preview.instantiate\"", StringComparison.Ordinal),
            "preview isolation must be installed through the production ABI catalog");
        Require(!File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/NativeEntityPreviewIsolation.cs"))
            .Contains("#if DEBUG", StringComparison.Ordinal), "preview isolation cannot depend on Debug");
    }

    private static bool Calls(MethodDefinition method, string type, string name)
        => method.Body.Instructions.Any(instruction => instruction.Operand is MethodReference call
            && call.DeclaringType.Name == type && call.Name == name);
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
