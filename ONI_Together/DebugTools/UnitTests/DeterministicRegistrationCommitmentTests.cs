using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicRegistrationCommitmentTests
	{
		[UnitTest(
			name: "Registration commitment is canonical and preserves duplicates",
			category: "Determinism")]
		public static UnitTestResult CommitmentIsCanonicalAndPreservesDuplicates()
		{
			DeterministicRegistrationDescriptor state = State(
				"state|00000001|.|Machine|0000|domain|000001",
				"StateBucket",
				1);
			DeterministicRegistrationDescriptor scheduler = Scheduler(
				"scheduler|00000001|.|Component|0000|Updater SIM_1000ms",
				"SchedulerBucket",
				3);
			var ordered = new[] { state, scheduler, state };
			var reversed = ordered.Reverse().ToArray();
			var withoutDuplicate = new[] { state, scheduler };
			DeterministicRegistrationCommitment first = default;
			DeterministicRegistrationCommitment second = default;
			DeterministicRegistrationCommitment deduplicated = default;

			bool created =
				DeterministicRegistrationCommitment.TryCreate(
					ordered, out first)
				&& DeterministicRegistrationCommitment.TryCreate(
					reversed, out second)
				&& DeterministicRegistrationCommitment.TryCreate(
					withoutDuplicate,
					out deduplicated);
			bool canonical = created
			                 && first == second
			                 && first.DigestHex.Length
			                 == DeterministicRegistrationCommitment.DigestLength * 2
			                 && first.DigestHex
			                 == "c83d4a95182ab467a1ca920684a10d097cf8eedd404f811b99c5d5ca424d4c9e"
			                 && first.CompactHash == 0x67b42a18954a3dc8UL;
			bool duplicatePreserved = created
			                          && first.Count == 3
			                          && first.StateCount == 2
			                          && first.SchedulerCount == 1
			                          && deduplicated.Count == 2
			                          && first != deduplicated;

			return canonical && duplicatePreserved
				? UnitTestResult.Pass(
					"Manifest order is canonical, the fixed SHA-256 vector matches, and repeated registrations remain committed")
				: UnitTestResult.Fail(
					$"Commitment canonicalization drifted: created={created}, "
					+ $"canonical={canonical},duplicate={duplicatePreserved}");
		}

		[UnitTest(
			name: "Registration commitment binds every descriptor field",
			category: "Determinism")]
		public static UnitTestResult CommitmentBindsEveryDescriptorField()
		{
			var original = new[]
			{
				State("state|00000002|0000|Machine|0000|domain|000004",
					"StateBucket", 2),
				Scheduler(
					"scheduler|00000002|0000|Component|0000|Updater SIM_200ms",
					"SchedulerBucket", 4),
			};
			if (!TryCommit(original, out DeterministicRegistrationCommitment expected))
				return UnitTestResult.Fail("Could not create the reference commitment");

			var variants = new[]
			{
				new[]
				{
					State("state|00000003|0000|Machine|0000|domain|000004",
						"StateBucket", 2),
					original[1],
				},
				new[]
				{
					new DeterministicRegistrationDescriptor(
						"state",
						original[0].StableKey,
						"Different.StateBucket",
						original[0].TargetBucketName,
						original[0].TargetFrame),
					original[1],
				},
				new[]
				{
					State(original[0].StableKey, "RenamedBucket", 2),
					original[1],
				},
				new[]
				{
					State(original[0].StableKey, "StateBucket", 3),
					original[1],
				},
				new[]
				{
					Scheduler(
						original[0].StableKey,
						original[0].TargetBucketName,
						original[0].TargetFrame),
					original[1],
				},
			};
			bool allDiffer = variants.All(variant =>
				TryCommit(variant, out DeterministicRegistrationCommitment actual)
				&& actual != expected);

			return allDiffer
				? UnitTestResult.Pass(
					"Kind, stable identity, bucket type/name, and frame all affect SHA-256")
				: UnitTestResult.Fail(
					"A descriptor mutation did not change the registration commitment");
		}

		[UnitTest(
			name: "Registration commitment validates fixed wire shape and bounds",
			category: "Determinism")]
		public static UnitTestResult CommitmentValidatesWireShapeAndBounds()
		{
			byte[] digest =
				Enumerable.Range(0, DeterministicRegistrationCommitment.DigestLength)
					.Select(value => (byte)value)
					.ToArray();
			bool valid = DeterministicRegistrationCommitment.TryCreate(
				DeterministicRegistrationCommitment.CurrentSchemaVersion,
				2,
				1,
				1,
				digest,
				out DeterministicRegistrationCommitment commitment);
			digest[0] ^= 0xff;
			bool defensiveCopy =
				valid && commitment.CopyDigest()[0] == 0
				&& commitment.DigestHex.Length == 64;
			byte[] exported = commitment.CopyDigest();
			exported[1] ^= 0xff;
			defensiveCopy &= commitment.CopyDigest()[1] == 1;

			bool rejectsShape =
				!TryWire(0, 2, 1, 1, commitment.CopyDigest())
				&& !TryWire(2, 2, 1, 1, commitment.CopyDigest())
				&& !TryWire(1, 0, 0, 0, commitment.CopyDigest())
				&& !TryWire(
					1,
					DeterministicRegistrationCommitment.MaxRegistrationCount + 1,
					1,
					DeterministicRegistrationCommitment.MaxRegistrationCount,
					commitment.CopyDigest())
				&& !TryWire(1, 2, -1, 3, commitment.CopyDigest())
				&& !TryWire(1, 2, 2, 1, commitment.CopyDigest())
				&& !TryWire(1, 2, 1, 1, new byte[31])
				&& !TryWire(1, 2, 1, 1, new byte[33])
				&& !TryWire(1, 2, 1, 1, null);

			return valid && defensiveCopy && rejectsShape
				? UnitTestResult.Pass(
					"Schema 1 uses an immutable fixed 32-byte digest and bounded exact counts")
				: UnitTestResult.Fail(
					$"Commitment wire admission drifted: valid={valid},"
					+ $"copy={defensiveCopy},shape={rejectsShape}");
		}

		[UnitTest(
			name: "Registration commitment rejects invalid descriptors and oversize manifests",
			category: "Determinism")]
		public static UnitTestResult CommitmentRejectsInvalidDescriptorsAndOversize()
		{
			bool rejectsInvalid =
				!TryCommit(
					new[]
					{
						new DeterministicRegistrationDescriptor(
							"render", "key", "Bucket", "name", 0),
					},
					out _)
				&& !TryCommit(
					new[]
					{
						new DeterministicRegistrationDescriptor(
							"state", string.Empty, "Bucket", "name", 0),
					},
					out _)
				&& !TryCommit(
					new[]
					{
						new DeterministicRegistrationDescriptor(
							"state", "key", string.Empty, "name", 0),
					},
					out _)
				&& !TryCommit(
					new[]
					{
						new DeterministicRegistrationDescriptor(
							"state", "key", "Bucket", "name", -1),
					},
					out _)
				&& !TryCommit(null, out _);
			var oversize = Enumerable.Repeat(
				State("same", "Bucket", 0),
				DeterministicRegistrationCommitment.MaxRegistrationCount + 1);
			bool rejectsOversize = !TryCommit(oversize, out _);

			return rejectsInvalid && rejectsOversize
				? UnitTestResult.Pass(
					"Malformed descriptors and manifests above 262144 entries fail closed")
				: UnitTestResult.Fail(
					$"Descriptor bounds drifted: invalid={rejectsInvalid},"
					+ $"oversize={rejectsOversize}");
		}

		[UnitTest(
			name: "Registration commitment uses unambiguous length-prefixed fields",
			category: "Determinism")]
		public static UnitTestResult CommitmentUsesUnambiguousLengthPrefixes()
		{
			var left = new[]
			{
				new DeterministicRegistrationDescriptor(
					"state", "ab", "c", "d", 0),
			};
			var right = new[]
			{
				new DeterministicRegistrationDescriptor(
					"state", "a", "bc", "d", 0),
			};
			var unicode = new[]
			{
				new DeterministicRegistrationDescriptor(
					"state", "a\0β", "c", "d", 0),
			};
			var malformedUnicode = new[]
			{
					new DeterministicRegistrationDescriptor(
						"state", "\ud800", "c", "d", 0),
				};
			DeterministicRegistrationCommitment first = default;
			DeterministicRegistrationCommitment second = default;
			DeterministicRegistrationCommitment third = default;
			bool created =
				TryCommit(left, out first)
				&& TryCommit(right, out second)
				&& TryCommit(unicode, out third);

			return created && first != second && first != third
			       && !TryCommit(malformedUnicode, out _)
				? UnitTestResult.Pass(
					"Length-prefixed strict UTF-8 separates adjacent and embedded-null fields")
				: UnitTestResult.Fail(
					"Canonical descriptor encoding is ambiguous or accepts malformed UTF-16");
		}

		private static DeterministicRegistrationDescriptor State(
			string stableKey,
			string bucketName,
			int targetFrame)
			=> new(
				"state",
				stableKey,
				"Game.StateMachineUpdater+StateMachineBucket",
				bucketName,
				targetFrame);

		private static DeterministicRegistrationDescriptor Scheduler(
			string stableKey,
			string bucketName,
			int targetFrame)
			=> new(
				"scheduler",
				stableKey,
				"Game.StateMachineUpdater+SimAndRenderBucket",
				bucketName,
				targetFrame);

		private static bool TryCommit(
			IEnumerable<DeterministicRegistrationDescriptor> descriptors,
			out DeterministicRegistrationCommitment commitment)
			=> DeterministicRegistrationCommitment.TryCreate(
				descriptors, out commitment);

		private static bool TryWire(
			byte schemaVersion,
			int count,
			int stateCount,
			int schedulerCount,
			byte[] digest)
			=> DeterministicRegistrationCommitment.TryCreate(
				schemaVersion,
				count,
				stateCount,
				schedulerCount,
				digest,
				out _);
	}
}
