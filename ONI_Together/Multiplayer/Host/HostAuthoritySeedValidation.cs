using System;
using ONI_Together.Multiplayer.Common.Persistence;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        private static void ValidateSeedConfiguration(
            HostAuthorityConfiguration configuration,
            HostAuthoritySeed seed)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            if (seed == null)
                throw new ArgumentNullException(nameof(seed));
            CanonicalSnapshotManifest manifest = seed.Snapshot.Manifest;
            if (manifest.ProtocolVersion != configuration.ProtocolVersion
                || manifest.PrefixAnchor.CanonicalGeneration
                    != seed.Position.CanonicalGeneration
                || seed.JournalPrefix.CanonicalGeneration
                    != seed.Position.CanonicalGeneration
                || !string.Equals(
                    manifest.GameBuildId,
                    configuration.GameBuildId,
                    StringComparison.Ordinal)
                || !manifest.ProposalRegistryFingerprint.Equals(
                    configuration.Proposals.Fingerprint)
                || !manifest.RegistryFingerprint.Equals(
                    configuration.Registry.Fingerprint)
                || seed.Scheduler.Versions.SchedulerVersion
                    != configuration.Codecs.Versions.SchedulerVersion
                || seed.Scheduler.Versions.RandomAlgorithmVersion
                    != configuration.Codecs.Versions.RandomAlgorithmVersion)
                throw new ArgumentException(
                    "Host authority configuration does not match the canonical snapshot.",
                    nameof(seed));
        }

        private static long LastScheduledTick(HostAuthoritySeed seed)
        {
            if (seed == null) throw new ArgumentNullException(nameof(seed));
            seed.Scheduler.ValidateAgainst(seed.Position, seed.JournalPrefix);
            return seed.Scheduler.LastScheduledTick;
        }
    }
}
