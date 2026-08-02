using System;
using System.Globalization;

namespace ONI_Together.Multiplayer.Common.Session
{
    public readonly struct WorldLoadOperationGeneration
        : IEquatable<WorldLoadOperationGeneration>,
          IComparable<WorldLoadOperationGeneration>
    {
        public long Value { get; }

        public WorldLoadOperationGeneration(long value)
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(WorldLoadOperationGeneration other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is WorldLoadOperationGeneration other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(WorldLoadOperationGeneration other)
            => Value.CompareTo(other.Value);
        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
        public static bool operator ==(
            WorldLoadOperationGeneration left,
            WorldLoadOperationGeneration right)
            => left.Equals(right);
        public static bool operator !=(
            WorldLoadOperationGeneration left,
            WorldLoadOperationGeneration right)
            => !left.Equals(right);
    }

    public enum WorldLoadLifecycleRole
    {
        None = 0,
        Standalone = 1,
        HostBootstrap = 2,
        ClientSnapshot = 3,
        ClientCanonicalReload = 4,
        HostCanonicalReload = 5
    }

    public enum WorldLoadLifecyclePhase
    {
        Idle = 0,
        Loading = 1,
        AwaitingWorldSpawn = 2,
        Continuing = 3,
        AwaitingReloadQuorum = 4,
        AwaitingTailReplay = 5,
        Completed = 6,
        Failed = 7
    }

    public sealed class WorldLoadCapability : IEquatable<WorldLoadCapability>
    {
        public WorldLoadOperationGeneration OperationGeneration { get; }
        public WorldLoadLifecycleRole Role { get; }
        public SnapshotGeneration? SnapshotGeneration { get; }
        public string Identity { get; }

        internal WorldLoadCapability(
            WorldLoadOperationGeneration operationGeneration,
            WorldLoadLifecycleRole role,
            SnapshotGeneration? snapshotGeneration)
        {
            if (operationGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(operationGeneration));
            OperationGeneration = operationGeneration;
            Role = role;
            SnapshotGeneration = snapshotGeneration;
            Identity = string.Concat(
                "world-load::",
                operationGeneration.Value.ToString(CultureInfo.InvariantCulture),
                "::", ((int)role).ToString(CultureInfo.InvariantCulture),
                "::", snapshotGeneration.HasValue
                    ? snapshotGeneration.Value.ToString()
                    : "none");
        }

        public bool Equals(WorldLoadCapability other)
            => other != null
                && OperationGeneration.Equals(other.OperationGeneration)
                && Role == other.Role
                && SnapshotGeneration == other.SnapshotGeneration
                && string.Equals(Identity, other.Identity, StringComparison.Ordinal);
        public override bool Equals(object obj)
            => Equals(obj as WorldLoadCapability);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = OperationGeneration.GetHashCode();
                hash = hash * 397 ^ (int)Role;
                hash = hash * 397 ^ SnapshotGeneration.GetHashCode();
                return hash * 397 ^ StringComparer.Ordinal.GetHashCode(Identity);
            }
        }
    }

    public sealed class WorldLoadLifecycleState
    {
        public WorldLoadOperationGeneration? OperationGeneration { get; }
        public WorldLoadCapability Capability { get; }
        public WorldLoadLifecycleRole Role { get; }
        public WorldLoadLifecyclePhase Phase { get; }
        public SnapshotGeneration? SnapshotGeneration { get; }
        public bool GeneratedWorld { get; }
        public bool RequiresTeardown { get; }
        public string FailureReason { get; }

        public bool IsActive
            => Phase == WorldLoadLifecyclePhase.Loading
                || Phase == WorldLoadLifecyclePhase.AwaitingWorldSpawn
                || Phase == WorldLoadLifecyclePhase.Continuing
                || Phase == WorldLoadLifecyclePhase.AwaitingReloadQuorum
                || Phase == WorldLoadLifecyclePhase.AwaitingTailReplay;
        public bool BlocksWorldDispatch => IsActive || RequiresTeardown;
        public bool BlocksSimulationAdvance
            => IsActive || RequiresTeardown;
        public bool CanConsumePersistedHostBaseline
            => Phase == WorldLoadLifecyclePhase.Continuing
                && (Role == WorldLoadLifecycleRole.HostBootstrap
                    || Role == WorldLoadLifecycleRole.HostCanonicalReload
                    || Role == WorldLoadLifecycleRole.ClientCanonicalReload
                    || Role == WorldLoadLifecycleRole.ClientSnapshot);

        internal WorldLoadLifecycleState(
            WorldLoadCapability capability,
            WorldLoadLifecyclePhase phase,
            WorldLoadLifecycleStateValues values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            Capability = capability;
            OperationGeneration = capability?.OperationGeneration;
            Role = capability?.Role ?? WorldLoadLifecycleRole.None;
            SnapshotGeneration = capability?.SnapshotGeneration;
            Phase = phase;
            GeneratedWorld = values.GeneratedWorld;
            RequiresTeardown = values.RequiresTeardown;
            FailureReason = values.FailureReason;
        }

        internal static WorldLoadLifecycleState Idle
            => new WorldLoadLifecycleState(
                null, WorldLoadLifecyclePhase.Idle,
                new WorldLoadLifecycleStateValues(
                    generatedWorld: false,
                    requiresTeardown: false,
                    failureReason: string.Empty));

        internal WorldLoadLifecycleState WithPhase(WorldLoadLifecyclePhase phase)
            => new WorldLoadLifecycleState(
                Capability, phase,
                new WorldLoadLifecycleStateValues(
                    GeneratedWorld, RequiresTeardown, string.Empty));

        internal WorldLoadLifecycleState WithGeneratedWorld(
            WorldLoadLifecyclePhase phase,
            bool generatedWorld)
            => new WorldLoadLifecycleState(
                Capability, phase,
                new WorldLoadLifecycleStateValues(
                    generatedWorld, RequiresTeardown, string.Empty));

        internal WorldLoadLifecycleState WithFailure(
            WorldLoadLifecyclePhase phase,
            bool requiresTeardown,
            string failureReason)
            => new WorldLoadLifecycleState(
                Capability, phase,
                new WorldLoadLifecycleStateValues(
                    GeneratedWorld, requiresTeardown, failureReason));
    }

    internal sealed class WorldLoadLifecycleStateValues
    {
        internal bool GeneratedWorld { get; }
        internal bool RequiresTeardown { get; }
        internal string FailureReason { get; }

        internal WorldLoadLifecycleStateValues(
            bool generatedWorld,
            bool requiresTeardown,
            string failureReason)
        {
            GeneratedWorld = generatedWorld;
            RequiresTeardown = requiresTeardown;
            FailureReason = failureReason ?? string.Empty;
        }
    }

    public sealed class WorldLoadTransitionResult
    {
        public bool Succeeded { get; }
        public WorldLoadLifecycleState State { get; }
        public WorldLoadCapability Capability => State.Capability;
        public string Failure { get; }

        internal WorldLoadTransitionResult(
            bool succeeded,
            WorldLoadLifecycleState state,
            string failure)
        {
            Succeeded = succeeded;
            State = state ?? throw new ArgumentNullException(nameof(state));
            Failure = failure ?? string.Empty;
        }
    }

    public sealed class WorldLoadLifecycleMatch
    {
        public WorldLoadCapability Capability { get; }
        public WorldLoadLifecyclePhase Phase { get; }

        public WorldLoadLifecycleMatch(
            WorldLoadCapability capability,
            WorldLoadLifecyclePhase phase)
        {
            Capability = capability ?? throw new ArgumentNullException(nameof(capability));
            if (!Enum.IsDefined(typeof(WorldLoadLifecyclePhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));
            Phase = phase;
        }
    }
}
