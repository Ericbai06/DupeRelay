using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicRegistrationDescriptor
	{
		internal string Kind { get; }
		internal string StableKey { get; }
		internal string TargetBucketType { get; }
		internal string TargetBucketName { get; }
		internal int TargetFrame { get; }

		internal DeterministicRegistrationDescriptor(
			string kind,
			string stableKey,
			string targetBucketType,
			string targetBucketName,
			int targetFrame)
		{
			Kind = kind ?? string.Empty;
			StableKey = stableKey ?? string.Empty;
			TargetBucketType = targetBucketType ?? string.Empty;
			TargetBucketName = targetBucketName ?? string.Empty;
			TargetFrame = targetFrame;
		}

		internal bool IsValid
			=> (string.Equals(Kind, "state", StringComparison.Ordinal)
			    || string.Equals(Kind, "scheduler", StringComparison.Ordinal))
			   && StableKey.Length > 0
			   && TargetBucketType.Length > 0
			   && TargetFrame >= 0;
	}

	/// <summary>
	/// A fixed-size, order-independent commitment to the canonical active SIM
	/// registration manifest. The digest contains stable descriptors only; no
	/// runtime object identity or state participates.
	/// </summary>
	internal readonly struct DeterministicRegistrationCommitment :
		IEquatable<DeterministicRegistrationCommitment>
	{
		internal const byte CurrentSchemaVersion = 1;
		internal const int DigestLength = 32;
		internal const int MaxRegistrationCount = 262_144;

		private const string HashDomain =
			"ONI_Together.registration.commitment.v1";
		private static readonly UTF8Encoding StrictUtf8 =
			new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

		private readonly byte[] _digest;

		internal byte SchemaVersion { get; }
		internal int Count { get; }
		internal int StateCount { get; }
		internal int SchedulerCount { get; }

		private DeterministicRegistrationCommitment(
			byte schemaVersion,
			int count,
			int stateCount,
			int schedulerCount,
			byte[] digest)
		{
			SchemaVersion = schemaVersion;
			Count = count;
			StateCount = stateCount;
			SchedulerCount = schedulerCount;
			_digest = digest;
		}

		internal bool IsValid
			=> HasValidCounts(
				   SchemaVersion, Count, StateCount, SchedulerCount)
			   && _digest?.Length == DigestLength;

		internal string DigestHex
			=> _digest?.Length == DigestLength
				? ToLowerHex(_digest)
				: string.Empty;

		/// <summary>
		/// The first eight SHA-256 bytes interpreted as little-endian. This is a
		/// compact diagnostic/layout hash, not the authoritative commitment.
		/// </summary>
		internal ulong CompactHash
			=> _digest?.Length == DigestLength
				? (ulong)_digest[0]
				  | (ulong)_digest[1] << 8
				  | (ulong)_digest[2] << 16
				  | (ulong)_digest[3] << 24
				  | (ulong)_digest[4] << 32
				  | (ulong)_digest[5] << 40
				  | (ulong)_digest[6] << 48
				  | (ulong)_digest[7] << 56
				: 0UL;

		internal byte[] CopyDigest()
			=> _digest?.Length == DigestLength
				? (byte[])_digest.Clone()
				: Array.Empty<byte>();

		internal bool Matches(DeterministicRegistrationCommitment other)
			=> IsValid && other.IsValid && Equals(other);

		public bool Equals(DeterministicRegistrationCommitment other)
		{
			if (SchemaVersion != other.SchemaVersion
			    || Count != other.Count
			    || StateCount != other.StateCount
			    || SchedulerCount != other.SchedulerCount)
				return false;
			if (_digest == null || other._digest == null)
				return _digest == null && other._digest == null;
			if (_digest.Length != other._digest.Length)
				return false;
			int difference = 0;
			for (int index = 0; index < _digest.Length; index++)
				difference |= _digest[index] ^ other._digest[index];
			return difference == 0;
		}

		public override bool Equals(object value)
			=> value is DeterministicRegistrationCommitment other
			   && Equals(other);

		public override int GetHashCode()
		{
			if (!IsValid)
				return 0;
			unchecked
			{
				int hash = SchemaVersion;
				hash = hash * 397 ^ Count;
				hash = hash * 397 ^ StateCount;
				hash = hash * 397 ^ SchedulerCount;
				for (int index = 0; index < sizeof(int); index++)
					hash = hash * 397 ^ _digest[index];
				return hash;
			}
		}

		public static bool operator ==(
			DeterministicRegistrationCommitment left,
			DeterministicRegistrationCommitment right)
			=> left.Equals(right);

		public static bool operator !=(
			DeterministicRegistrationCommitment left,
			DeterministicRegistrationCommitment right)
			=> !left.Equals(right);

		internal static bool TryCreate(
			IEnumerable<DeterministicRegistrationDescriptor> descriptors,
			out DeterministicRegistrationCommitment commitment)
		{
			commitment = default;
			if (descriptors == null)
				return false;

			var ordered = new List<DeterministicRegistrationDescriptor>();
			try
			{
				foreach (DeterministicRegistrationDescriptor descriptor in
				         descriptors)
				{
					if (ordered.Count >= MaxRegistrationCount)
						return false;
					if (!descriptor.IsValid)
						return false;
					ordered.Add(descriptor);
				}
				ordered.Sort(CompareDescriptors);
			}
			catch
			{
				return false;
			}

			if (ordered.Count <= 0)
				return false;

			int stateCount = 0;
			foreach (DeterministicRegistrationDescriptor descriptor in ordered)
				if (string.Equals(
					    descriptor.Kind, "state", StringComparison.Ordinal))
					stateCount++;
			int schedulerCount = ordered.Count - stateCount;

			try
			{
				using IncrementalHash hash =
					IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
				AppendText(hash, HashDomain);
				AppendByte(hash, CurrentSchemaVersion);
				AppendInt32(hash, ordered.Count);
				AppendInt32(hash, stateCount);
				AppendInt32(hash, schedulerCount);
				for (int index = 0; index < ordered.Count; index++)
				{
					DeterministicRegistrationDescriptor descriptor =
						ordered[index];
					AppendInt32(hash, index);
					AppendText(hash, descriptor.Kind);
					AppendText(hash, descriptor.StableKey);
					AppendText(hash, descriptor.TargetBucketType);
					AppendText(hash, descriptor.TargetBucketName);
					AppendInt32(hash, descriptor.TargetFrame);
				}
				return TryCreate(
					CurrentSchemaVersion,
					ordered.Count,
					stateCount,
					schedulerCount,
					hash.GetHashAndReset(),
					out commitment);
			}
			catch (EncoderFallbackException)
			{
				return false;
			}
			catch (CryptographicException)
			{
				return false;
			}
		}

		internal static bool TryCreate(
			byte schemaVersion,
			int count,
			int stateCount,
			int schedulerCount,
			byte[] digest,
			out DeterministicRegistrationCommitment commitment)
		{
			commitment = default;
			if (!HasValidCounts(
				    schemaVersion, count, stateCount, schedulerCount)
			    || digest?.Length != DigestLength)
				return false;
			commitment = new DeterministicRegistrationCommitment(
				schemaVersion,
				count,
				stateCount,
				schedulerCount,
				(byte[])digest.Clone());
			return true;
		}

		internal string Describe()
			=> $"schema={SchemaVersion},count={Count},state={StateCount},"
			   + $"scheduler={SchedulerCount},sha256={DigestHex},"
			   + $"compact=0x{CompactHash:x16}";

		private static bool HasValidCounts(
			byte schemaVersion,
			int count,
			int stateCount,
			int schedulerCount)
			=> schemaVersion == CurrentSchemaVersion
			   && count > 0
			   && count <= MaxRegistrationCount
			   && stateCount >= 0
			   && schedulerCount >= 0
			   && stateCount <= count
			   && schedulerCount <= count
			   && stateCount + schedulerCount == count;

		private static int CompareDescriptors(
			DeterministicRegistrationDescriptor left,
			DeterministicRegistrationDescriptor right)
		{
			int comparison = string.CompareOrdinal(
				left.StableKey, right.StableKey);
			if (comparison != 0)
				return comparison;
			comparison = string.CompareOrdinal(left.Kind, right.Kind);
			if (comparison != 0)
				return comparison;
			comparison = string.CompareOrdinal(
				left.TargetBucketType, right.TargetBucketType);
			if (comparison != 0)
				return comparison;
			comparison = string.CompareOrdinal(
				left.TargetBucketName, right.TargetBucketName);
			return comparison != 0
				? comparison
				: left.TargetFrame.CompareTo(right.TargetFrame);
		}

		private static void AppendByte(IncrementalHash hash, byte value)
			=> hash.AppendData(new[] { value });

		private static void AppendInt32(IncrementalHash hash, int value)
		{
			var bytes = new byte[sizeof(int)]
			{
				unchecked((byte)value),
				unchecked((byte)(value >> 8)),
				unchecked((byte)(value >> 16)),
				unchecked((byte)(value >> 24)),
			};
			hash.AppendData(bytes);
		}

		private static void AppendText(IncrementalHash hash, string value)
		{
			byte[] bytes = StrictUtf8.GetBytes(value ?? string.Empty);
			AppendInt32(hash, bytes.Length);
			hash.AppendData(bytes);
		}

		private static string ToLowerHex(byte[] bytes)
		{
			var builder = new StringBuilder(bytes.Length * 2);
			foreach (byte value in bytes)
				builder.Append(value.ToString("x2"));
			return builder.ToString();
		}
	}
}
