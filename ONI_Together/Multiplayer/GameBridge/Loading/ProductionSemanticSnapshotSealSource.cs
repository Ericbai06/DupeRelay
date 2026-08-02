using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class ProductionSemanticSnapshotContributors
    {
        public IReadOnlyWorldSnapshotStatePort GridWorld { get; }
        public IReadOnlyStateHashContributor LifecycleBindings { get; }
        public IReadOnlyStateHashContributor RegistryFingerprints { get; }
        public ICanonicalNativeSimulationSnapshotPort NativeSimulationState { get; }
        public IReadOnlyStateHashContributor DomainLedger { get; }

        public ProductionSemanticSnapshotContributors(
            IReadOnlyWorldSnapshotStatePort gridWorld,
            IReadOnlyStateHashContributor lifecycleBindings,
            IReadOnlyStateHashContributor registryFingerprints,
            ICanonicalNativeSimulationSnapshotPort nativeSimulationState,
            IReadOnlyStateHashContributor domainLedger)
        {
            GridWorld = gridWorld ?? throw new ArgumentNullException(nameof(gridWorld));
            LifecycleBindings = lifecycleBindings
                ?? throw new ArgumentNullException(nameof(lifecycleBindings));
            RegistryFingerprints = registryFingerprints
                ?? throw new ArgumentNullException(nameof(registryFingerprints));
            NativeSimulationState = nativeSimulationState
                ?? throw new ArgumentNullException(nameof(nativeSimulationState));
            DomainLedger = domainLedger
                ?? throw new ArgumentNullException(nameof(domainLedger));
        }

        internal IReadOnlyStateHashContributor[] Freeze()
            => new IReadOnlyStateHashContributor[]
            {
                GridWorld,
                LifecycleBindings,
                RegistryFingerprints,
                NativeSimulationState,
                DomainLedger
            };
    }

    public sealed class ProductionSemanticSnapshotSealSource :
        ISemanticSnapshotSealSource
    {
        private const int SchemaVersion = 1;
        private const int MaximumContributorIdBytes = 1_024;
        private static readonly Encoding CanonicalUtf8 = new UTF8Encoding(false, true);
        private readonly IReadOnlyStateHashContributor[] _contributors;
        private readonly string[] _contributorIds;

        public IReadOnlyList<string> ContributorIds
            => Array.AsReadOnly(_contributorIds);

        public ProductionSemanticSnapshotSealSource(
            ProductionSemanticSnapshotContributors contributors)
        {
            if (contributors == null)
                throw new ArgumentNullException(nameof(contributors));
            IReadOnlyStateHashContributor[] frozen = contributors.Freeze();
            if (frozen.Length == 0)
            {
                throw new ArgumentException(
                    "At least one semantic snapshot contributor is required.",
                    nameof(contributors));
            }
            foreach (IReadOnlyStateHashContributor contributor in frozen)
                ValidateContributor(contributor);
            Array.Sort(
                frozen,
                (left, right) => StringComparer.Ordinal.Compare(
                    left.ContributorId,
                    right.ContributorId));
            for (int index = 1; index < frozen.Length; index++)
            {
                if (StringComparer.Ordinal.Equals(
                        frozen[index - 1].ContributorId,
                        frozen[index].ContributorId))
                {
                    throw new ArgumentException(
                        "Semantic snapshot contributor ids must be unique.",
                        nameof(contributors));
                }
            }
            _contributors = frozen;
            _contributorIds = frozen.Select(item => item.ContributorId).ToArray();
        }

        public ImmutablePayload CaptureSemanticSeals()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, CanonicalUtf8, true);
            writer.Write(SchemaVersion);
            writer.Write(_contributors.Length);
            foreach (IReadOnlyStateHashContributor contributor in _contributors)
                WriteSeal(writer, contributor);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        private static void WriteSeal(
            BinaryWriter writer,
            IReadOnlyStateHashContributor contributor)
        {
            byte[] id = CanonicalUtf8.GetBytes(contributor.ContributorId);
            ImmutablePayload state = contributor.CaptureCanonicalState()
                ?? throw new InvalidOperationException(
                    "Semantic snapshot contributor returned no canonical state.");
            if (state.Length == 0)
            {
                throw new InvalidOperationException(
                    "Semantic snapshot contributor returned an empty canonical state.");
            }
            writer.Write(id.Length);
            writer.Write(id);
            writer.Write(state.Digest.ToArray());
        }

        private static void ValidateContributor(
            IReadOnlyStateHashContributor contributor)
        {
            if (contributor == null)
                throw new ArgumentNullException(nameof(contributor));
            if (string.IsNullOrWhiteSpace(contributor.ContributorId))
            {
                throw new ArgumentException(
                    "Semantic snapshot contributor id is required.",
                    nameof(contributor));
            }
            int length;
            try
            {
                length = CanonicalUtf8.GetByteCount(contributor.ContributorId);
            }
            catch (EncoderFallbackException exception)
            {
                throw new ArgumentException(
                    "Semantic snapshot contributor id is not UTF-8.",
                    nameof(contributor),
                    exception);
            }
            if (length == 0 || length > MaximumContributorIdBytes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(contributor),
                    "Semantic snapshot contributor id length is invalid.");
            }
        }
    }
}
