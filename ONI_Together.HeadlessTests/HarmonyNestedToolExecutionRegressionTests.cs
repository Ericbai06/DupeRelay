using System.Reflection;
using Mono.Cecil;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Executes the production permit, mutation gate and proposal bridge. The native
/// callback sequence is supplied by the fixture; real Unity objects are not
/// instantiated in this process. The compiled native port is checked separately
/// so a correct permit implementation cannot hide a missing production caller.
/// </summary>
internal static class HarmonyNestedToolExecutionRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS nested tool execution: peer replay, layered buildings, cancel branches, proposal count and permit boundaries");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL nested tool execution: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyPeersReplayEveryLayerWithoutAnotherProposal();
        VerifyExactNestedCatalogAndNativeCaller();
        VerifyPermitBoundaries();
        VerifyContextAndThreadBoundaries();
        VerifyExceptionCleanupAndStandaloneLifecycleCommands();
    }

    private static void VerifyPeersReplayEveryLayerWithoutAnotherProposal()
    {
        foreach (CellDragToolKind kind in new[]
                 { CellDragToolKind.Deconstruct, CellDragToolKind.Cancel })
        {
            var host = new Fixture();
            var client = new Fixture();
            HarmonyIngressBinding root = client.Tools.CellDrag(kind);
            Require(client.Enter(root) == HarmonyCallDisposition.SkipOriginal,
                "a client gesture executed before its canonical command");
            Require(client.Sink.Count == 1 && client.Captures == 1,
                "one client gesture must submit exactly one proposal");
            var hostEvents = Replay(host, kind, CommandExecutionMode.Live);
            var clientEvents = Replay(client, kind, CommandExecutionMode.Live);
            Require(hostEvents.SequenceEqual(clientEvents),
                "host and client produced different building callback sequences");
            Require(hostEvents.Count == (kind == CellDragToolKind.Deconstruct ? 8 : 10),
                "not every layer in both selected cells executed");
            Require(host.Sink.Count == 0 && host.Captures == 0
                    && client.Sink.Count == 1 && client.Captures == 1,
                "nested command execution captured or submitted another proposal");
            var replay = new Fixture();
            Require(Replay(replay, kind, CommandExecutionMode.TailReplay)
                    .SequenceEqual(hostEvents),
                "tail replay produced a different nested callback sequence");
        }
    }

    private static List<string> Replay(
        Fixture fixture, CellDragToolKind kind, CommandExecutionMode mode)
    {
        var events = new List<string>();
        HarmonyIngressBinding root = fixture.Tools.CellDrag(kind);
        // Three objects share each cell. Cancellation reaches both a completed
        // building's Deconstructable and unfinished Constructable callbacks.
        foreach (int cell in new[] { 541, 542 })
        {
            using IDisposable execution = fixture.Gate.EnterExecution(
                Context(root, tick: 100, sequence: cell, mode: mode));
            using IDisposable permit = fixture.Issuer.PermitExecution(
                root, fixture.Tools.CellDragNestedIngresses(kind));
            Run(root, cell + ":root");
            foreach (string layer in new[] { "building", "backwall", "conduit" })
                Run(fixture.Lifecycle(kind == CellDragToolKind.Deconstruct
                        ? BuildingLifecycleAction.QueueDeconstruction
                        : BuildingLifecycleAction.CancelDeconstruction),
                    cell + ":" + layer);
            if (kind == CellDragToolKind.Cancel)
                Run(fixture.Lifecycle(BuildingLifecycleAction.CancelConstruction),
                    cell + ":unfinished");
        }
        return events;

        void Run(HarmonyIngressBinding ingress, string target)
        {
            Require(fixture.Enter(ingress) == HarmonyCallDisposition.RunOriginal,
                "canonical native callback was skipped: " + ingress.TargetId);
            events.Add(target + ":" + ingress.TargetId);
        }
    }

    private static void VerifyExactNestedCatalogAndNativeCaller()
    {
        var fixture = new Fixture();
        foreach (CellDragToolKind kind in Enum.GetValues<CellDragToolKind>())
        {
            HarmonyIngressBinding[] expected = kind switch
            {
                CellDragToolKind.Deconstruct =>
                    [fixture.Lifecycle(BuildingLifecycleAction.QueueDeconstruction)],
                CellDragToolKind.Cancel =>
                    [fixture.Lifecycle(BuildingLifecycleAction.CancelDeconstruction),
                     fixture.Lifecycle(BuildingLifecycleAction.CancelConstruction)],
                _ => []
            };
            Require(fixture.Tools.CellDragNestedIngresses(kind).SequenceEqual(expected),
                "cell-drag nested catalog widened or omitted a callback: " + kind);
        }
        using var assembly = AssemblyDefinition.ReadAssembly(
            typeof(HarmonyExecutionPermitIssuer).Assembly.Location);
        TypeDefinition ports = assembly.MainModule.GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.NativeToolCommandPorts");
        MethodDefinition apply = ports.Methods.Single(method =>
            method.Name.EndsWith("ICellDragToolNativePort.Apply", StringComparison.Ordinal));
        MethodReference[] calls = apply.Body.Instructions.Select(item => item.Operand)
            .OfType<MethodReference>().ToArray();
        Require(calls.Count(method => method.Name == "CellDragNestedIngresses") == 1,
            "native cell-drag execution does not obtain the declared nested callbacks");
        Require(calls.Count(method => method.Name == "PermitExecution"
                    && method.Parameters.Count == 2) == 1,
            "native cell-drag execution does not pass its nested callbacks to the permit");
    }

    private static void VerifyPermitBoundaries()
    {
        var fixture = new Fixture();
        HarmonyIngressBinding root = fixture.Tools.CellDrag(CellDragToolKind.Deconstruct);
        HarmonyIngressBinding nested = fixture.Lifecycle(BuildingLifecycleAction.QueueDeconstruction);
        HarmonyIngressBinding wrong = fixture.Lifecycle(BuildingLifecycleAction.CancelDeconstruction);
        ExpectRejected(() => fixture.Issuer.PermitExecution(root),
            "issuing outside command execution");
        using IDisposable execution = fixture.Gate.EnterExecution(Context(root));
        using (fixture.Issuer.PermitExecution(root))
        {
            fixture.Enter(root);
            ExpectRejected(() => fixture.Enter(nested), "undeclared nested ingress");
            ExpectRejected(() => fixture.Enter(root), "second root with the default permit");
        }
        HarmonyIngressBinding clone = Binding(nested.TargetId);
        ExpectRejected(() => fixture.Issuer.PermitExecution(root, [clone]),
            "a lookalike binding outside the issuer catalog");
        var declared = new List<HarmonyIngressBinding> { nested };
        using (fixture.Issuer.PermitExecution(root, declared))
        {
            declared.Add(wrong);
            ExpectRejected(() => fixture.Enter(nested), "nested ingress before the root");
            ExpectRejected(() => fixture.Enter(wrong), "wrong root");
            fixture.Enter(root);
            fixture.Enter(nested);
            fixture.Enter(nested);
            ExpectRejected(() => fixture.Enter(wrong), "mutation of the caller's nested list");
            ExpectRejected(() => fixture.Enter(clone), "lookalike nested ingress");
            ExpectRejected(() => fixture.Enter(root), "second root with nested authorization");
            ExpectRejected(() => fixture.Issuer.PermitExecution(root), "overlapping permit");
        }
        ExpectRejected(() => fixture.Enter(nested), "nested ingress after permit disposal");
        ExpectRejected(() => fixture.Enter(root), "root ingress after permit disposal");
        ExpectRejected(() => fixture.Issuer.PermitExecution(wrong),
            "root belonging to another command registration");
        IDisposable unused = fixture.Issuer.PermitExecution(root, [nested]);
        ExpectRejected(unused.Dispose, "a permit that never entered its root");
        // Dispose must clear the owner even when it reports an unconsumed root.
        using (fixture.Issuer.PermitExecution(root)) fixture.Enter(root);
    }

    private static void VerifyContextAndThreadBoundaries()
    {
        var fixture = new Fixture();
        HarmonyIngressBinding root = fixture.Tools.CellDrag(CellDragToolKind.Deconstruct);
        HarmonyIngressBinding nested = fixture.Lifecycle(BuildingLifecycleAction.QueueDeconstruction);
        using IDisposable execution = fixture.Gate.EnterExecution(Context(root));
        using IDisposable permit = fixture.Issuer.PermitExecution(root, [nested]);
        fixture.Enter(root);
        foreach (CommandExecutionContext other in new[]
                 {
                     Context(root), Context(root, generation: 2),
                     Context(root, tick: 101), Context(root, sequence: 8),
                     Context(fixture.Tools.CellDrag(CellDragToolKind.Cancel))
                 })
        {
            using IDisposable changed = fixture.Gate.EnterExecution(other);
            ExpectRejected(() => fixture.Enter(nested),
                "nested callback under a different context/generation/tick/sequence/command");
        }
        Exception? threadFailure = null;
        var thread = new Thread(() =>
        {
            try
            {
                ExpectRejected(() => fixture.Enter(nested), "nested callback on another thread");
                ExpectRejected(permit.Dispose, "permit disposal on another thread");
            }
            catch (Exception error) { threadFailure = error; }
        });
        thread.Start();
        Require(thread.Join(TimeSpan.FromSeconds(10)), "thread boundary probe did not finish");
        if (threadFailure != null) throw threadFailure;
        fixture.Enter(nested);
    }

    private static void VerifyExceptionCleanupAndStandaloneLifecycleCommands()
    {
        var fixture = new Fixture();
        HarmonyIngressBinding root = fixture.Tools.CellDrag(CellDragToolKind.Cancel);
        using (fixture.Gate.EnterExecution(Context(root)))
        {
            try
            {
                using IDisposable permit = fixture.Issuer.PermitExecution(
                    root, fixture.Tools.CellDragNestedIngresses(CellDragToolKind.Cancel));
                fixture.Enter(root);
                fixture.Enter(fixture.Lifecycle(BuildingLifecycleAction.CancelDeconstruction));
                throw new NativeCallbackFailure();
            }
            catch (NativeCallbackFailure) { }
            ExpectRejected(() => fixture.Enter(fixture.Tools.CancelConstruction),
                "nested callback after exception unwinding");
        }
        Require(fixture.Gate.Current == null, "exception retained the mutation context");
        foreach (BuildingLifecycleAction action in Enum.GetValues<BuildingLifecycleAction>())
        {
            HarmonyIngressBinding ingress = fixture.Lifecycle(action);
            using IDisposable execution = fixture.Gate.EnterExecution(Context(ingress));
            using IDisposable permit = fixture.Issuer.PermitExecution(ingress);
            Require(fixture.Enter(ingress) == HarmonyCallDisposition.RunOriginal,
                "standalone building action no longer executes: " + action);
            ExpectRejected(() => fixture.Enter(ingress), "duplicate standalone building action");
        }
        Require(fixture.Sink.Count == 0 && fixture.Captures == 0,
            "standalone canonical actions emitted a proposal");
    }

    private static CommandExecutionContext Context(
        HarmonyIngressBinding root, long generation = 1, long tick = 100,
        long sequence = 7, CommandExecutionMode mode = CommandExecutionMode.Live)
        => new(new ONIScheduledCommand(
                ProtocolCompatibility.Current, new CanonicalEpochGeneration(generation),
                tick, sequence, CommandKind.DragTool, CommandScope.Global,
                SyncTargetId.Global(), LogicalPeerId.HostSystem, "nested-tool-probe",
                new ImmutablePayload([1]), root.Routes.Single().ExecutionRegistrationId),
            new RandomScope(), mode);

    private static HarmonyIngressBinding Binding(string target)
        => Construct<HarmonyIngressBinding>(target,
            new SyncMethodDescriptor("NestedToolProbe", target, [], "System.Void",
                ProposalReturnPolicy.Void, "", target + ".binding"),
            new[] { new HarmonyIngressRoute(new ProposalRegistryId(target + ".proposal"),
                new RegistryId(target + ".commit")) });

    private static T Construct<T>(params object[] arguments)
        => (T)Activator.CreateInstance(typeof(T),
            BindingFlags.Instance | BindingFlags.NonPublic, null, arguments, null)!;

    private sealed class Fixture
    {
        internal NativeMutationGate Gate { get; } = new();
        internal ToolHarmonyIngressBindings Tools { get; }
        internal HarmonyExecutionPermitIssuer Issuer { get; }
        internal CountingSink Sink { get; } = new();
        internal int Captures { get; private set; }
        private readonly HarmonySyncBridge _bridge;

        internal Fixture()
        {
            Tools = new ToolHarmonyIngressBindings(new[]
            {
                "tool.attack", "tool.capture", "tool.build", "tool.utility-build",
                "tool.cancel", "tool.clear", "tool.deconstruct", "tool.disinfect",
                "tool.empty-pipe", "tool.harvest", "tool.mop", "tool.prioritize",
                "tool.copy-settings", "tool.disconnect", "tool.dig", "tool.move",
                "tool.entity-priority", "building.queue-deconstruction",
                "building.cancel-deconstruction", "building.cancel-construction"
            }.Select(Binding));
            Issuer = new HarmonyExecutionPermitIssuer(Tools.Bindings, Gate);
            var patches = new SyncPatchRegistryBuilder();
            var proposals = new List<IProposalRegistration>();
            foreach (HarmonyIngressBinding ingress in Tools.Bindings)
            {
                HarmonyIngressRoute route = ingress.Routes.Single();
                patches.AddMethod(new SyncMethodRegistration(ingress.Descriptor,
                    new SyncMethodRegistrationMode.ClientProposal(route.ProposalId,
                        [route.ExecutionRegistrationId])));
                proposals.Add(new ProposalRegistration<CellRangeToolProposal>(
                    route.ProposalId, CommandScope.Global, AuthorityPolicy.HostOnly,
                    new ProposalCodecBinding<CellRangeToolProposal>("nested-tool-probe.v1",
                        1, 1024, new CellRangeToolProposalCodec()),
                    [route.ExecutionRegistrationId]));
            }
            var registry = Construct<ProposalRegistry>(proposals,
                new SyncRegistryFingerprint(new ImmutableDigest(new byte[32])));
            _bridge = new HarmonySyncBridge(registry, patches.Freeze(), Issuer,
                Sink, new ExecutionPolicy(Gate));
        }

        internal HarmonyIngressBinding Lifecycle(BuildingLifecycleAction action)
            => Tools.BuildingLifecycle(action);

        internal HarmonyCallDisposition Enter(HarmonyIngressBinding ingress)
            => _bridge.Enter(ingress, () =>
            {
                Captures++;
                return new NativeProposal(ingress.Routes.Single().ProposalId,
                    "nested-tool-probe", new ImmutablePayload([1]));
            });
    }

    private sealed class ExecutionPolicy(NativeMutationGate gate)
        : IProductionNativeProposalIngressPolicy
    {
        public ProductionNativeProposalIngressDisposition Resolve()
            => gate.Current is ExecutionMutationContext
                ? ProductionNativeProposalIngressDisposition.CommandExecutionRunOriginal
                : ProductionNativeProposalIngressDisposition.ActiveSubmitAndSkip;
    }

    private sealed class CountingSink : INativeProposalSink
    {
        internal int Count { get; private set; }
        public void Submit(IProposalRegistration registration, NativeProposal proposal)
            => Count++;
    }

    private sealed class RandomScope : ICommandRandomScope
    {
        public RandomStreamId StreamId => RandomStreamId.Command(new CanonicalEpochGeneration(1), 100, 7);
        public ulong NextUInt64() => throw new InvalidOperationException("tool ingress consumed randomness");
    }

    private sealed class NativeCallbackFailure : Exception { }

    private static void ExpectRejected(System.Action action, string operation)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("authorization unexpectedly accepted " + operation);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
