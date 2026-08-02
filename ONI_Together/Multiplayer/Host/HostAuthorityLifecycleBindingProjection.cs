using System;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Host
{
    public interface IHostAuthorityLifecycleBindingProjection
    {
        HostAuthorityLifecycleBinding Require(
            CanonicalEpochGeneration canonicalGeneration);
    }

    public sealed class HostAuthorityLifecycleBindingSlot
        : IHostAuthorityLifecycleBindingProjection
    {
        private readonly object _gate = new object();
        private HostAuthorityLifecycleBinding _binding;

        public HostAuthorityLifecycleBinding BindFreshGenesis(
            HostAuthoritySeed seed,
            HostBootstrapWorldLoadCompletion completion)
        {
            ValidateFreshGenesis(seed, completion);
            lock (_gate)
            {
                if (_binding != null)
                    throw new InvalidOperationException(
                        "Host lifecycle binding is already active.");
                _binding = DeriveBinding(seed, completion);
                return _binding;
            }
        }

        public void CommitFreshGenesis(
            HostAuthorityLifecycleBinding binding,
            HostBootstrapWorldLoadCompletion completion)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (completion == null) throw new ArgumentNullException(nameof(completion));
            lock (_gate)
            {
                if (_binding == null || !_binding.Equals(binding))
                {
                    throw new InvalidOperationException(
                        "Only the pending fresh-genesis lifecycle binding may commit.");
                }
                completion.ConsumeForFreshGenesis();
            }
        }

        public HostAuthorityLifecycleBinding Require(
            CanonicalEpochGeneration canonicalGeneration)
        {
            lock (_gate)
            {
                if (_binding == null)
                    throw new InvalidOperationException(
                        "Authenticated host lifecycle binding is unavailable.");
                if (_binding.CanonicalGeneration != canonicalGeneration)
                {
                    throw new InvalidOperationException(
                        "Authenticated host lifecycle binding belongs to another generation.");
                }
                return _binding;
            }
        }

        public void ClearAfterTerminalGeneration(
            HostAuthorityLifecycleBinding binding)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            lock (_gate)
            {
                if (_binding == null || !_binding.Equals(binding))
                {
                    throw new InvalidOperationException(
                        "Only the active authenticated binding may be cleared.");
                }
                _binding = null;
            }
        }

        private static void ValidateFreshGenesis(
            HostAuthoritySeed seed,
            HostBootstrapWorldLoadCompletion completion)
        {
            if (seed == null) throw new ArgumentNullException(nameof(seed));
            if (completion == null) throw new ArgumentNullException(nameof(completion));
            CommandPrefixAnchor anchor = seed.Snapshot.Manifest.PrefixAnchor;
            if (completion.Capability.Role != WorldLoadLifecycleRole.HostBootstrap
                || anchor.CanonicalGeneration != seed.Position.CanonicalGeneration
                || seed.JournalPrefix.CanonicalGeneration
                    != seed.Position.CanonicalGeneration
                || !seed.CausallyCovers(
                    seed.Position.HostAppliedReceipt.RequiredJournalCommitment)
                || seed.JournalPrefix.FrameOrdinal < anchor.MarkerOrdinal
                || seed.JournalPrefix.LastPublishedCommandSequence < anchor.CutSequence)
                throw new ArgumentException(
                    "Fresh genesis seed does not retain exact world-ready snapshot lineage.",
                    nameof(seed));
        }

        private static HostAuthorityLifecycleBinding DeriveBinding(
            HostAuthoritySeed seed,
            HostBootstrapWorldLoadCompletion completion)
        {
            string id = string.Concat(
                "p13-host-genesis::",
                seed.Position.CanonicalGeneration.Value.ToString(CultureInfo.InvariantCulture),
                "::", seed.Snapshot.Manifest.SnapshotId,
                "::", seed.JournalPrefix.PrefixDigest.ToHex(),
                "::", completion.OperationGeneration.Value.ToString(
                    CultureInfo.InvariantCulture));
            return new HostAuthorityLifecycleBinding(
                seed.Position.CanonicalGeneration,
                id);
        }
    }
}
