using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeProposalIncarnationRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS proposer incarnation: restarted same-peer histories, retained retries, strict conflicts, wire bounds and monotonic exhaustion");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL proposer incarnation: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        const string native = "GameBridge/Native/Harmony/";
        string[] callers = ["NativeToolProposalIngress.cs", "NativeToolProposalIngress.Capture.cs",
            "NativeToolProposalIngress.Tools.cs", "NativeSocialProposalIngress.cs",
            "NativeWorldResearchProposalIngress.cs", "NativeWorldSpeedProposalIngress.cs",
            "NativeDuplicantPriorityProposalIngress.cs", "NativeSkillMasteryProposalIngress.cs",
            "NativeReceptacleProposalIngress.cs", "NativeFabricatorProposalIngress.cs", "NativeUprootProposalIngress.cs",
            "NativeBuildingEnabledPolicyApi.cs", "NativeAssignmentProposalIngress.cs", "NativeFilterDockProposalIngress.cs"];
        foreach (string name in callers)
        {
            var syntax = CSharpSyntaxTree.ParseText(Read(native + name)).GetRoot();
            foreach (var proposal in syntax.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                         .Where(node => node.Type.ToString() == "NativeProposal"))
            {
                string key = proposal.ArgumentList!.Arguments[1].Expression.ToString();
                Require(key.StartsWith("NativeProposalCausalKeys.Next(", StringComparison.Ordinal)
                    || key.StartsWith("NextCausalKey(", StringComparison.Ordinal), name + " bypassed the shared proposer identity");
            }
            foreach (var key in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                         .Where(method => method.Identifier.ValueText == "NextCausalKey"))
                Require(key.ToString().Contains("NativeProposalCausalKeys.Next(", StringComparison.Ordinal),
                    name + " retained a resettable local counter");
            Require(!syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(call => call.Expression.ToString() == "Interlocked.Increment"), name + " retained a local causal counter");
        }
        string[] actualProducers = Directory.GetFiles(Path.Combine(root, "GameBridge/Native"), "*.cs", SearchOption.AllDirectories)
            .Where(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot().DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>().Any(node => node.Type.ToString() == "NativeProposal"))
            .Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;
        string[] coveredProducers = callers.Where(name => Read(native + name).Contains("new NativeProposal(", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToArray();
        Require(actualProducers.SequenceEqual(coveredProducers), "new native proposal producer is outside incarnation coverage");

        string Method(string path, string name) => CSharpSyntaxTree.ParseText(Read(path)).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == name).ToString();
        string Class(string path, string name) => CSharpSyntaxTree.ParseText(Read(path)).GetRoot()
            .DescendantNodes().OfType<ClassDeclarationSyntax>().Single(type => type.Identifier.ValueText == name).ToString();
        // Execute the production coordinator's entire causal admission method.
        // Tick scheduling and egress are recording ports; no duplicate-check body
        // is reimplemented in the fixture.
        string fixture = Fixture.Replace("/* COMMIT */", Method("Host/HostAuthorityCommandCommit.cs", "CommitProposalLocked"))
            .Replace("/* CAUSAL_ID */", Method("Host/HostAuthorityCoordinator.cs", "CreateCausalCommitmentId"))
            .Replace("/* RECORD */", Class("Host/HostAuthorityReplaySeed.cs", "CausalCommitRecord"))
            .Replace("/* SNAPSHOT */", Class("Host/Admission/IntentContracts.cs", "HostPlanningSnapshot"))
            .Replace("/* OUTCOME */", Class("Host/HostAuthorityOutcomes.cs", "AuthorityProposalOutcome"));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(NativeProposal).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ProposalIncarnation_" + Guid.NewGuid(),
            new[] { fixture, Read(native + "NativeProposalCausalKeys.cs") }.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "production incarnation fixture: " + string.Join("; ",
            result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("ProposalIncarnationProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
