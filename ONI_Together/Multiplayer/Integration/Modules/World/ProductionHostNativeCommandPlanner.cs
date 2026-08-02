using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.Integration.Modules.World
{
    public sealed class ProductionHostNativeCommandPlanner
        : IHostNativeCapturePlanner
    {
        private readonly IEntityIdentityReservationPort _identities;
        private readonly IIncubationPendingLifecyclePort _incubation;

        public ProductionHostNativeCommandPlanner(
            IEntityIdentityReservationPort identities,
            IIncubationPendingLifecyclePort incubation)
        {
            _identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
            _incubation = incubation
                ?? throw new ArgumentNullException(nameof(incubation));
        }

        public HostNativeCapturePlan Prepare(
            HostNativeObservationCapture capture,
            HostNativeAuthorityContext authority)
        {
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            if (authority == null)
                throw new ArgumentNullException(nameof(authority));
            return capture.Receiver switch
            {
                HostNativeReceiverClassification.ElementResourceSpawn =>
                    PrepareSpawn(capture, authority),
                HostNativeReceiverClassification.IncubationStateMachine =>
                    PrepareIncubation(capture, authority),
                _ => throw new ArgumentOutOfRangeException(nameof(capture))
            };
        }

        private HostNativeCapturePlan PrepareSpawn(
            HostNativeObservationCapture capture,
            HostNativeAuthorityContext authority)
        {
            NativeSpawnCaptureParameters parameters = DecodeSpawn(capture);
            EntityLifecycleIdentity identity = Reserve(
                EntityFamily.ElementResource,
                parameters.ElementHash,
                parameters.WorldId,
                authority);
            var descriptor = new ElementResourceDescriptor(
                parameters.ElementId,
                new WorldPosition(
                    parameters.PositionX,
                    parameters.PositionY,
                    parameters.PositionZ),
                parameters.Mass,
                parameters.Temperature,
                parameters.DiseaseIndex,
                parameters.DiseaseCount,
                parameters.PreventMerge,
                false,
                parameters.ForceTemperature,
                identity);
            return new HostNativeCapturePlan(new EntityLifecycleCommand(
                EntityLifecycleOperation.Create,
                identity,
                EntityLifecycleDescriptorPayloadCodec.EncodeElementResource(
                    descriptor)));
        }

        private HostNativeCapturePlan PrepareIncubation(
            HostNativeObservationCapture capture,
            HostNativeAuthorityContext authority)
        {
            NativeIncubationCaptureParameters parameters = DecodeIncubation(capture);
            PendingIncubationTransition transition = CreateTransition(parameters);
            PendingIncubationRecord pending = parameters.Phase switch
            {
                IncubationTransitionCommit.TransitionPhase.Start =>
                    ReserveIncubationStart(transition, authority),
                IncubationTransitionCommit.TransitionPhase.Complete =>
                    _incubation.ReserveComplete(transition, authority.Reservations),
                _ => throw new ArgumentOutOfRangeException(nameof(capture))
            };
            var descriptor = new CreatureDescriptor(
                pending.CreatureTemplateId,
                new ImmutablePayload(Array.Empty<byte>()),
                pending.Identity);
            var commit = new IncubationTransitionCommit(
                parameters.IncubatorTarget,
                authority.CausalTicket,
                authority.RandomStream,
                descriptor,
                new ExpectedBindingDescriptor(pending.Identity),
                parameters.Phase);
            return new HostNativeCapturePlan(commit);
        }

        private static NativeSpawnCaptureParameters DecodeSpawn(
            HostNativeObservationCapture capture)
        {
            if (!HostNativeCaptureCodecs.DecodeSpawn(
                    capture.CanonicalParameters,
                    out NativeSpawnCaptureParameters parameters,
                    out string error))
            {
                throw new ArgumentException(
                    "Native spawn capture parameters are invalid: " + error,
                    nameof(capture));
            }
            if (parameters.WorldId != capture.WorldPrefab.WorldId
                || parameters.ElementHash != capture.WorldPrefab.PrefabHash
                || parameters.ManualActivation)
            {
                throw new ArgumentException(
                    "Native spawn capture facts do not match the receiver world.",
                    nameof(capture));
            }
            return parameters;
        }

        private static NativeIncubationCaptureParameters DecodeIncubation(
            HostNativeObservationCapture capture)
        {
            if (!HostNativeCaptureCodecs.DecodeIncubation(
                    capture.CanonicalParameters,
                    out NativeIncubationCaptureParameters parameters,
                    out string error))
            {
                throw new ArgumentException(
                    "Native incubation capture parameters are invalid: " + error,
                    nameof(capture));
            }
            SyncTargetId target = parameters.IncubatorTarget;
            if (target.Scope != CommandScope.Building
                || target.WorldId != capture.WorldPrefab.WorldId
                || target.PrefabHash != capture.WorldPrefab.PrefabHash)
            {
                throw new ArgumentException(
                    "Native incubation target does not match the receiver world.",
                    nameof(capture));
            }
            return parameters;
        }

        private static PendingIncubationTransition CreateTransition(
            NativeIncubationCaptureParameters parameters)
            => new PendingIncubationTransition(
                parameters.IncubatorTarget,
                parameters.CreatureTemplateId,
                parameters.CreaturePrefabHash);

        private PendingIncubationRecord ReserveIncubationStart(
            PendingIncubationTransition transition,
            HostNativeAuthorityContext authority)
        {
            EntityLifecycleIdentity identity = Reserve(
                EntityFamily.Creature,
                transition.CreaturePrefabHash,
                transition.IncubatorTarget.WorldId,
                authority);
            return _incubation.ReserveStart(
                transition,
                identity,
                authority.Reservations);
        }

        private EntityLifecycleIdentity Reserve(
            EntityFamily family,
            int prefabHash,
            int worldId,
            HostNativeAuthorityContext authority)
        {
            EntityIdentityReservationResult reservation = _identities.Reserve(
                new[] { new EntityAllocationDescriptor(family, prefabHash, worldId) },
                authority.Reservations);
            if (reservation.Identities.Count != 1)
                throw new InvalidOperationException(
                    "Host-native identity reservation did not return exactly one identity.");
            return reservation.Identities[0];
        }
    }
}
