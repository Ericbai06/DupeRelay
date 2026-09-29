using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class HostCanonicalBootstrapTickContractTests
{
    internal static int RunCli()
    {
        try
        {
            HostLoadingRoutesOnlyExactCanonicalBootstrapTicks();
            Console.WriteLine("PASS host canonical bootstrap tick contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host canonical bootstrap tick contract: " + error);
            return 1;
        }
    }

    private static void HostLoadingRoutesOnlyExactCanonicalBootstrapTicks()
    {
        string coordinator = Source(
            "Multiplayer/Host/HostAuthorityCoordinator.cs");
        string coordinatorType = Type(coordinator, "HostAuthorityCoordinator");
        Require(coordinatorType, "public bool IsCanonicalRestoreScheduled");
        RequireOrdered(
            Property(coordinatorType, "IsCanonicalRestoreScheduled"),
            "_cut.IsRestoreScheduled");

        string cut = Source(
            "Multiplayer/Host/Joining/CanonicalCutCoordinator.cs");
        Require(cut, "internal bool IsRestoreScheduled");
        RequireOrdered(
            Property(Type(cut, "CanonicalCutCoordinator"),
                "IsRestoreScheduled"),
            "_state == CanonicalCutState.RestoreScheduled");

        string slot = Source(
            "Multiplayer/Integration/Bootstrap/HostAuthoritySessionSlot.cs");
        string slotType = Type(slot, "HostAuthoritySessionSlot");
        Require(slotType, "internal bool IsCanonicalRestoreScheduled");
        RequireOrdered(
            Property(slotType, "IsCanonicalRestoreScheduled"),
            "return RequireBound().IsCanonicalRestoreScheduled;");

        string gate = Source(
            "Multiplayer/Integration/Bootstrap/WorldLoadDispatchGate.cs");
        string gateType = Type(gate, "WorldLoadDispatchGate");
        string bootstrapGate = Method(
            gateType, "CanRouteHostCanonicalBootstrapTick");
        RequireOrdered(
            bootstrapGate,
            "_phase == WorldLoadDispatchPhase.Loading",
            "_host.IsCanonicalRestoreScheduled");
        RequireAbsent(bootstrapGate, "WorldLoadDispatchPhase.Live");
        RequireAbsent(bootstrapGate, "PublishHostActivation");

        string loop = Source(
            "Multiplayer/Integration/Bootstrap/PersistentSimulationLoop.cs");
        string loopType = Type(loop, "PersistentSimulationLoop");
        string begin = Method(loopType, "Begin");
        RequireOrdered(
            begin,
            "_roles.TryGet(out MultiplayerRuntimeRole role)",
            "bool hostBootstrap = role == MultiplayerRuntimeRole.Host",
            "_dispatch.CanRouteHostCanonicalBootstrapTick()",
            "_dispatch.Phase != WorldLoadDispatchPhase.Live && !hostBootstrap",
            "ISimulationLoopSink selected = role == MultiplayerRuntimeRole.Host");
        Require(begin, "selected.Begin(invocation)");

        string hostLoop = Source("Multiplayer/Host/Simulation/TickAuthority.cs");
        string hostLoopType = Type(hostLoop, "HostSimulationLoop");
        string hostBegin = Method(hostLoopType, "Begin");
        RequireOrdered(
            hostBegin,
            "var armed = invocation as NativeSimulationInvocation.ArmedCanonicalPlan",
            "if (armed == null)",
            "_authority.BeginTick(");

        string proposal = Method(gateType, "DispatchProposal");
        RequireOrdered(
            proposal,
            "_phase != WorldLoadDispatchPhase.Live",
            "return GateDispatchStatus.Quarantined;");

        // Re-pinned, not weakened. This used to require the same phase clause
        // on a DispatchPresentation method; the presentation plane was retired
        // (ProductionPresentationPlane, ProductionPresentationContracts and
        // NativeProductionPresentationPort are all gone from the tree) and the
        // contract had been pinning a method that no longer exists, so the CLI
        // failed on every run nobody made. What is left to guard is that it
        // stays retired, and that the gate's other dispatch seam is at least as
        // strict as the proposal one: a Ready commit is only accepted while the
        // world is Loading, and is refused rather than quarantined otherwise.
        foreach (string retired in new[]
                 {
                     "Multiplayer/Integration/Presentation/ProductionPresentationPlane.cs",
                     "Multiplayer/GameBridge/Composition/ProductionPresentationContracts.cs",
                     "Multiplayer/GameBridge/Native/Composition/NativeProductionPresentationPort.cs"
                 })
        {
            if (File.Exists(Path.Combine(
                    FindRepositoryRoot(), "ONI_Together", retired)))
                throw Failure("a retired presentation plane source is back: " + retired);
        }
        RequireAbsent(gateType, "DispatchPresentation");

        string readyCommitted = Method(gateType, "DispatchReadyCommitted");
        RequireOrdered(
            readyCommitted,
            "_phase == WorldLoadDispatchPhase.Terminal",
            "return GateDispatchStatus.Terminal;",
            "_phase != WorldLoadDispatchPhase.Loading",
            "return GateDispatchStatus.Rejected;");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();

    private static string Property(string type, string propertyName)
        => Parse(type).DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == propertyName).ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void Require(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            return;
        throw Failure("missing required token: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0)
                throw Failure("missing or out-of-order token: " + token);
            previous = current;
        }
    }

    private static void RequireAbsent(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            return;
        throw Failure("forbidden token in bootstrap gate: " + token);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw Failure("could not locate ONI_Together repository root");
    }

    private static InvalidOperationException Failure(string detail)
        => new("host canonical bootstrap tick contract: " + detail);
}
