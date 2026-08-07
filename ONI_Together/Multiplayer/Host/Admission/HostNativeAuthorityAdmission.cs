using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.Host.Admission
{
    public sealed class HostNativeAuthorityContext
    {
        public HostNativeAuthorityProof AuthorityProof { get; }
        public HostCausalTicket CausalTicket { get; }
        public RandomStreamId RandomStream { get; }
        public IAuthorityPlanReservationCollector Reservations { get; }

        internal HostNativeAuthorityContext(
            HostNativeAuthorityProof authorityProof,
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            IAuthorityPlanReservationCollector reservations)
        {
            AuthorityProof = authorityProof
                ?? throw new ArgumentNullException(nameof(authorityProof));
            CausalTicket = causalTicket
                ?? throw new ArgumentNullException(nameof(causalTicket));
            RandomStream = randomStream
                ?? throw new ArgumentNullException(nameof(randomStream));
            Reservations = reservations
                ?? throw new ArgumentNullException(nameof(reservations));
        }
    }

    public sealed class HostNativeCapturePlan
    {
        public ICommandPayload Commit { get; }

        public HostNativeCapturePlan(EntityLifecycleCommand commit)
            : this((ICommandPayload)(commit
                ?? throw new ArgumentNullException(nameof(commit))))
        {
        }

        public HostNativeCapturePlan(IncubationTransitionCommit commit)
            : this((ICommandPayload)(commit
                ?? throw new ArgumentNullException(nameof(commit))))
        {
        }

        private HostNativeCapturePlan(ICommandPayload commit)
        {
            Commit = commit;
        }
    }

    public interface IHostNativeCapturePlanner
    {
        HostNativeCapturePlan Prepare(
            HostNativeObservationCapture capture,
            HostNativeAuthorityContext authority);
    }

    internal sealed class HostNativeCaptureEvidence
    {
        private const string NativeFingerprintPrefix =
            "native:9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095:";
        private const string SpawnFingerprint =
            NativeFingerprintPrefix + "substance.spawn-resource";
        private const string IncubationStartFingerprint =
            NativeFingerprintPrefix + "world.incubation.go-to";
        private const string IncubationCompleteFingerprint =
            NativeFingerprintPrefix + "world.incubation.spawn-baby";
        private static readonly string[] SpawnParameterTypes =
        {
            "UnityEngine.Vector3",
            "System.Single",
            "System.Single",
            "System.Byte",
            "System.Int32",
            "System.Boolean",
            "System.Boolean",
            "System.Boolean"
        };
        private static readonly string[] IncubationStartParameterTypes =
        {
            "StateMachine+BaseState"
        };
        private static readonly string[] IncubationCompleteParameterTypes =
        {
            "IncubationMonitor+Instance"
        };

        private readonly HostNativeObservationCapture _capture;
        private readonly NativeSpawnCaptureParameters _spawn;
        private readonly NativeIncubationCaptureParameters _incubation;
        private readonly bool _isIncubationStart;

        private HostNativeCaptureEvidence(
            HostNativeObservationCapture capture,
            NativeSpawnCaptureParameters spawn,
            NativeIncubationCaptureParameters incubation,
            bool isIncubationStart)
        {
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
            _spawn = spawn;
            _incubation = incubation;
            _isIncubationStart = isIncubationStart;
        }

        internal int WorldId => _capture.WorldPrefab.WorldId;
        internal HostNativeLocalCorrelation Correlation => _capture.Correlation;

        internal static HostNativeCaptureEvidence Parse(
            HostNativeObservationCapture capture)
        {
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            switch (capture.Receiver)
            {
                case HostNativeReceiverClassification.ElementResourceSpawn:
                    return ParseSpawnCapture(capture);

                case HostNativeReceiverClassification.IncubationStateMachine:
                    return ParseIncubationCapture(capture);

                default:
                    throw new ArgumentOutOfRangeException(nameof(capture));
            }
        }

        private static HostNativeCaptureEvidence ParseSpawnCapture(
            HostNativeObservationCapture capture)
        {
            RequireSpawnDescriptor(capture.IngressDescriptor);
            if (!HostNativeCaptureCodecs.DecodeSpawn(
                    capture.CanonicalParameters,
                    out NativeSpawnCaptureParameters spawn,
                    out string error))
            {
                throw new ArgumentException(
                    "Native spawn capture bytes are invalid: " + error,
                    nameof(capture));
            }
            if (spawn.WorldId != capture.WorldPrefab.WorldId
                || spawn.ElementHash != capture.WorldPrefab.PrefabHash)
            {
                throw new ArgumentException(
                    "Native spawn capture facts do not match its canonical payload.",
                    nameof(capture));
            }
            if (spawn.ManualActivation)
            {
                throw new ArgumentException(
                    "Manual native resource activation has no canonical command.",
                    nameof(capture));
            }
            return new HostNativeCaptureEvidence(capture, spawn, null, false);
        }

        private static HostNativeCaptureEvidence ParseIncubationCapture(
            HostNativeObservationCapture capture)
        {
            bool isStart = RequireIncubationDescriptor(capture.IngressDescriptor);
            if (!HostNativeCaptureCodecs.DecodeIncubation(
                    capture.CanonicalParameters,
                    out NativeIncubationCaptureParameters incubation,
                    out string error))
            {
                throw new ArgumentException(
                    "Native incubation capture bytes are invalid: " + error,
                    nameof(capture));
            }
            bool isStartPhase = incubation.Phase
                == IncubationTransitionCommit.TransitionPhase.Start;
            if (isStart != isStartPhase)
            {
                throw new ArgumentException(
                    "Native incubation descriptor does not match its transition phase.",
                    nameof(capture));
            }
            return new HostNativeCaptureEvidence(capture, null, incubation, isStart);
        }

        internal void ValidatePlan(
            HostNativeCapturePlan plan,
            HostNativeAuthorityContext authority)
        {
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));
            if (authority == null)
                throw new ArgumentNullException(nameof(authority));
            switch (_capture.Receiver)
            {
                case HostNativeReceiverClassification.ElementResourceSpawn:
                    if (plan.Commit is not EntityLifecycleCommand lifecycle)
                    {
                        throw new ArgumentException(
                            "Native spawn capture planner returned the wrong commit type.",
                            nameof(plan));
                    }
                    ValidateSpawnCommand(lifecycle, authority);
                    return;

                case HostNativeReceiverClassification.IncubationStateMachine:
                    if (plan.Commit is not IncubationTransitionCommit incubation)
                    {
                        throw new ArgumentException(
                            "Native incubation capture planner returned the wrong commit type.",
                            nameof(plan));
                    }
                    ValidateIncubationCommit(incubation, authority);
                    return;

                default:
                    throw new ArgumentOutOfRangeException(nameof(_capture));
            }
        }

        internal HostNativeObservation CreateObservation(
            HostNativeAuthorityContext authority,
            HostNativeCapturePlan plan)
        {
            if (authority == null)
                throw new ArgumentNullException(nameof(authority));
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));
            return plan.Commit switch
            {
                EntityLifecycleCommand lifecycle => new HostNativeSpawnObservation(
                    authority.AuthorityProof,
                    authority.CausalTicket,
                    authority.RandomStream,
                    _capture.Correlation,
                    lifecycle),
                IncubationTransitionCommit incubation =>
                    new HostNativeIncubationObservation(
                        authority.AuthorityProof, _capture.Correlation, incubation),
                _ => throw new ArgumentOutOfRangeException(nameof(plan))
            };
        }

        private static void RequireSpawnDescriptor(SyncMethodDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentNullException(nameof(descriptor));
            if (!string.Equals(
                    descriptor.BindingFingerprint,
                    SpawnFingerprint,
                    StringComparison.Ordinal)
                || !string.Equals(
                    descriptor.DeclaringTypeName,
                    "Substance",
                    StringComparison.Ordinal)
                || !string.Equals(
                    descriptor.MethodName,
                    "SpawnResource",
                    StringComparison.Ordinal)
                || !string.Equals(
                    descriptor.ReturnTypeName,
                    "UnityEngine.GameObject",
                    StringComparison.Ordinal)
                || descriptor.ReturnPolicy != ProposalReturnPolicy.ExplicitAdapter
                || !string.Equals(
                    descriptor.ProposalReturnAdapterId,
                    "discarded-result-capture.v1",
                    StringComparison.Ordinal)
                || !MatchesParameterTypes(
                    descriptor.ParameterTypeNames,
                    SpawnParameterTypes))
            {
                throw new ArgumentException(
                    "Native spawn capture does not carry the exact Native ingress descriptor.",
                    nameof(descriptor));
            }
        }

        private static bool RequireIncubationDescriptor(
            SyncMethodDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentNullException(nameof(descriptor));
            RequireVoidReturnContract(descriptor);
            if (IsIncubationStartDescriptor(descriptor)) return true;
            if (IsIncubationCompleteDescriptor(descriptor)) return false;
            throw new ArgumentException(
                "Native incubation capture does not carry an exact Native ingress descriptor.",
                nameof(descriptor));
        }

        private static void RequireVoidReturnContract(
            SyncMethodDescriptor descriptor)
        {
            if (descriptor.ReturnPolicy != ProposalReturnPolicy.Void
                || !string.IsNullOrEmpty(descriptor.ProposalReturnAdapterId)
                || !string.Equals(
                    descriptor.ReturnTypeName,
                    "System.Void",
                    StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Native incubation capture has a non-canonical return contract.",
                    nameof(descriptor));
            }
        }

        private static bool IsIncubationStartDescriptor(
            SyncMethodDescriptor descriptor)
            => string.Equals(
                    descriptor.BindingFingerprint,
                    IncubationStartFingerprint,
                    StringComparison.Ordinal)
                && string.Equals(
                    descriptor.DeclaringTypeName,
                    "StateMachine+Instance",
                    StringComparison.Ordinal)
                && string.Equals(
                    descriptor.MethodName,
                    "GoTo",
                    StringComparison.Ordinal)
                && MatchesParameterTypes(
                    descriptor.ParameterTypeNames,
                    IncubationStartParameterTypes);

        private static bool IsIncubationCompleteDescriptor(
            SyncMethodDescriptor descriptor)
            => string.Equals(
                    descriptor.BindingFingerprint,
                    IncubationCompleteFingerprint,
                    StringComparison.Ordinal)
                && string.Equals(
                    descriptor.DeclaringTypeName,
                    "IncubationMonitor",
                    StringComparison.Ordinal)
                && string.Equals(
                    descriptor.MethodName,
                    "SpawnBaby",
                    StringComparison.Ordinal)
                && MatchesParameterTypes(
                    descriptor.ParameterTypeNames,
                    IncubationCompleteParameterTypes);

        private void ValidateSpawnCommand(
            EntityLifecycleCommand command,
            HostNativeAuthorityContext authority)
        {
            if (command.Operation != EntityLifecycleOperation.Create
                || command.Identity.Descriptor.Family
                    != EntityFamily.ElementResource)
            {
                throw new ArgumentException(
                    "Native spawn plan is not an element-resource lifecycle Create.",
                    nameof(command));
            }
            ValidateAuthorityContext(authority);
            ElementResourceDescriptor resource;
            try
            {
                resource = EntityLifecycleDescriptorPayloadCodec.DecodeElementResource(
                    command.DescriptorPayload, command.Identity);
            }
            catch (Exception exception) when (
                exception is System.IO.InvalidDataException
                or System.IO.EndOfStreamException
                or ArgumentException)
            {
                throw new ArgumentException(
                    "Native spawn lifecycle descriptor is invalid.",
                    nameof(command),
                    exception);
            }
            EntityLifecycleIdentity identity = command.Identity;
            if (identity.Descriptor.Family != EntityFamily.ElementResource
                || identity.Descriptor.WorldId != _spawn.WorldId
                || identity.Descriptor.PrefabHash != _spawn.ElementHash
                || !string.Equals(resource.ElementId, _spawn.ElementId,
                    StringComparison.Ordinal)
                || resource.Position.X != _spawn.PositionX
                || resource.Position.Y != _spawn.PositionY
                || resource.Position.Z != _spawn.PositionZ
                || resource.Mass != _spawn.Mass
                || resource.Temperature != _spawn.Temperature
                || resource.DiseaseIndex != _spawn.DiseaseIndex
                || resource.DiseaseCount != _spawn.DiseaseCount
                || resource.PreventMerge != _spawn.PreventMerge
                || resource.ForceCopyElement
                || resource.ForceTemperature != _spawn.ForceTemperature)
            {
                throw new ArgumentException(
                    "Native spawn plan does not preserve the validated capture facts.",
                    nameof(command));
            }
        }

        private void ValidateIncubationCommit(
            IncubationTransitionCommit commit,
            HostNativeAuthorityContext authority)
        {
            ValidateIncubationAuthority(commit, authority);
            EntityLifecycleIdentity identity = commit.Result.Identity;
            if (commit.Phase != _incubation.Phase
                || (_isIncubationStart
                    != (commit.Phase
                        == IncubationTransitionCommit.TransitionPhase.Start))
                || !string.Equals(
                    commit.Result.TemplateId,
                    _incubation.CreatureTemplateId,
                    StringComparison.Ordinal)
                || commit.Result.TemplateArguments.Length != 0
                || identity.Descriptor.Family != EntityFamily.Creature
                || identity.Descriptor.PrefabHash != _incubation.CreaturePrefabHash
                || identity.Descriptor.WorldId != _capture.WorldPrefab.WorldId
                || commit.IncubatorTarget.WorldId != _capture.WorldPrefab.WorldId
                || commit.IncubatorTarget.PrefabHash
                    != _capture.WorldPrefab.PrefabHash
                || !commit.ExpectedBinding.Matches(identity))
            {
                throw new ArgumentException(
                    "Native incubation plan does not preserve the validated capture facts.",
                    nameof(commit));
            }
        }

        private static void ValidateIncubationAuthority(
            IncubationTransitionCommit commit,
            HostNativeAuthorityContext authority)
        {
            if (!commit.CausalTicket.Equals(authority.CausalTicket)
                || !commit.RandomStream.Equals(authority.RandomStream))
            {
                throw new ArgumentException(
                    "Host-native planner altered coordinator-issued authority fields.",
                    nameof(commit));
            }
            ValidateAuthorityContext(authority);
        }

        private static void ValidateAuthorityContext(
            HostNativeAuthorityContext authority)
        {
            HostNativeAuthorityProof proof = authority.AuthorityProof;
            HostCausalTicket ticket = authority.CausalTicket;
            if (proof.CanonicalGeneration != ticket.Generation
                || proof.Tick != ticket.Tick
                || proof.AuthoritySequence != ticket.Sequence)
            {
                throw new ArgumentException(
                    "Host-native authority proof and causal ticket do not match.",
                    nameof(authority));
            }
        }

        private static bool MatchesParameterTypes(
            IReadOnlyList<string> actual,
            IReadOnlyList<string> expected)
        {
            if (actual == null || actual.Count != expected.Count)
                return false;
            for (int index = 0; index < actual.Count; index++)
            {
                if (!string.Equals(actual[index], expected[index],
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
