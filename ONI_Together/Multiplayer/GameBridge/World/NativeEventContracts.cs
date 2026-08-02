using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using RandomStreamId = ONI_Together.Multiplayer.Common.Protocol.RandomStreamId;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public sealed class HostCausalTicket : IEquatable<HostCausalTicket>
    {
        public long Generation { get; }
        public long Tick { get; }
        public ulong Sequence { get; }
        public int NativeOrdinal { get; }

        public HostCausalTicket(
            long generation,
            long tick,
            ulong sequence,
            int nativeOrdinal)
        {
            if (generation <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (sequence == 0)
                throw new ArgumentOutOfRangeException(nameof(sequence));
            if (nativeOrdinal < 0)
                throw new ArgumentOutOfRangeException(nameof(nativeOrdinal));
            Generation = generation;
            Tick = tick;
            Sequence = sequence;
            NativeOrdinal = nativeOrdinal;
        }

        public bool Equals(HostCausalTicket other)
            => other != null && Generation == other.Generation && Tick == other.Tick
                && Sequence == other.Sequence && NativeOrdinal == other.NativeOrdinal;
        public override bool Equals(object obj) => Equals(obj as HostCausalTicket);
        public override int GetHashCode()
            => HashCode.Combine(Generation, Tick, Sequence, NativeOrdinal);
    }

    public enum NativeSpawnKind
    {
        GenericPrefab = 1,
        ElementResource = 2
    }

    public sealed class NativeSpawnCommit : ICommandPayload
    {
        public HostCausalTicket CausalTicket { get; }
        public RandomStreamId RandomStream { get; }
        public NativeSpawnKind Kind { get; }
        public GenericPrefabDescriptor GenericPrefab { get; }
        public ElementResourceDescriptor ElementResource { get; }

        private NativeSpawnCommit(
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            NativeSpawnKind kind,
            GenericPrefabDescriptor genericPrefab,
            ElementResourceDescriptor elementResource)
        {
            CausalTicket = causalTicket
                ?? throw new ArgumentNullException(nameof(causalTicket));
            RandomStream = randomStream
                ?? throw new ArgumentNullException(nameof(randomStream));
            Kind = kind;
            GenericPrefab = genericPrefab;
            ElementResource = elementResource;
        }

        public static NativeSpawnCommit Generic(
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            GenericPrefabDescriptor descriptor)
            => new(causalTicket, randomStream, NativeSpawnKind.GenericPrefab,
                descriptor ?? throw new ArgumentNullException(nameof(descriptor)), null);

        public static NativeSpawnCommit Element(
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            ElementResourceDescriptor descriptor)
            => new(causalTicket, randomStream, NativeSpawnKind.ElementResource,
                null, descriptor ?? throw new ArgumentNullException(nameof(descriptor)));
    }

    public sealed class IncubationTransitionCommit : ICommandPayload
    {
        public enum TransitionPhase
        {
            Start = 1,
            Complete = 2
        }

        public SyncTargetId IncubatorTarget { get; }
        public HostCausalTicket CausalTicket { get; }
        public RandomStreamId RandomStream { get; }
        public CreatureDescriptor Result { get; }
        public ExpectedBindingDescriptor ExpectedBinding { get; }
        public TransitionPhase Phase { get; }

        public IncubationTransitionCommit(
            SyncTargetId incubatorTarget,
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            CreatureDescriptor result,
            ExpectedBindingDescriptor expectedBinding,
            TransitionPhase phase)
        {
            if (incubatorTarget?.Scope is not (CommandScope.Entity or CommandScope.Building))
                throw new ArgumentException(
                    "Incubation requires a lifecycle-bound source target.",
                    nameof(incubatorTarget));
            IncubatorTarget = incubatorTarget;
            CausalTicket = causalTicket
                ?? throw new ArgumentNullException(nameof(causalTicket));
            RandomStream = randomStream
                ?? throw new ArgumentNullException(nameof(randomStream));
            Result = result ?? throw new ArgumentNullException(nameof(result));
            ExpectedBinding = expectedBinding
                ?? throw new ArgumentNullException(nameof(expectedBinding));
            if (!Enum.IsDefined(typeof(TransitionPhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));
            Phase = phase;
            if (!expectedBinding.Matches(result.Identity))
                throw new ArgumentException(
                    "Expected binding does not match the planned creature identity.",
                    nameof(expectedBinding));
        }
    }

    public interface INativeEventTargetPort
    {
        bool TryResolveIncubator(
            IncubationTransitionCommit commit,
            out ResolvedEntityTarget target,
            out TargetResolutionFailure failure);
    }

    public interface INativeSpawnMaterializationPort
    {
        ExpectedBindingDescriptor Materialize(NativeSpawnCommit commit);
    }

    public interface IIncubationNativePort
    {
        void ApplyStart(
            IncubationTransitionCommit commit,
            ResolvedEntityTarget incubator);

        ExpectedBindingDescriptor MaterializeComplete(
            IncubationTransitionCommit commit,
            ResolvedEntityTarget incubator,
            INativeMaterializationObservation observation);
    }

    public sealed class IncubationMaterializer
    {
        private readonly EntityCreationMaterialization _creation;
        private readonly IIncubationNativePort _nativePort;
        private readonly NativeMutationGate _mutationGate;

        public IncubationMaterializer(
            EntityCreationMaterialization creation,
            IIncubationNativePort nativePort,
            NativeMutationGate mutationGate)
        {
            _creation = creation ?? throw new ArgumentNullException(nameof(creation));
            _nativePort = nativePort ?? throw new ArgumentNullException(nameof(nativePort));
            _mutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public void Apply(
            IncubationTransitionCommit commit,
            ResolvedEntityTarget incubator)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            if (incubator == null || !incubator.TargetId.Equals(commit.IncubatorTarget))
                throw new ArgumentException(
                    "Resolved incubator does not match the committed lifecycle target.",
                    nameof(incubator));
            _mutationGate.Require(
                NativeMutationAdmission.CommandExecution,
                "native-event.incubation");
            if (commit.Phase == IncubationTransitionCommit.TransitionPhase.Start)
            {
                _nativePort.ApplyStart(commit, incubator);
                return;
            }
            _creation.Execute(
                commit.Result.Identity,
                commit.ExpectedBinding,
                observation => _nativePort.MaterializeComplete(
                    commit, incubator, observation));
        }
    }
}
