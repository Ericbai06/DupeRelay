using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeWorldProposalIngressRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS native world research and speed proposals preserve ordered queue and pause semantics");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL native world proposal ingress: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        using var gameAssemblies = GameAssemblyResolver.Install();
        CheckWire();
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        var ports = CSharpSyntaxTree.ParseText(Read("GameBridge/Native/World/NativeWorldStateCommandPorts.cs")).GetRoot();
        string Apply(string type) => ports.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "Apply" && m.ParameterList.Parameters.Count == 1
                && m.ParameterList.Parameters[0].Type!.ToString() == type).ToString();
        string fixture = Fixture.Replace("/* RESEARCH_APPLY */", Apply("ResearchCommit"), StringComparison.Ordinal)
            .Replace("/* SPEED_APPLY */", Apply("GameplaySpeedCommit"), StringComparison.Ordinal);
        string[] sources = [fixture,
            Read("GameBridge/Native/Harmony/NativeProposalCausalKeys.cs"),
            Read("GameBridge/Native/Harmony/NativeWorldResearchProposalIngress.cs"),
            Read("GameBridge/Native/Harmony/NativeWorldSpeedProposalIngress.cs"),
            Read("GameBridge/Native/Simulation/CanonicalGameplayPause.cs")];
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(typeof(ResearchProposal).Assembly.Location)
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("WorldIngress_" + Guid.NewGuid(),
            sources.Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success)
            throw new InvalidOperationException("production ingress fixture compilation: "
                + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try
        {
            Assembly.Load(bytes.ToArray()).GetType("WorldIngressProbe")!.GetMethod("Run")!.Invoke(null, null);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(error.InnerException.Message, error.InnerException);
        }
    }

    private static void CheckWire()
    {
        var research = new WorldProposalCodec<ResearchProposal>();
        foreach (ResearchProposal proposal in new[]
                 { new ResearchProposal("BasicFarming"), new ResearchProposal("PowerRegulation", false), new ResearchProposal(null!, false) })
        {
            ImmutablePayload encoded = research.Encode(proposal);
            Require(research.TryDecode(encoded, out var decoded, out _)
                && decoded.TechnologyId == proposal.TechnologyId && decoded.ClearQueue == proposal.ClearQueue,
                "research set/clear and queue flag must survive wire encoding");
            byte[] old = encoded.ToArray(); old[0] = 1;
            Require(!research.TryDecode(new ImmutablePayload(old), out _, out _), "research v1 schema must be rejected");
        }
        var speed = new WorldProposalCodec<GameplaySpeedProposal>();
        var selection = new GameplaySpeedProposal(GameplaySpeed.Triple, true);
        ImmutablePayload bytes = speed.Encode(selection);
        Require(speed.TryDecode(bytes, out var restored, out _)
            && restored.Speed == GameplaySpeed.Triple && restored.PreservePause, "speed selection flag must survive wire");
        byte[] oldSpeed = bytes.ToArray(); oldSpeed[0] = 1;
        Require(!speed.TryDecode(new ImmutablePayload(oldSpeed), out _, out _), "speed v1 schema must be rejected");
        var researchCommitCodec = new WorldCommandCodec<ResearchCommit>();
        var clear = new ResearchCommit(null!, new StateRevisionTransition(0, 1), false);
        Require(researchCommitCodec.TryDecode(researchCommitCodec.Encode(clear), out var decodedClear, out _)
            && decodedClear.TechnologyId == null && !decodedClear.ClearQueue
            && decodedClear.Revision.CommittedRevision == 1, "research commit must preserve clear and queue semantics");
        var speedCommitCodec = new WorldCommandCodec<GameplaySpeedCommit>();
        var selected = new GameplaySpeedCommit(GameplaySpeed.Double, new StateRevisionTransition(1, 2), true);
        Require(speedCommitCodec.TryDecode(speedCommitCodec.Encode(selected), out var decodedSpeed, out _)
            && decodedSpeed.Speed == GameplaySpeed.Double && decodedSpeed.PreservePause
            && decodedSpeed.Revision.CommittedRevision == 2, "speed commit must preserve pause semantics");
        Require(WorldContractIds.ResearchProposal.Value.EndsWith(".v2", StringComparison.Ordinal)
            && WorldContractIds.ResearchCommit.Value.EndsWith(".v2", StringComparison.Ordinal)
            && WorldContractIds.GameplaySpeedProposal.Value.EndsWith(".v2", StringComparison.Ordinal)
            && WorldContractIds.GameplaySpeedCommit.Value.EndsWith(".v2", StringComparison.Ordinal),
            "changed payloads must use versioned registry identities");
        Require(new WorldCommandCodec<ResearchCommit>().SchemaVersion == 2
            && new WorldCommandCodec<GameplaySpeedCommit>().SchemaVersion == 2
            && new WorldCommandCodec<RedAlertCommit>().SchemaVersion == 1,
            "only changed world contracts must advance schema");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
