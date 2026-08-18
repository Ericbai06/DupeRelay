using System;
using System.Security.Cryptography;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    /// <summary>
    /// One lobby's password, as the session that opened or joined it stated it.
    /// </summary>
    /// <remarks>
    /// A lobby always has a password and the empty string is one of its legal
    /// values. That is the whole design: there is no "no password" state, so
    /// there is no branch an open lobby takes and a protected one does not, and
    /// no place a caller can arrive at admission having skipped the comparison.
    ///
    /// It is a session input, not a player setting: it is stated once per
    /// <c>session host</c> / <c>session join</c> and travels on the activation
    /// request. Nothing persists it.
    /// </remarks>
    public sealed class LobbySessionPassword
    {
        /// <summary>
        /// A bound, so a hostile joiner cannot make the host hash megabytes.
        /// </summary>
        public const int MaximumLength = 128;

        /// <summary>The stated secret. Never null; may be empty.</summary>
        public string Secret { get; }

        /// <summary>
        /// Whether this lobby is password protected, which is only ever asked
        /// for display and for Steam lobby metadata -- never by admission,
        /// which compares proofs and has no use for the distinction.
        /// </summary>
        public bool IsRequired => Secret.Length != 0;

        public LobbySessionPassword(string secret)
        {
            if (secret == null)
                throw new ArgumentNullException(
                    nameof(secret),
                    "A lobby password is required; pass the empty string for an open lobby.");
            if (secret.Length > MaximumLength)
                throw new ArgumentException(
                    "A lobby password may not exceed "
                    + MaximumLength + " characters.",
                    nameof(secret));
            Secret = secret;
        }

        /// <summary>The open lobby: a real password whose value is empty.</summary>
        public static LobbySessionPassword Open => new LobbySessionPassword(string.Empty);

        public LobbyPasswordProof CreateProof(ImmutableDigest binding)
            => LobbyPasswordProof.Create(Secret, binding);

        public LobbyAccessPolicy CreatePolicy(ImmutableDigest binding)
            => new LobbyAccessPolicy(CreateProof(binding), IsRequired);
    }

    /// <summary>
    /// What a joiner offers and what a host expects, for one lobby's password.
    /// </summary>
    /// <remarks>
    /// The proof is HMAC-SHA256(key = SHA-256(secret), message = the host's
    /// frozen manifest digest). The empty password produces a proof exactly
    /// like any other, so the wire field is always present and always compared.
    ///
    /// It is deliberately not a challenge-response. The joiner speaks first in
    /// this handshake and there is no host nonce to bind to, so a party who can
    /// read a hello can replay it into the same session. This is lobby access
    /// control -- you cannot join without knowing the secret -- not a secure
    /// channel, and it should not be described as one.
    /// </remarks>
    public sealed class LobbyPasswordProof : IEquatable<LobbyPasswordProof>
    {
        public ImmutableDigest Digest { get; }

        private LobbyPasswordProof(ImmutableDigest digest)
            => Digest = digest ?? throw new ArgumentNullException(nameof(digest));

        /// <summary>Rebuilds a proof read off the wire.</summary>
        public static LobbyPasswordProof FromDigest(ImmutableDigest digest)
            => new LobbyPasswordProof(digest);

        public static LobbyPasswordProof Create(string secret, ImmutableDigest binding)
        {
            if (secret == null) throw new ArgumentNullException(nameof(secret));
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            byte[] key;
            using (SHA256 digest = SHA256.Create())
                key = digest.ComputeHash(Encoding.UTF8.GetBytes(secret));
            using var mac = new HMACSHA256(key);
            return new LobbyPasswordProof(
                new ImmutableDigest(mac.ComputeHash(binding.ToArray())));
        }

        /// <summary>Constant-time, because <see cref="ImmutableDigest"/> is.</summary>
        public bool Equals(LobbyPasswordProof other)
            => other != null && Digest.Equals(other.Digest);

        public override bool Equals(object obj) => Equals(obj as LobbyPasswordProof);

        public override int GetHashCode() => Digest.GetHashCode();
    }

    /// <summary>
    /// The host's half of the comparison, frozen for one canonical generation.
    /// </summary>
    public sealed class LobbyAccessPolicy
    {
        /// <summary>
        /// The single reason a password refusal ever carries, so the joiner's
        /// log and the host's log say the same words.
        /// </summary>
        public const string RefusalReason =
            "the lobby password does not match this host's lobby password.";

        public LobbyPasswordProof Expected { get; }

        /// <summary>Whether the host stated a non-empty password.</summary>
        public bool RequiresPassword { get; }

        internal LobbyAccessPolicy(
            LobbyPasswordProof expected,
            bool requiresPassword)
        {
            Expected = expected ?? throw new ArgumentNullException(nameof(expected));
            RequiresPassword = requiresPassword;
        }

        /// <summary>
        /// The only admission decision this type makes. A missing proof is a
        /// refusal, never an exemption.
        /// </summary>
        public bool Accepts(LobbyPasswordProof offered)
            => offered != null && Expected.Equals(offered);
    }
}
