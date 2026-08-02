#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using HarmonyLib;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class CanonicalLoadEvidenceTests
	{
		[UnitTest(
			name: "Deterministic save callbacks restore every staged field byte-for-byte",
			category: "Determinism")]
		public static UnitTestResult
			DeterministicSaveCallbacksRestoreEveryField()
		{
			var state =
				(DeterministicSaveState)FormatterServices
					.GetUninitializedObject(
						typeof(DeterministicSaveState));
			byte[] baseline = { 1, 3, 5, 7 };
			int[] tombstoneIds = { 11, 17 };
			ulong[] tombstoneRevisions = { 23, 29 };
			Set(state, "_baselinePayload", baseline.ToArray());
			Set(state, "_persistedNextNetId", 31);
			Set(state, "_persistedNextLifecycleRevision", 37UL);
			Set(state, "_persistedTombstoneNetIds", tombstoneIds.ToArray());
			Set(
				state,
				"_persistedTombstoneRevisions",
				tombstoneRevisions.ToArray());

			MethodInfo before = typeof(DeterministicSaveState).GetMethod(
				"SavePreSerializationState",
				BindingFlags.Instance | BindingFlags.NonPublic);
			MethodInfo after = typeof(DeterministicSaveState).GetMethod(
				"RestoreAfterCapture",
				BindingFlags.Instance | BindingFlags.NonPublic);
			MethodInfo serializing = typeof(DeterministicSaveState).GetMethod(
				"Capture",
				BindingFlags.Instance | BindingFlags.NonPublic);
			if (before == null
			    || after == null
			    || serializing?.GetCustomAttribute<OnSerializingAttribute>()
			    == null
			    || after.GetCustomAttribute<OnSerializedAttribute>() == null)
				return UnitTestResult.Fail(
					"Deterministic save serialization callbacks are missing");

			before.Invoke(state, null);
			Set(state, "_baselinePayload", new byte[] { 99 });
			Set(state, "_persistedNextNetId", 101);
			Set(state, "_persistedNextLifecycleRevision", 103UL);
			Set(state, "_persistedTombstoneNetIds", new[] { 107 });
			Set(state, "_persistedTombstoneRevisions", new[] { 109UL });
			after.Invoke(state, null);

			bool exact =
				Get<byte[]>(state, "_baselinePayload")
					.SequenceEqual(baseline)
				&& Get<int>(state, "_persistedNextNetId") == 31
				&& Get<ulong>(
					state,
					"_persistedNextLifecycleRevision") == 37
				&& Get<int[]>(state, "_persistedTombstoneNetIds")
					.SequenceEqual(tombstoneIds)
				&& Get<ulong[]>(
					state,
					"_persistedTombstoneRevisions")
					.SequenceEqual(tombstoneRevisions);
			return exact
				? UnitTestResult.Pass(
					"OnSerialized restores baseline, cursors, and tombstones byte-for-byte")
				: UnitTestResult.Fail(
					"Canonical OnSerializing state leaked into the live save component");
		}

		[UnitTest(
			name: "Loaded-save evidence distinguishes host artifact and cut-local peer bytes",
			category: "Networking")]
		public static UnitTestResult LoadedSaveEvidenceIsRoleSpecific()
		{
			string hostPath = Path.GetTempFileName();
			string localPath = Path.GetTempFileName();
			byte[] hostBytes = { 2, 4, 6, 8, 10 };
			byte[] localBytes = { 1, 4, 9, 16, 25 };
			try
			{
				File.WriteAllBytes(hostPath, hostBytes);
				File.WriteAllBytes(localPath, localBytes);
				byte[] hostSha = Sha(hostBytes);
				byte[] localSha = Sha(localBytes);
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline();
				if (!WorldDataSeal.TryComputeStableBaselineCommitment(
					    baseline,
					    out byte[] stable,
					    out string stableFailure))
					return UnitTestResult.Fail(stableFailure);
				WorldDataSeal hostSeal = Seal(hostSha, stable);

				WorldLoadLifecycleStatus joinLoading = Status(
					operation: 11,
					WorldLoadRole.ClientSnapshot,
					WorldLoadLifecyclePhase.Loading,
					snapshot: 41);
				bool joiner =
					CanonicalLoadEvidenceStore.TryStageExactFile(
						joinLoading,
						hostPath,
						null,
						out _)
					&& CanonicalLoadEvidenceStore.TryMarkNativeLoadCompleted(
						Status(
							11,
							WorldLoadRole.ClientSnapshot,
							WorldLoadLifecyclePhase.AwaitingWorldSpawn,
							41),
						out _)
					&& CanonicalLoadEvidenceStore.TryValidateForWorldSeal(
						Status(
							11,
							WorldLoadRole.ClientSnapshot,
							WorldLoadLifecyclePhase.Completed,
							41),
						hostSeal,
						out _)
					&& !CanonicalLoadEvidenceStore.TryValidateForWorldSeal(
						Status(
							11,
							WorldLoadRole.ClientSnapshot,
							WorldLoadLifecyclePhase.Completed,
							41),
						Seal(Sha(localBytes), stable),
						out _);

				CanonicalLoadEvidenceStore.Reset();
				WorldLoadLifecycleStatus peerLoading = Status(
					operation: 12,
					WorldLoadRole.ClientCanonicalReload,
					WorldLoadLifecyclePhase.Loading,
					snapshot: 41);
				bool peer =
					CanonicalLoadEvidenceStore.TryStageExactFile(
						peerLoading,
						localPath,
						localSha,
						out _)
					&& CanonicalLoadEvidenceStore.TryMarkNativeLoadCompleted(
						Status(
							12,
							WorldLoadRole.ClientCanonicalReload,
							WorldLoadLifecyclePhase.AwaitingWorldSpawn,
							41),
						out _)
					&& CanonicalLoadEvidenceStore.TryValidateForWorldSeal(
						Status(
							12,
							WorldLoadRole.ClientCanonicalReload,
							WorldLoadLifecyclePhase.AwaitingTailReplay,
							41),
						hostSeal,
						out _)
					&& CanonicalLoadEvidenceStore.TryRecordSemanticValidation(
						Status(
							12,
							WorldLoadRole.ClientCanonicalReload,
							WorldLoadLifecyclePhase.AwaitingTailReplay,
							41),
						stable,
						hostSeal.Grid,
						hostSeal.Lifecycle,
						out _)
					&& CanonicalLoadEvidenceStore.TryGetValidatedEvidence(
						Status(
							12,
							WorldLoadRole.ClientCanonicalReload,
							WorldLoadLifecyclePhase.AwaitingTailReplay,
							41),
						out byte[] observedLocal,
						out byte[] observedStable,
						out _)
					&& observedLocal.SequenceEqual(localSha)
					&& observedStable.SequenceEqual(stable)
					&& !observedLocal.SequenceEqual(hostSha);

				CanonicalLoadEvidenceStore.Reset();
				bool wrongLocalRejected =
					!CanonicalLoadEvidenceStore.TryStageExactFile(
						peerLoading,
						localPath,
						hostSha,
						out _);
				CanonicalLoadEvidenceStore.Reset();
				WorldLoadLifecycleStatus hostLoading = Status(
					13,
					WorldLoadRole.HostCanonicalReload,
					WorldLoadLifecyclePhase.Loading,
					41);
				var plan = new CanonicalJoinPointPlan(
					41, 10, 20, 21, 12, 700000);
				CanonicalJoinPointIdentity.TryCreate(
					plan,
					hostSha,
					stable,
					out CanonicalJoinPointIdentity hostIdentity);
				CanonicalJoinPointIdentity.TryCreate(
					plan,
					localSha,
					stable,
					out CanonicalJoinPointIdentity wrongIdentity);
				bool host =
					CanonicalLoadEvidenceStore.TryStageExactFile(
						hostLoading,
						hostPath,
						hostSha,
						out _)
					&& CanonicalLoadEvidenceStore.TryMarkNativeLoadCompleted(
						Status(
							13,
							WorldLoadRole.HostCanonicalReload,
							WorldLoadLifecyclePhase.AwaitingWorldSpawn,
							41),
						out _)
					&& CanonicalLoadEvidenceStore.TryValidateHostArtifact(
						Status(
							13,
							WorldLoadRole.HostCanonicalReload,
							WorldLoadLifecyclePhase.Continuing,
							41),
						hostIdentity,
						out _)
					&& !CanonicalLoadEvidenceStore.TryValidateHostArtifact(
						Status(
							13,
							WorldLoadRole.HostCanonicalReload,
							WorldLoadLifecyclePhase.Continuing,
							41),
						wrongIdentity,
						out _);
				return joiner && peer && wrongLocalRejected && host
					? UnitTestResult.Pass(
						"Host/new joiners bind host bytes; existing peers bind local bytes and independently recompute the host stable baseline")
					: UnitTestResult.Fail(
						$"Role-specific evidence drifted: joiner={joiner},"
						+ $"peer={peer},wrongLocal={wrongLocalRejected},"
						+ $"host={host}");
			}
			finally
			{
				CanonicalLoadEvidenceStore.Reset();
				File.Delete(hostPath);
				File.Delete(localPath);
			}
		}

		private static WorldLoadLifecycleStatus Status(
			long operation,
			WorldLoadRole role,
			WorldLoadLifecyclePhase phase,
			long snapshot)
			=> new(
				operation,
				role,
				phase,
				snapshot,
				generatedWorld: false,
				requiresTeardown: false,
				failureReason: null);

		private static WorldDataSeal Seal(
			byte[] saveSha,
			byte[] stable)
		{
			if (!SnapshotGridSeal.TryCreate(
				    SnapshotGridSeal.CurrentSchemaVersion,
				    2,
				    2,
				    4,
				    4,
				    Digest(3),
				    out SnapshotGridSeal grid)
			    || !NetworkIdentityRegistry.LifecycleSeal.TryCreate(
				    NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
				    1,
				    1,
				    0,
				    7,
				    Digest(4),
				    out NetworkIdentityRegistry.LifecycleSeal lifecycle)
			    || !DeterministicRegistrationCommitment.TryCreate(
				    new[]
				    {
					    new DeterministicRegistrationDescriptor(
						    "state",
						    "canonical.evidence.test",
						    "bucket",
						    "sim",
						    0),
				    },
				    out DeterministicRegistrationCommitment registration)
			    || !WorldDataSeal.TryCreate(
				    saveSha,
				    stable,
				    grid,
				    lifecycle,
				    registration,
				    out WorldDataSeal seal))
				throw new InvalidOperationException(
					"Could not create synthetic WorldData seal");
			return seal;
		}

		private static byte[] Sha(byte[] bytes)
		{
			using SHA256 sha = SHA256.Create();
			return sha.ComputeHash(bytes);
		}

		private static byte[] Digest(byte marker)
		{
			var digest = new byte[SnapshotGridSeal.DigestLength];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = unchecked((byte)(marker + index));
			return digest;
		}

		private static void Set(
			object target,
			string fieldName,
			object value)
			=> AccessTools.Field(target.GetType(), fieldName)
				.SetValue(target, value);

		private static T Get<T>(object target, string fieldName)
			=> (T)AccessTools.Field(target.GetType(), fieldName)
				.GetValue(target);
	}
}
#endif
