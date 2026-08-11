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

        /// <summary>
        /// Names the contributors whose seal differs. The seal payload is a
        /// concatenation of per-contributor digests, so a byte comparison of
        /// the whole thing says only that something moved -- and which
        /// contributor moved is the entire question when a joiner's restore
        /// fails to reproduce them.
        /// </summary>
        public static string DescribeSealDifference(
            ImmutablePayload expected, ImmutablePayload observed)
        {
            if (expected == null || observed == null)
                return "one of the seal payloads is absent.";
            if (!TryDecodeSeals(expected, out var left, out string leftFailure))
                return "the expected seals did not decode: " + leftFailure;
            if (!TryDecodeSeals(observed, out var right, out string rightFailure))
                return "the observed seals did not decode: " + rightFailure;
            var differences = new List<string>();
            foreach (KeyValuePair<string, string> entry in left)
            {
                if (!right.TryGetValue(entry.Key, out string theirs))
                    differences.Add(entry.Key + " is missing after the restore");
                else if (!string.Equals(entry.Value, theirs, StringComparison.Ordinal))
                    differences.Add(
                        entry.Key + " expected " + entry.Value
                        + " but observed " + theirs);
            }
            foreach (KeyValuePair<string, string> entry in right)
            {
                if (!left.ContainsKey(entry.Key))
                    differences.Add(entry.Key + " appeared after the restore");
            }
            return differences.Count == 0
                ? "every contributor seal matches; the payload framing differs."
                : string.Join("; ", differences) + ".";
        }

        /// <summary>
        /// The world grid. Loading the save restores it; the deterministic
        /// restore never writes it, and its digest is already covered by the
        /// snapshot's NativeSaveDigest. It is also the one seal that moves on
        /// its own -- a joiner waits several frames for the bucket graph to
        /// finish registering before restoring, and the grid can change in
        /// those frames, which made the check pass on one run and fail on the
        /// next with no code change between them.
        /// </summary>
        public const string WorldGridContributorId = "native.world-grid/v1";

        /// <summary>
        /// Compares seals contributor by contributor, ignoring the ones the
        /// restore does not itself produce.
        /// </summary>
        public static bool SealsMatchOnRestoredContributors(
            ImmutablePayload expected, ImmutablePayload observed)
        {
            if (expected == null || observed == null) return false;
            if (!TryDecodeSeals(expected, out var left, out _)
                || !TryDecodeSeals(observed, out var right, out _))
                return expected.Equals(observed);
            if (left.Count != right.Count) return false;
            foreach (KeyValuePair<string, string> entry in left)
            {
                if (string.Equals(entry.Key, WorldGridContributorId,
                        StringComparison.Ordinal))
                {
                    if (!right.ContainsKey(entry.Key)) return false;
                    continue;
                }
                if (!right.TryGetValue(entry.Key, out string theirs)
                    || !string.Equals(entry.Value, theirs, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private static bool TryDecodeSeals(
            ImmutablePayload payload,
            out Dictionary<string, string> seals,
            out string failure)
        {
            seals = new Dictionary<string, string>(StringComparer.Ordinal);
            failure = null;
            try
            {
                using var stream = new MemoryStream(payload.ToArray());
                using var reader = new BinaryReader(stream, CanonicalUtf8, true);
                reader.ReadInt32();
                int count = reader.ReadInt32();
                for (int index = 0; index < count; index++)
                {
                    int idLength = reader.ReadInt32();
                    string id = CanonicalUtf8.GetString(reader.ReadBytes(idLength));
                    byte[] digest = reader.ReadBytes(DigestBytes);
                    seals[id] = BitConverter.ToString(digest).Replace("-", string.Empty);
                }
                return true;
            }
            catch (Exception error)
            {
                failure = error.Message;
                return false;
            }
        }

        // SHA-256, matching ImmutablePayload.Digest.
        private const int DigestBytes = 32;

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
