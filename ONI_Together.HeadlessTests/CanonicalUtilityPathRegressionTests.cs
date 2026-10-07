using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalUtilityPathRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical utility path: mixed/existing/blueprint paths, symmetric edges, identity checks, preview isolation and codecs");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL canonical utility path: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyProductionPlannerAndAdapter();
        VerifyCodecs();
        VerifyNativeConstructionTransfer();
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeToolProposalIngress.Tools.cs"));
        var methods = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().ToDictionary(method => method.Identifier.ValueText);
        Require(methods["CaptureUtilityBuild"].ToString().Contains("isUtilityPath: true")
            && !methods["CaptureBuild"].ToString().Contains("isUtilityPath: true"),
            "only the utility path ingress may create path connections");
    }

    private static void VerifyProductionPlannerAndAdapter()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge");
        string[] sources = ["Build/BuildPlanning.cs", "Build/BuildCommit.cs", "Build/BuildValues.cs", "Build/BuildingMaterializer.cs",
            "Build/UtilityPathConnections.cs", "Entity/EntityIdentity.cs",
            "Native/Build/NativeBuildPlanningReadAdapter.cs", "Native/Build/NativeBuildPrefab.cs",
            "Native/Build/NativeBuildingNativeAdapter.cs", "Native/Build/NativeUtilityBuildingConnections.cs"];
        var trees = sources.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, path))))
            .ToList();
        trees.Add(CSharpSyntaxTree.ParseText(Fixture));
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("UtilityPath_" + Guid.NewGuid(), trees,
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var emitted = compilation.Emit(bytes);
        Require(emitted.Success, string.Join("; ", emitted.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("UtilityPathFixture")!.GetMethod("Run")!.Invoke(null, null);
    }

    private static void VerifyCodecs()
    {
        var proposal = new BuildProposal(0, [13, 14, 26], BuildOrientation.Neutral,
            "Wire", ["SandStone"], "DEFAULT_FACADE", 0, 7, true);
        var proposals = new BuildProposalCodec();
        int[] maximumPath = Enumerable.Range(0, UtilityPathConnections.MaximumCells).ToArray();
        var maximumProposal = new BuildProposal(0, maximumPath, BuildOrientation.Neutral,
            "Wire", ["SandStone"], "DEFAULT_FACADE", 0, 7, true);
        Require(proposals.TryDecode(proposals.Encode(maximumProposal), out var maximumDecoded, out _)
            && maximumDecoded.IsUtilityPath && maximumDecoded.Cells.SequenceEqual(maximumPath),
            "128-cell utility path did not roundtrip through the unchanged generic codec");
        Require(UtilityPathConnections.Create(maximumPath, 256).Length == 128,
            "utility helper rejected the 128-cell codec boundary");
        int[] oversizedPath = Enumerable.Range(0, UtilityPathConnections.MaximumCells + 1).ToArray();
        bool helperRejected = false;
        try { UtilityPathConnections.Create(oversizedPath, 256); }
        catch (ArgumentException) { helperRejected = true; }
        Require(helperRejected, "utility helper accepted 129 cells");
        bool codecRejected = false;
        try { proposals.Encode(new BuildProposal(0, oversizedPath, BuildOrientation.Neutral,
            "Wire", ["SandStone"], "DEFAULT_FACADE", 0, 7, true)); }
        catch (ArgumentException) { codecRejected = true; }
        Require(codecRejected, "generic codec accepted a 129-cell utility path");
        byte[] bytes = proposals.Encode(proposal).ToArray();
        Require(proposals.TryDecode(new ImmutablePayload(bytes), out var decoded, out _)
            && decoded.IsUtilityPath && decoded.Cells.SequenceEqual(proposal.Cells), "path proposal lost ordered cells");
        Require(proposals.TryDecode(new ImmutablePayload(bytes[..^1]), out decoded, out _)
            && !decoded.IsUtilityPath, "legacy ordinary build body is not compatible");
        Require(!proposals.TryDecode(new ImmutablePayload(bytes.Concat(new byte[] { 0 }).ToArray()), out _, out _),
            "proposal codec accepted an extra tail");

        var identity = new EntityLifecycleIdentity(41, 2,
            new EntityAllocationDescriptor(EntityFamily.Building, 102, 0));
        var commit = new BuildCommit(BuildMaterializationKind.Queued, 13, new WorldPosition(1, 1, 0),
            BuildOrientation.Neutral, "Wire", 102, ["SandStone"], 295, "DEFAULT_FACADE", 0, 7, 3, true, 0,
            identity, 6, true);
        var commits = new BuildCommitCodec();
        bytes = commits.Encode(commit).ToArray();
        Require(commits.TryDecode(new ImmutablePayload(bytes), out var restored, out _)
            && restored.ExistingUtility && restored.UtilityConnections == 6
            && restored.Identity.Equals(identity), "utility commit lost mask or existing identity");
        for (int removed = 1; removed < 5; removed++)
            Require(!commits.TryDecode(new ImmutablePayload(bytes[..^removed]), out _, out _),
                "commit codec accepted a partial utility tail");
        Require(commits.TryDecode(new ImmutablePayload(bytes[..^5]), out restored, out _)
            && !restored.ExistingUtility && restored.UtilityConnections == -1,
            "legacy ordinary build command is not compatible");
        Require(!commits.TryDecode(new ImmutablePayload(bytes.Concat(new byte[] { 0 }).ToArray()), out _, out _),
            "commit codec accepted an extra tail");
    }

    private static void VerifyNativeConstructionTransfer()
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(),
            "Assembly-CSharp.dll"));
        var constructable = game.MainModule.GetType("Constructable");
        static IEnumerable<MethodReference> Calls(MethodDefinition method) => method.Body.Instructions
            .Select(instruction => instruction.Operand).OfType<MethodReference>();
        var completed = constructable.Methods.Single(method => method.Name == "OnCompleteWork");
        var finish = constructable.Methods.Single(method => method.Name == "FinishConstruction");
        Require(Calls(completed).Any(call => call.Name == "get_Connections"
                && call.DeclaringType.Name == "KAnimGraphTileVisualizer")
            && Calls(completed).Any(call => call.Name == "FinishConstruction")
            && Calls(finish).Any(call => call.Name == "set_Connections"
                && call.DeclaringType.Name == "KAnimGraphTileVisualizer"),
            "native completion no longer transfers the blueprint connection mask");
        var assignment = finish.Body.Instructions.Single(instruction => instruction.Operand is MethodReference call
            && call.Name == "set_Connections" && call.DeclaringType.Name == "KAnimGraphTileVisualizer");
        Require(assignment.Previous.OpCode.Code == Mono.Cecil.Cil.Code.Ldarg_1,
            "native completion does not assign its captured connections argument");
        var visualizer = game.MainModule.GetType("KAnimGraphTileVisualizer");
        Require(Calls(visualizer.Methods.Single(method => method.Name == "UpdateConnections"))
                .Any(call => call.Name == "SetConnections")
            && visualizer.Fields.Single(field => field.Name == "_connections").CustomAttributes
                .Any(attribute => attribute.AttributeType.Name.Contains("Serialize", StringComparison.Ordinal)),
            "utility masks no longer update the native network or persist in saves");
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
