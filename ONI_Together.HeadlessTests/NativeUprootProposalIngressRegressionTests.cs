using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeUprootProposalIngressRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS uproot: UI mark/cancel, normal MCP dig before PlaceDig, v1 bool arguments, exact permits and native restoration effects"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL uproot ingress: " + error); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        VerifyCore();
    }

    private static void VerifyCore()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        var handlers = CSharpSyntaxTree.ParseText(Read("World/NativeBuildingConfigurationHandlers.cs")).GetRoot();
        var apply = handlers.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == "Apply");
        string branch = apply.Body!.Statements.OfType<IfStatementSyntax>().Single(statement =>
            statement.Condition.ToString().Contains("NativeUprootProposalIngress.IsConfiguration", StringComparison.Ordinal)).ToString();
        string fixture = Fixture.Replace("/* UPROOT_BRANCH */", branch, StringComparison.Ordinal)
            .Replace("/* DIG_DRAG */", NativeDigDrag, StringComparison.Ordinal)
            .Replace("/* MARK_FOR_DIG */", NativeMarkForDigBody, StringComparison.Ordinal);
        var targets = CSharpSyntaxTree.ParseText(Read("NativeTargetHandlePort.cs")).GetRoot();
        string TargetMethod(string name, Func<MethodDeclarationSyntax, bool>? filter = null) => targets.DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == name && (filter == null || filter(method))).ToString();
        fixture = fixture.Replace("/* NATIVE_BIND */", TargetMethod("Bind"), StringComparison.Ordinal)
            .Replace("/* NATIVE_CAPTURE */", TargetMethod("TryCapture", method => method.ParameterList.Parameters[0].Type!.ToString() == "GameObject"), StringComparison.Ordinal)
            .Replace("/* TO_TARGET */", TargetMethod("ToTarget"), StringComparison.Ordinal)
            .Replace("/* OBSERVE_BINDING */", TargetMethod("ObserveBinding"), StringComparison.Ordinal);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(BuildingConfigurationProposal).Assembly.Location).Append(typeof(Harmony).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("UprootIngress_" + Guid.NewGuid(),
            new[] { fixture, NativeDigAction, NativeMarkAction, Read("Harmony/NativeUprootProposalIngress.cs"),
                Read("Harmony/NativeProposalCausalKeys.cs"), Read("World/NativeBuildingConfigurationAdmissionPort.cs") }
                .Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Require(result.Success, "production uproot fixture: " + string.Join("; ", result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("UprootIngressProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
        VerifyNativeMethods();
    }

    private static void VerifyNativeMethods()
    {
        Type helper = typeof(BuildingConfigurationProposal).Assembly.GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeUprootProposalIngress", true)!;
        MethodInfo proposalGuard = helper.GetMethod("ValidateProposal", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo effectGuard = helper.GetMethod("ValidateNativeEffect", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo transpile = helper.GetMethod("IsolateNativeMark", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var point in new[] { ("Uprootable", "MarkForUproot", proposalGuard), ("Uprootable", "OnClickCancelUproot", proposalGuard),
                     ("Uprootable", "OnSpawn", effectGuard), ("Constructable", "PlaceDiggables", effectGuard) })
        {
            Type type = Type.GetType(point.Item1 + ", Assembly-CSharp", true)!;
            MethodInfo method = type.GetMethod(point.Item2, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!;
            CodeInstruction[] body = PatchProcessor.GetOriginalInstructions(method).ToArray();
            point.Item3.Invoke(null, [method, body]);
            if (point.Item3 == effectGuard)
            {
                var changed = ((IEnumerable<CodeInstruction>)transpile.Invoke(null, [body.Select(instruction => instruction.Clone()).ToArray(), method])!).ToArray();
                Require(changed.Count(instruction => instruction.operand is MethodInfo call && call.DeclaringType == helper
                    && call.Name == (point.Item1 == "Constructable" ? "RunConstructionMark" : "RunNativeMark")) == 1, "native effect did not replace its unique mark call");
                bool refused = false;
                try { effectGuard.Invoke(null, [method, body.Where(instruction => instruction.operand is not MethodInfo call || call.Name != "MarkForUproot").ToArray()]); }
                catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { refused = true; }
                Require(refused, "native effect guard accepted missing mark callsite");
            }
        }
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        var drag = game.MainModule.GetType("DigTool").Methods.Single(method => method.Name == "OnDragTool").Body.Instructions;
        int uproot = drag.Select((instruction, index) => (instruction, index)).Single(pair => pair.instruction.Operand is MethodReference call && call.Name == "Uproot").index;
        int dig = drag.Select((instruction, index) => (instruction, index)).Single(pair => pair.instruction.Operand is MethodReference call && call.Name == "Dig").index;
        Require(uproot < dig, "actual native DigTool no longer uproots before digging");
        var entity = game.MainModule.GetType("Klei.Input.MarkCellDigAction").Methods.Single(method => method.Name == "EntityDig");
        Require(entity.Body.Instructions.Count(instruction => instruction.Operand is MethodReference call && call.Name == "MarkForDig") == 1,
            "normal native dig action no longer marks the entity");
        Require(game.MainModule.GetType("Uprootable").Methods.Single(method => method.Name == "MarkForDig").Body.Instructions
            .Count(instruction => instruction.Operand is MethodReference call && call.Name == "MarkForUproot") == 1, "native mark forwarding changed");
    }

    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
