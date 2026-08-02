using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public enum HostNativeReceiverClassification
    {
        ElementResourceSpawn = 1,
        IncubationStateMachine = 2
    }

    public sealed class HostNativeWorldPrefabFacts
    {
        public int WorldId { get; }
        public int PrefabHash { get; }

        public HostNativeWorldPrefabFacts(int worldId, int prefabHash)
        {
            if (worldId < 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            if (prefabHash == 0)
                throw new ArgumentOutOfRangeException(nameof(prefabHash));
            WorldId = worldId;
            PrefabHash = prefabHash;
        }
    }

    public sealed class HostNativeLocalCorrelation
    {
        public const int MaximumLength = 256;

        public string Value { get; }

        public HostNativeLocalCorrelation(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    "A local correlation value is required.", nameof(value));
            if (value.Length > MaximumLength)
                throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }
    }

    public sealed class HostNativeObservationCapture
    {
        public SyncMethodDescriptor IngressDescriptor { get; }
        public HostNativeReceiverClassification Receiver { get; }
        public ImmutablePayload CanonicalParameters { get; }
        public HostNativeWorldPrefabFacts WorldPrefab { get; }
        public HostNativeLocalCorrelation Correlation { get; }

        public HostNativeObservationCapture(
            SyncMethodDescriptor ingressDescriptor,
            HostNativeReceiverClassification receiver,
            ImmutablePayload canonicalParameters,
            HostNativeWorldPrefabFacts worldPrefab,
            HostNativeLocalCorrelation correlation)
        {
            if (ingressDescriptor == null)
                throw new ArgumentNullException(nameof(ingressDescriptor));
            if (!Enum.IsDefined(
                    typeof(HostNativeReceiverClassification), receiver))
            {
                throw new ArgumentOutOfRangeException(nameof(receiver));
            }
            if (canonicalParameters == null || canonicalParameters.Length == 0
                || canonicalParameters.Length > WorldCanonicalValueWire.MaximumBytes)
            {
                throw new ArgumentException(
                    "Canonical native capture parameters are missing or oversized.",
                    nameof(canonicalParameters));
            }

            IngressDescriptor = ingressDescriptor;
            Receiver = receiver;
            CanonicalParameters = new ImmutablePayload(
                canonicalParameters.ToArray());
            WorldPrefab = worldPrefab
                ?? throw new ArgumentNullException(nameof(worldPrefab));
            Correlation = correlation
                ?? throw new ArgumentNullException(nameof(correlation));
        }
    }

    public interface IHostNativeObservationCapturePort
    {
        void Capture(HostNativeObservationCapture capture);
    }

    public sealed class NativeSpawnCaptureParameters
    {
        public const string SchemaId = "host-native.element-resource-spawn.v1";

        public string CaptureSchemaId { get; }
        public int WorldId { get; }
        public string ElementId { get; }
        public int ElementHash { get; }
        public float PositionX { get; }
        public float PositionY { get; }
        public float PositionZ { get; }
        public float Mass { get; }
        public float Temperature { get; }
        public byte DiseaseIndex { get; }
        public int DiseaseCount { get; }
        public bool PreventMerge { get; }
        public bool ForceTemperature { get; }
        public bool ManualActivation { get; }

        public NativeSpawnCaptureParameters(
            string captureSchemaId,
            int worldId,
            string elementId,
            int elementHash,
            float positionX,
            float positionY,
            float positionZ,
            float mass,
            float temperature,
            byte diseaseIndex,
            int diseaseCount,
            bool preventMerge,
            bool forceTemperature,
            bool manualActivation)
        {
            if (!string.Equals(captureSchemaId, SchemaId, StringComparison.Ordinal))
                throw new ArgumentException(
                    "Unsupported native spawn capture schema.",
                    nameof(captureSchemaId));
            if (worldId < 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            if (string.IsNullOrWhiteSpace(elementId))
                throw new ArgumentException("Element id is required.", nameof(elementId));
            if (elementHash == 0)
                throw new ArgumentOutOfRangeException(nameof(elementHash));
            if (!IsFinite(positionX) || !IsFinite(positionY) || !IsFinite(positionZ))
                throw new ArgumentOutOfRangeException(nameof(positionX));
            if (!IsFinite(mass) || mass <= 0)
                throw new ArgumentOutOfRangeException(nameof(mass));
            if (!IsFinite(temperature))
                throw new ArgumentOutOfRangeException(nameof(temperature));
            if (diseaseCount < 0)
                throw new ArgumentOutOfRangeException(nameof(diseaseCount));

            CaptureSchemaId = captureSchemaId;
            WorldId = worldId;
            ElementId = elementId;
            ElementHash = elementHash;
            PositionX = positionX;
            PositionY = positionY;
            PositionZ = positionZ;
            Mass = mass;
            Temperature = temperature;
            DiseaseIndex = diseaseIndex;
            DiseaseCount = diseaseCount;
            PreventMerge = preventMerge;
            ForceTemperature = forceTemperature;
            ManualActivation = manualActivation;
        }

        private static bool IsFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public sealed class NativeIncubationCaptureParameters
    {
        public const string SchemaId = "host-native.incubation-transition.v1";

        public string CaptureSchemaId { get; }
        public SyncTargetId IncubatorTarget { get; }
        public string CreatureTemplateId { get; }
        public int CreaturePrefabHash { get; }
        public IncubationTransitionCommit.TransitionPhase Phase { get; }

        public NativeIncubationCaptureParameters(
            string captureSchemaId,
            SyncTargetId incubatorTarget,
            string creatureTemplateId,
            int creaturePrefabHash,
            IncubationTransitionCommit.TransitionPhase phase)
        {
            if (!string.Equals(captureSchemaId, SchemaId, StringComparison.Ordinal))
                throw new ArgumentException(
                    "Unsupported native incubation capture schema.",
                    nameof(captureSchemaId));
            if (incubatorTarget?.Scope != CommandScope.Building)
            {
                throw new ArgumentException(
                    "Incubation requires an exact building-bound incubator target.",
                    nameof(incubatorTarget));
            }
            if (string.IsNullOrWhiteSpace(creatureTemplateId))
                throw new ArgumentException(
                    "Creature template id is required.", nameof(creatureTemplateId));
            if (creaturePrefabHash == 0)
                throw new ArgumentOutOfRangeException(nameof(creaturePrefabHash));
            if (!Enum.IsDefined(
                    typeof(IncubationTransitionCommit.TransitionPhase), phase))
            {
                throw new ArgumentOutOfRangeException(nameof(phase));
            }

            CaptureSchemaId = captureSchemaId;
            IncubatorTarget = incubatorTarget;
            CreatureTemplateId = creatureTemplateId;
            CreaturePrefabHash = creaturePrefabHash;
            Phase = phase;
        }
    }

    public static class HostNativeCaptureCodecs
    {
        public static ImmutablePayload EncodeSpawn(
            NativeSpawnCaptureParameters parameters)
            => WorldCanonicalValueWire.Encode(
                parameters ?? throw new ArgumentNullException(nameof(parameters)));

        public static bool DecodeSpawn(
            ImmutablePayload payload,
            out NativeSpawnCaptureParameters parameters,
            out string error)
            => Decode(payload, NativeSpawnCaptureParameters.SchemaId,
                out parameters, out error);

        public static ImmutablePayload EncodeIncubation(
            NativeIncubationCaptureParameters parameters)
            => WorldCanonicalValueWire.Encode(
                parameters ?? throw new ArgumentNullException(nameof(parameters)));

        public static bool DecodeIncubation(
            ImmutablePayload payload,
            out NativeIncubationCaptureParameters parameters,
            out string error)
            => Decode(payload, NativeIncubationCaptureParameters.SchemaId,
                out parameters, out error);

        private static bool Decode<TParameters>(
            ImmutablePayload payload,
            string expectedSchemaId,
            out TParameters parameters,
            out string error)
            where TParameters : class
        {
            if (!WorldCanonicalValueWire.TryDecode(
                    payload, out parameters, out error))
            {
                return false;
            }
            string schemaId = parameters switch
            {
                NativeSpawnCaptureParameters spawn => spawn.CaptureSchemaId,
                NativeIncubationCaptureParameters incubation => incubation.CaptureSchemaId,
                _ => null
            };
            if (string.Equals(schemaId, expectedSchemaId, StringComparison.Ordinal))
                return true;

            parameters = null;
            error = "Native capture payload schema does not match its ingress.";
            return false;
        }
    }
}
