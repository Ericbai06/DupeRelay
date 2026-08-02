using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class CryoTankActivationCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public CryoTankActivationCommit(SyncTargetId target)
            => Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
    }

    public sealed class ParticleDirectionCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public ExpectedIntegerTransition Direction { get; }

        public ParticleDirectionCommit(
            SyncTargetId target,
            ExpectedIntegerTransition direction)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            Direction = direction ?? throw new ArgumentNullException(nameof(direction));
        }
    }

    public enum RocketSettingsTargetKind
    {
        DestinationSelector = 1,
        ControlStation = 2
    }

    public sealed class RocketSettingsValue
    {
        public bool HasDestination { get; }
        public AxialCoordinateValue Destination { get; }
        public SyncTargetId PadTarget { get; }
        public bool Repeat { get; }
        public bool RestrictWhenGrounded { get; }

        public RocketSettingsValue(
            bool hasDestination,
            AxialCoordinateValue destination,
            SyncTargetId padTarget,
            bool repeat,
            bool restrictWhenGrounded)
        {
            DlcTargetInvariant.RequireOptionalBuilding(padTarget, nameof(padTarget));
            if (!hasDestination && padTarget != null)
                throw new ArgumentException("A launch pad requires a destination.", nameof(padTarget));
            HasDestination = hasDestination;
            Destination = destination;
            PadTarget = padTarget;
            Repeat = repeat;
            RestrictWhenGrounded = restrictWhenGrounded;
        }
    }

    public sealed class RocketSettingsCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public RocketSettingsTargetKind Kind { get; }
        public RocketSettingsValue Settings { get; }
        public DlcRevisionTransition Revision { get; }

        public RocketSettingsCommit(
            SyncTargetId target,
            RocketSettingsTargetKind kind,
            RocketSettingsValue settings,
            DlcRevisionTransition revision)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (!Enum.IsDefined(typeof(RocketSettingsTargetKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            if (kind == RocketSettingsTargetKind.ControlStation
                && (settings.HasDestination || settings.PadTarget != null || settings.Repeat))
                throw new ArgumentException("Control station settings cannot carry destination fields.");
            Kind = kind;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public sealed class ClusterLocationFilterValue
    {
        private readonly AxialCoordinateValue[] _activeLocations;
        public bool ActiveInSpace { get; }
        public IReadOnlyList<AxialCoordinateValue> ActiveLocations => _activeLocations;

        public ClusterLocationFilterValue(
            bool activeInSpace,
            IEnumerable<AxialCoordinateValue> activeLocations)
        {
            _activeLocations = activeLocations?.ToArray()
                ?? throw new ArgumentNullException(nameof(activeLocations));
            if (_activeLocations.Distinct().Count() != _activeLocations.Length)
                throw new ArgumentException("Cluster locations must be unique.", nameof(activeLocations));
            ActiveInSpace = activeInSpace;
        }
    }

    public sealed class ClusterLocationFilterCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public ClusterLocationFilterValue Filter { get; }
        public DlcRevisionTransition Revision { get; }

        public ClusterLocationFilterCommit(
            SyncTargetId target,
            ClusterLocationFilterValue filter,
            DlcRevisionTransition revision)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            Filter = filter ?? throw new ArgumentNullException(nameof(filter));
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public sealed class SetLockerCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public ExpectedBooleanTransition Pending { get; }

        public SetLockerCommit(SyncTargetId target, ExpectedBooleanTransition pending)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            Pending = pending ?? throw new ArgumentNullException(nameof(pending));
        }
    }

    public sealed class StudyableCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public ExpectedBooleanTransition Marked { get; }

        public StudyableCommit(SyncTargetId target, ExpectedBooleanTransition marked)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            Marked = marked ?? throw new ArgumentNullException(nameof(marked));
        }
    }

    public sealed class TemporalTearCommit : ICommandPayload
    {
        public SyncTargetId OpenerTarget { get; }
        public TemporalTearCommit(SyncTargetId openerTarget)
            => OpenerTarget = DlcTargetInvariant.RequireEntity(
                openerTarget, nameof(openerTarget));
    }

    public sealed class MinnowDeliveryCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public ExpectedBooleanTransition DeliveryEnabled { get; }

        public MinnowDeliveryCommit(
            SyncTargetId target,
            ExpectedBooleanTransition deliveryEnabled)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            DeliveryEnabled = deliveryEnabled
                ?? throw new ArgumentNullException(nameof(deliveryEnabled));
        }
    }

    public sealed class MinnowDiscoverCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public ExpectedBooleanTransition QuestDiscovered { get; }

        public MinnowDiscoverCommit(
            SyncTargetId target,
            ExpectedBooleanTransition questDiscovered)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            QuestDiscovered = questDiscovered
                ?? throw new ArgumentNullException(nameof(questDiscovered));
            if (questDiscovered.Expected || !questDiscovered.Desired)
                throw new ArgumentException(
                    "Minnow discovery must transition the host quest state from false to true.");
        }
    }
}
