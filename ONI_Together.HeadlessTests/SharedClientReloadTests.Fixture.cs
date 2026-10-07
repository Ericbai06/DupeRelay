using System.Reflection;
using System.Runtime.CompilerServices;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.HeadlessTests;

internal static partial class SharedClientReloadTests
{
    // Only the established client graph is assembled without its cold network
    // handshake. The epoch transitions, fence, lifecycle preload, deterministic
    // restore/readback and shared reload methods under test are production code.
    private sealed class Fixture
    {
        internal readonly CanonicalEpochGeneration Generation = new(1);
        internal readonly ImmutableDigest Hash = StableDigest.Sha256(new byte[] { 1, 2, 3 });
        internal readonly JournalPrefixCommitment Required;
        internal readonly AppliedSimulationReceipt Receipt;
        internal readonly LifecycleRegistry Lifecycles;
        internal readonly CanonicalDeterministicStatePort State;
        internal readonly NativeState Native = new();
        internal readonly Loads Loads = new();
        internal readonly Resume Resume = new();
        internal readonly ClientWorldLoadFence Fence;
        internal readonly ClientSessionRuntime Runtime;
        internal readonly CanonicalSnapshot Current;
        internal readonly List<string> Callbacks = new();

        internal Fixture(bool admissionAtCurrentCut = false)
        {
            Required = new JournalPrefixCommitment(Generation, 60, 4, Hash);
            Receipt = new AppliedSimulationReceipt(new LogicalPeerId("peer"), Generation, 30, 4, Hash, Required);
            Lifecycles = new LifecycleRegistry(new EntityIdAllocator(), new Events());
            var random = new SessionRandomStateSlot();
            Type codec = typeof(SimulationTickBridge).Assembly.GetType(
                "ONI_Together.Multiplayer.GameBridge.Simulation.SimulationSnapshotCodec")!;
            var randomBytes = (ImmutablePayload)codec.GetMethod("EncodeRandom",
                BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                new object[] { 123UL, Array.Empty<RandomStreamState>() })!;
            random.RestoreCanonicalSnapshotState(randomBytes);
            long admissionTick = admissionAtCurrentCut ? 30 : 1;
            var ticks = new SimulationTickBridge(new SimulationTickState(admissionTick, admissionTick));
            State = new CanonicalDeterministicStatePort(ticks, Native, random, Lifecycles,
                new Semantics(), new Pending());
            var origin = admissionAtCurrentCut ? Required
                : new JournalPrefixCommitment(Generation, 2, 1, Hash);
            CanonicalSnapshot original = Snapshot(admissionAtCurrentCut ? "current-cut" : "original-admission",
                origin, admissionTick, State.Capture());
            ticks.Restore(new SimulationTickState(30, 30));
            Current = admissionAtCurrentCut ? original
                : Snapshot("current-cut", Required, 30, State.Capture());

            var connection = new ConnectionBinding("connection", "binding", new ConnectionGeneration(1), "host");
            var epoch = new ClientEpochTransaction();
            var lease = new ClientEpochLease(new ClientLeaseIdentity("capability"),
                new ClientTransportLease(connection, LeaseBinding.FromTrustedConnection(connection),
                    new PeerLeaseRevision(1), "barrier", "tail", "fence"),
                new ClientRegistryLease(original.Manifest.ProposalRegistryFingerprint,
                    original.Manifest.RegistryFingerprint));
            Require(epoch.Prepare(lease, original).Status == ClientStepStatus.Accepted, "epoch fixture rejected");
            Set(epoch, "_state", ClientEpochState.Gameplay);
            var gate = new ClientSessionStateGate();
            var commands = new ScheduledCommandBuffer(Generation, 32, Receipt);
            // The standalone T+1 JOINPOINT command may already have advanced
            // the received journal while no future native TickStart exists.
            var received = new JournalPrefixCommitment(Generation, 62, 5, Hash);
            var cursor = new JournalReceiveCursor(received, commands, 32, gate);
            var receiver = new AuthorityFrameReceiver(epoch.Binding, cursor, gate);
            var simulator = Bare<ClientSimulatorEngine>();
            Set(simulator, "_stateGate", gate);
            Set(simulator, "_applyCursor", new SimulationApplyCursor(Receipt));
            Set(simulator, "_pendingTicks", new ClientPendingTickLedger(32));
            Set(simulator, "_commands", commands);
            var plane = Bare<ClientCommandPlane>();
            Set(plane, "_stateGate", gate);
            Set(plane, "_receiver", receiver);
            SetProperty(plane, "Simulator", simulator);

            Fence = new ClientWorldLoadFence(new WorldLoadLifecycleStateMachine());
            var loaded = Fence.BeginSnapshot(new SnapshotGeneration(1), new CompleteFence(Fence));
            Fence.OnWorldSpawned(Completion(LoadRequest(loaded.Capability)));
            Runtime = Bare<ClientSessionRuntime>();
            Set(Runtime, "_loadGate", new object());
            SetProperty(Runtime, "Epoch", epoch);
            SetProperty(Runtime, "CommandPlane", plane);
            SetProperty(Runtime, "StateGate", gate);
            SetProperty(Runtime, "CheckpointCoordinator", Bare<ClientAppliedCheckpointCoordinator>());
            Set(Runtime, "_snapshot", original);
            Set(Runtime, "_snapshotGeneration", new SnapshotGeneration(1));
            Set(Runtime, "_lastReloadedSnapshotGeneration", new SnapshotGeneration(1));
            Set(Runtime, "_worldLoadFence", Fence);
            Set(Runtime, "_localWorldResume", Resume);
        }

        internal object Boundary(string operation = "op", long round = 1)
            => NewBoundary(operation, round, Generation, 30, 4, Hash, Required);

        internal bool Prepare(out string failure, string operation = "op", long round = 1)
        {
            object?[] args = { Boundary(operation, round), null };
            bool result = (bool)Call(Runtime, "TryPrepareSharedReload", args)!;
            failure = (string)args[1]!;
            return result;
        }

        internal string Begin(CanonicalSnapshot? snapshot = null, long snapshotGeneration = 2,
            string operation = "op", long round = 1)
        {
            var restore = new CanonicalSnapshotRestorePort(Loads,
                new ProductionLifecycleSnapshotRestorePort(Lifecycles,
                    State.CreatePostNativeRestorePort(), new Identities()));
            return (string)Call(Runtime, "BeginSharedReload", operation, round,
                snapshot ?? Current, new SnapshotGeneration(snapshotGeneration), restore, State,
                Lifecycles, new System.Action<string>(Callbacks.Add))!;
        }

        internal void FinishLoad() => Fence.OnWorldSpawned(Completion(Loads.Request!));
        internal bool Release(string operation, long round)
            => (bool)Call(Runtime, "ReleaseSharedReload", operation, round)!;
    }

    private static CanonicalSnapshot Snapshot(string name, JournalPrefixCommitment prefix,
        long tick, CanonicalDeterministicSnapshotState state, string build = "fixture-build",
        byte nativeByte = 9)
    {
        var request = new CanonicalSnapshotCaptureRequest(name, build,
            new CommandPrefixAnchor(prefix.CanonicalGeneration, tick,
                prefix.LastPublishedCommandSequence, prefix.FrameOrdinal, prefix),
            new ProposalRegistryFingerprint(StableDigest.Sha256(new byte[] { 2 })),
            new SyncRegistryFingerprint(StableDigest.Sha256(new byte[] { 3 })));
        return CanonicalSnapshot.Create(request, new CanonicalSnapshotCaptureSections(
            new ImmutablePayload(new[] { nativeByte }), state));
    }

    private static T Bare<T>() where T : class
        => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void Set(object value, string name, object field)
        => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(value, field);

    private static void SetProperty(object value, string name, object field)
        => Set(value, "<" + name + ">k__BackingField", field);

    private static NativeWorldLoadRequest LoadRequest(WorldLoadCapability capability)
        => new(capability, NativeWorldLoadKind.SnapshotArtifact,
            new SnapshotArtifactIdentity("fixture", new CanonicalEpochGeneration(1),
                StableDigest.Sha256(new byte[] { 9 })));

    private static NativeWorldLoadCompletion Completion(NativeWorldLoadRequest request)
        => (NativeWorldLoadCompletion)Activator.CreateInstance(typeof(NativeWorldLoadCompletion),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { request }, null)!;

    private sealed class CompleteFence : IClientWorldLoadContinuation
    {
        private readonly ClientWorldLoadFence _fence;
        internal CompleteFence(ClientWorldLoadFence fence) => _fence = fence;
        public void ContinueAfterWorldSpawned(NativeWorldLoadCompletion completion)
        {
            Require(_fence.AdvanceToTailReplay().Succeeded, "fixture tail transition failed");
            Require(_fence.CompleteTailReplay().Succeeded, "fixture completion failed");
        }
    }

    private sealed class Loads : INativeWorldLoadPort
    {
        internal NativeWorldLoadRequest? Request;
        internal int Count;
        public NativeWorldLoadResult Load(NativeWorldLoadRequest request, ISnapshotArtifactReadPort artifacts)
        {
            Require(artifacts.ReadAllBytes(request.Artifact).Length > 0, "snapshot bytes were not available");
            Request = request;
            Count++;
            return NativeWorldLoadResult.Success;
        }
    }

    private sealed class NativeState : ICanonicalNativeSimulationSnapshotPort
    {
        private NativeSimulationState _state = new(5, new ImmutablePayload(new byte[] { 6 }));
        internal bool TamperRestore;
        public string ContributorId => "fixture-native";
        public bool HasCompletedNativeStepPlan => true;
        public IReadOnlyStateHashContributor SimStepContributor => this;
        public IReadOnlyList<IReadOnlyStateHashContributor> SplitContributors => Array.Empty<IReadOnlyStateHashContributor>();
        public IReadOnlyList<IReadOnlyStateHashContributor> ObservationContributors => Array.Empty<IReadOnlyStateHashContributor>();
        public ImmutablePayload CaptureCanonicalState() => _state.Payload;
        public NativeSimulationState CaptureNativeSimulationState() => _state;
        public void ValidateNativeSimulationState(NativeSimulationState state) { }
        public void RestoreNativeSimulationState(NativeSimulationState state)
            => _state = TamperRestore ? new NativeSimulationState(5, new ImmutablePayload(new byte[] { 99 })) : state;
        public CanonicalNativeStepPlan AbandonArmedPlanForWorldLoad() => null!;
    }

    private sealed class Semantics : ISemanticSnapshotSealSource
    {
        public ImmutablePayload CaptureSemanticSeals() => new(new byte[] { 7 });
    }

    private sealed class Pending : IPendingCommandSnapshotPort
    {
        private ImmutablePayload _state = new(new byte[] { 8 });
        public ImmutablePayload CapturePendingCommands() => _state;
        public void ValidatePendingCommands(ImmutablePayload payload) { }
        public void RestorePendingCommands(ImmutablePayload payload) => _state = payload;
    }

    private sealed class Resume : ILocalWorldResumePort
    {
        internal int Count;
        public void ResumeAfterWorldLoad() => Count++;
    }

    private sealed class Events : ILifecycleEventSink
    {
        public void Record(ONI_Together.Multiplayer.GameBridge.Entity.LifecycleEvent lifecycleEvent) { }
    }

    private sealed class Identities : INativeRestoreIdentityPrefabPort
    {
        public void CarryIdentitiesThroughNativeLoad(IReadOnlyCollection<int> prefabHashes) { }
        public void CarryEveryIdentityThroughNativeLoad() { }
    }
}
