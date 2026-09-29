using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host;

namespace ONI_Together.HeadlessTests;

internal static class HarmonyPatchTerminalContainmentTests
{
    internal static int RunCli()
    {
        try
        {
            SimEveryTickContainsModTerminalAndCleansUpOnce();
            SimEveryTickPreservesVanillaFailureIdentity();
            GameUpdateRegistersFailureFinalizer();
            GameUpdateContainsOnlyModTerminalFailures();
            Console.WriteLine("PASS Harmony patch terminal containment contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Harmony patch terminal containment contract: "
                + error.Message);
            return 1;
        }
    }

    private static void SimEveryTickContainsModTerminalAndCleansUpOnce()
    {
        using var fixture = new SimEveryTickFinalizerFixture();
        var terminal = new HostAuthorityTerminalException(
            HostAuthorityFailureCode.BindingConflict,
            "injected Mod authority terminal failure");

        Exception? escaped = NativeHarmonyBootstrap.SimEveryTickFinalizer(
            terminal,
            fixture.PatchState);

        Require(fixture.TerminationRequestCount == 1,
            "Game.SimEveryTick requested session cleanup "
            + fixture.TerminationRequestCount + " times; expected 1");
        Require(fixture.NativeAbortCount == 1,
            "Game.SimEveryTick released its native lease "
            + fixture.NativeAbortCount + " times; expected 1");
        Require(escaped == null,
            "HostAuthorityTerminalException escaped Game.SimEveryTick finalizer");
    }

    private static void SimEveryTickPreservesVanillaFailureIdentity()
    {
        using var fixture = new SimEveryTickFinalizerFixture();
        var vanilla = new VanillaGameFailure("injected base-game failure");

        Exception? escaped = NativeHarmonyBootstrap.SimEveryTickFinalizer(
            vanilla,
            fixture.PatchState);

        Require(ReferenceEquals(vanilla, escaped),
            "Game.SimEveryTick finalizer swallowed or replaced a base-game exception");
        Require(fixture.TerminationRequestCount == 1,
            "base-game failure did not request exactly one active lease cleanup");
        Require(fixture.NativeAbortCount == 1,
            "base-game failure did not release exactly one native lease");
    }

    private static void GameUpdateContainsOnlyModTerminalFailures()
    {
        MethodInfo finalizer = typeof(NativeHarmonyBootstrap).GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .SingleOrDefault(method =>
                method.Name == "GameUpdateFinalizer"
                && method.ReturnType == typeof(Exception)
                && method.GetParameters().Any(parameter =>
                    parameter.ParameterType == typeof(Exception)))
            ?? throw Failure("Game.Update patch has no failure finalizer boundary");
        var terminal = new HostAuthorityTerminalException(
            HostAuthorityFailureCode.BindingConflict,
            "injected Mod update terminal failure");
        var clientTerminal = new ClientSimulationTerminalException(
            ClientStepResult.Terminal(
                ClientFailureCode.InvalidStateTransition,
                "injected client simulation terminal failure"));
        InvalidOperationException productionFailure =
            CaptureProductionInvalidOperation();
        var vanilla = new VanillaGameFailure("injected base-game update failure");

        Require(InvokeFinalizer(finalizer, terminal) == null,
            "HostAuthorityTerminalException escaped Game.Update finalizer");
        Require(InvokeFinalizer(finalizer, clientTerminal) == null,
            "ClientSimulationTerminalException escaped Game.Update finalizer");
        Require(InvokeFinalizer(finalizer, productionFailure) == null,
            "ONI_Together InvalidOperationException escaped Game.Update finalizer");
        Require(ReferenceEquals(vanilla, InvokeFinalizer(finalizer, vanilla)),
            "Game.Update finalizer swallowed or replaced a base-game exception");
    }

    private static void GameUpdateRegistersFailureFinalizer()
    {
        string source = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs"));
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        MethodDeclarationSyntax lifecycle = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "PatchLifecycle");
        InvocationExpressionSyntax updatePatch = lifecycle.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .SingleOrDefault(IsGameUpdatePatch)
            ?? throw Failure("PatchLifecycle does not patch catalog game.update");
        ArgumentSyntax finalizer = updatePatch.ArgumentList.Arguments
            .SingleOrDefault(argument =>
                argument.NameColon?.Name.Identifier.ValueText == "finalizer")
            ?? throw Failure("Game.Update harmony.Patch has no finalizer argument");
        ExpressionSyntax expected = SyntaxFactory.ParseExpression(
            "Method(nameof(GameUpdateFinalizer))");
        Require(SyntaxFactory.AreEquivalent(expected, finalizer.Expression),
            "Game.Update harmony.Patch does not register GameUpdateFinalizer");
    }

    private static bool IsGameUpdatePatch(InvocationExpressionSyntax invocation)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax member
            || member.Name.Identifier.ValueText != "Patch")
            return false;
        ArgumentSyntax? first = invocation.ArgumentList.Arguments.FirstOrDefault();
        if (first?.Expression is not InvocationExpressionSyntax catalogGet
            || catalogGet.Expression is not MemberAccessExpressionSyntax access
            || access.Expression.ToString() != "catalog"
            || access.Name.Identifier.ValueText != "Get")
            return false;
        return catalogGet.ArgumentList.Arguments.SingleOrDefault()
            ?.Expression is LiteralExpressionSyntax literal
            && literal.Token.ValueText == "game.update";
    }

    private static InvalidOperationException CaptureProductionInvalidOperation()
    {
        var adapter = new NativeSimulationLoopAdapter(
            new TerminationRecordingSink(),
            new LeaseTrackingNativeState());
        var unownedLease = new SimulationTickLease(
            new CanonicalEpochGeneration(9),
            tick: 91,
            lastExecutedSequence: 17,
            new CanonicalNativeStepPlan(1, 0.016f));
        try
        {
            adapter.CompleteSimEveryTick(unownedLease);
        }
        catch (InvalidOperationException productionFailure)
        {
            return productionFailure;
        }
        throw Failure("production method did not reject an inactive lease");
    }

    private static Exception? InvokeFinalizer(MethodInfo finalizer, Exception error)
    {
        object?[] arguments = finalizer.GetParameters()
            .Select(parameter => parameter.ParameterType == typeof(Exception)
                ? error
                : parameter.ParameterType.IsValueType
                    ? Activator.CreateInstance(parameter.ParameterType)
                    : null)
            .ToArray();
        try
        {
            return finalizer.Invoke(null, arguments) as Exception;
        }
        catch (TargetInvocationException invocation) when (
            invocation.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(invocation.InnerException).Throw();
            throw;
        }
    }

    private static InvalidOperationException Failure(string detail)
        => new("Harmony failure boundary contract violation: " + detail);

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
        throw Failure("repository root was not found");
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw Failure(detail);
    }

    private sealed class SimEveryTickFinalizerFixture : IDisposable
    {
        private readonly FieldInfo _runtimeField;
        private readonly object? _previousRuntime;
        private readonly TerminationRecordingSink _sink = new();
        private readonly LeaseTrackingNativeState _native = new();

        internal NativeSimEveryTickPatchState PatchState { get; }
        internal int TerminationRequestCount => _sink.AbortCount;
        internal int NativeAbortCount => _native.AbortCount;

        internal SimEveryTickFinalizerFixture()
        {
            var adapter = new NativeSimulationLoopAdapter(_sink, _native);
            float deltaTime = 0.016f;
            var start = adapter.BeginSimEveryTick(ref deltaTime)
                as SimulationTickStart.Execute
                ?? throw Failure("test fixture did not acquire a native lease");
            PatchState = CreatePatchState(start.Lease);

            Type bootstrap = typeof(NativeHarmonyBootstrap);
            Type runtimeType = bootstrap.GetNestedType(
                    "InstalledCallbackRuntime",
                    BindingFlags.NonPublic)
                ?? throw Failure("Native Harmony installed runtime type is missing");
            object runtime = RuntimeHelpers.GetUninitializedObject(runtimeType);
            runtimeType.GetField(
                    "<Simulation>k__BackingField",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(runtime, adapter);
            _runtimeField = bootstrap.GetField(
                    "_runtime",
                    BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw Failure("Native Harmony callback runtime field is missing");
            _previousRuntime = _runtimeField.GetValue(null);
            if (_previousRuntime != null)
                throw Failure("Native Harmony callback runtime was already installed");
            _runtimeField.SetValue(null, runtime);
        }

        public void Dispose() => _runtimeField.SetValue(null, _previousRuntime);

        private static NativeSimEveryTickPatchState CreatePatchState(
            SimulationTickLease lease)
            => (NativeSimEveryTickPatchState)(Activator.CreateInstance(
                    typeof(NativeSimEveryTickPatchState),
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    binder: null,
                    args: new object?[] { lease, null },
                    culture: null)
                ?? throw Failure("could not construct SimEveryTick patch state"));
    }

    private sealed class TerminationRecordingSink : ISimulationLoopSink
    {
        internal int AbortCount { get; private set; }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
            => new SimulationTickStart.Execute(new SimulationTickLease(
                new CanonicalEpochGeneration(1),
                tick: 37,
                lastExecutedSequence: 12,
                new CanonicalNativeStepPlan(1, 0.016f)));

        public void Complete(SimulationTickLease lease)
            => throw new NotSupportedException();

        public void Abort(SimulationTickLease lease, Exception error)
            => AbortCount++;
    }

    private sealed class LeaseTrackingNativeState
        : ICanonicalNativeSimulationStatePort
    {
        private SimulationTickLease? _active;
        internal int AbortCount { get; private set; }
        public bool HasCompletedNativeStepPlan => false;
        public string ContributorId => "test.harmony-finalizer.native";
        public IReadOnlyStateHashContributor SimStepContributor => this;
        public IReadOnlyList<IReadOnlyStateHashContributor> SplitContributors
            => Array.Empty<IReadOnlyStateHashContributor>();
        public IReadOnlyList<IReadOnlyStateHashContributor> ObservationContributors
            => Array.Empty<IReadOnlyStateHashContributor>();

        public NativeSimulationInvocation CreateInvocation()
            => new NativeSimulationInvocation.OrdinaryNativeCall();

        public void BeginExecution(SimulationTickLease lease, ref float deltaTime)
            => _active = lease;

        public void CompleteExecution(SimulationTickLease lease)
            => throw new NotSupportedException();

        public void AbortExecution(SimulationTickLease lease)
        {
            Require(ReferenceEquals(_active, lease),
                "native cleanup received a different lease");
            _active = null;
            AbortCount++;
        }

        public void Arm(CanonicalNativeStepPlan plan)
            => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public CanonicalNativeStepPlan AbandonArmedPlanForWorldLoad()
            => throw new NotSupportedException();
        public CanonicalNativeSimulationState Capture()
            => throw new NotSupportedException();
        public void Restore(CanonicalNativeSimulationState state)
            => throw new NotSupportedException();
        public NativeSimulationState CaptureNativeSimulationState()
            => throw new NotSupportedException();
        public void ValidateNativeSimulationState(NativeSimulationState state)
            => throw new NotSupportedException();
        public void RestoreNativeSimulationState(NativeSimulationState state)
            => throw new NotSupportedException();
        public ImmutablePayload CaptureCanonicalState()
            => new(new byte[] { 1 });
    }

    private sealed class VanillaGameFailure : Exception
    {
        internal VanillaGameFailure(string message) : base(message)
        {
        }
    }
}
