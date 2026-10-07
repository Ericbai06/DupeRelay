using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeDuplicantPriorityIngressRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS personal priority submits once and applies through its exact execution permit"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL personal priority ingress: " + error); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        string apply = CSharpSyntaxTree.ParseText(Read("GameBridge/Native/Social/NativePolicyNativePorts.cs"))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "SetPriority").ToString();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(typeof(DuplicantPriorityProposal).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("PersonalPriority_" + Guid.NewGuid(),
            new[] { Fixture.Replace("/* SET_PRIORITY */", apply, StringComparison.Ordinal),
                Read("GameBridge/Native/Harmony/NativeProposalCausalKeys.cs"),
            Read("GameBridge/Native/Harmony/NativeDuplicantPriorityProposalIngress.cs") }
                .Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException("personal priority fixture compilation: "
            + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("PersonalPriorityProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }

        // Check the compiled installer and executor as well as the prefix behavior.
        using var production = AssemblyDefinition.ReadAssembly(typeof(DuplicantPriorityProposal).Assembly.Location);
        var bootstrap = production.MainModule.GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap");
        var install = bootstrap.Methods.Single(m => m.Name == "PatchSocialProposalIngress");
        if (!install.Body.Instructions.Any(i => Equals(i.Operand, "social.policy.duplicant-priority"))
            || !install.Body.Instructions.Any(i => Equals(i.Operand, "SetPersonalPriorityPrefix")))
            throw new InvalidOperationException("personal priority prefix is not installed in production");
        var ports = production.MainModule.GetType("ONI_Together.Multiplayer.GameBridge.Native.Social.NativePolicyNativePorts");
        var calls = ports.Methods.Single(m => m.Name == "SetPriority").Body.Instructions
            .Select(i => i.Operand).OfType<MethodReference>().ToArray();
        if (!calls.Any(m => m.Name == "PermitExecution") || !calls.Any(m => m.Name == "SetPersonalPriority"))
            throw new InvalidOperationException("personal priority executor must acquire its permit before the native setter");
    }
}
