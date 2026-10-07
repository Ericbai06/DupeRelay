using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeFabricatorProposalIngressRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS fabricator queues: v1 action intents, rapid clicks, native infinite semantics, exact permits and private production effects");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL fabricator queues: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        VerifyCore();
    }

    private static void VerifyCore()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string Read(string name) => File.ReadAllText(Path.Combine(root, name));
        var handlers = CSharpSyntaxTree.ParseText(Read("World/NativeBuildingConfigurationHandlers.cs")).GetRoot();
        MethodDeclarationSyntax Method(string name) => handlers.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);
        var apply = Method("Apply");
        string recipeBranch = apply.Body!.Statements.OfType<IfStatementSyntax>().Single(statement =>
            statement.Condition.ToString() == "commit.Kind == BuildingConfigurationKind.RecipeQueue").ToString();
        Require(apply.ToString().IndexOf("commit.Kind == BuildingConfigurationKind.RecipeQueue", StringComparison.Ordinal)
                < apply.ToString().IndexOf("Handlers.TryGetValue", StringComparison.Ordinal),
            "recipe ids colliding with generic configuration hashes must still use the recipe route");
        Require(Method("RequireSupportedExactTarget").ToString().Contains("NativeFabricatorQueuePolicy.RequireSupported"),
            "authoritative configuration admission does not validate recipe actions");
        string fixture = Fixture.Replace("/* RECIPE_BRANCH */", recipeBranch, StringComparison.Ordinal)
            .Replace("/* APPLY_EXACT_RECIPE */", Method("ApplyExactRecipe").ToString(), StringComparison.Ordinal);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(BuildingConfigurationProposal).Assembly.Location).Append(typeof(Harmony).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("FabricatorIngress_" + Guid.NewGuid(),
            new[] { fixture, Read("Harmony/NativeProposalCausalKeys.cs"), Read("Harmony/NativeFabricatorProposalIngress.cs"),
                Read("World/NativeFabricatorQueuePolicy.cs"), Read("World/NativeBuildingConfigurationAdmissionPort.cs") }
                .Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, string.Join("; ", result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("FabricatorIngressProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
        VerifyNativeBody();
    }

    private static void VerifyNativeBody()
    {
        Type fabricator = Type.GetType("ComplexFabricator, Assembly-CSharp", true)!;
        Type helper = typeof(BuildingConfigurationProposal).Assembly.GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeFabricatorProposalIngress", true)!;
        var validate = helper.GetMethod("Validate", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (string name in new[] { "SetRecipeQueueCount", "IncrementRecipeQueueCount", "DecrementRecipeQueueCount" })
        {
            var method = fabricator.GetMethod(name, BindingFlags.Public | BindingFlags.Instance)!;
            var body = PatchProcessor.GetOriginalInstructions(method).ToArray();
            validate.Invoke(null, [method, body]);
            var changed = body.Where(instruction => instruction.operand is not MethodInfo call
                || call.Name != "RefreshQueue").ToArray();
            bool rejected = false;
            try { validate.Invoke(null, [method, changed]); }
            catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { rejected = true; }
            Require(rejected, "native queue guard accepted a body missing RefreshQueue");
        }
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        var type = game.MainModule.GetType("ComplexFabricator");
        var cctor = type.Methods.Single(method => method.Name == ".cctor");
        var max = cctor.Body.Instructions.Single(instruction => instruction.Operand is FieldReference field
            && field.Name == "MAX_QUEUE_SIZE");
        var infinite = cctor.Body.Instructions.Single(instruction => instruction.Operand is FieldReference field
            && field.Name == "QUEUE_INFINITE");
        Require(Convert.ToInt32(max.Previous.Operand) == 99
            && infinite.Previous.OpCode.Code == Mono.Cecil.Cil.Code.Ldc_I4_M1,
            "native finite/infinite queue constants changed");
        Require(type.Methods.Single(method => method.Name == "DecrementRecipeQueueCountInternal").IsPrivate
            && type.Methods.Single(method => method.Name == "SetRecipeQueueCountInternal").IsPrivate,
            "production consumption or copied settings no longer use private methods");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
