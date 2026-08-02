using System;
using ONI_Together.Networking;

namespace ONI_Together.DebugTools.UnitTests;

public static class ReconnectProofLedgerTests
{
	[UnitTest(name: "Completed Ready proof is idempotent until exact ack", category: "Sync")]
	public static UnitTestResult CompletedProofIsIdempotentUntilAck()
	{
		var ledger = new CompletedReadyProofLedger();
		var now = new System.DateTime(2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc);
		if (!ledger.Record(10, 77, 5, now)
		    || !ledger.Record(10, 77, 5, now.AddMinutes(10))
		    || ledger.Count != 1
		    || ledger.Record(11, 77, 5, now)
		    || ledger.Record(10, 77, 6, now))
			return UnitTestResult.Fail("Completed proof was not idempotent and exact");
		if (ledger.Prune(now.AddSeconds(301), TimeSpan.FromSeconds(300)) != 1)
			return UnitTestResult.Fail("Duplicate proof recording renewed its original lease");
		ledger.Record(10, 77, 5, now);
		if (ledger.Acknowledge(11, 77, 5)
		    || ledger.Acknowledge(10, 77, 6)
		    || !ledger.Acknowledge(10, 77, 5)
		    || ledger.Count != 0)
			return UnitTestResult.Fail("Stale or forged Ready acknowledgement changed the ledger");

		return UnitTestResult.Pass("Completed Ready is replayable until the exact client acknowledgement");
	}

	[UnitTest(name: "Completed LAN proof authenticates fallback until lease expiry", category: "Sync")]
	public static UnitTestResult CompletedProofLeaseAndIdentityPolicy()
	{
		var ledger = new CompletedReadyProofLedger();
		var now = new System.DateTime(2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc);
		ledger.Record(10, 88, 6, now);
		if (!ledger.AuthorizesReconnect(20, 88, requireSameClient: false)
		    || ledger.AuthorizesReconnect(20, 88, requireSameClient: true)
		    || !ledger.AuthorizesReconnect(10, 88, requireSameClient: true))
			return UnitTestResult.Fail("Completed proof confused LAN bearer and Steam identity policy");
		if (ledger.Prune(now.AddSeconds(299), TimeSpan.FromSeconds(300)) != 0
		    || ledger.Prune(now.AddSeconds(301), TimeSpan.FromSeconds(300)) != 1
		    || ledger.Count != 0)
			return UnitTestResult.Fail("Completed proof did not obey the bounded recovery lease");

		return UnitTestResult.Pass("Completed proof authorizes bounded LAN recovery without weakening Steam identity");
	}

	[UnitTest(name: "Completed Ready proof binds connection generation through finalization", category: "Sync")]
	public static UnitTestResult CompletedProofBindsConnectionGeneration()
	{
		var ledger = new CompletedReadyProofLedger();
		var now = new System.DateTime(
			2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc);
		if (!ledger.Record(10, 99, 7, 3, now)
		    || ledger.IsExact(10, 99, 7, 2)
		    || ledger.Finalize(10, 99, 7, 2)
		    || ledger.IsFinalized(10, 99, 7, 3)
		    || !ledger.Finalize(10, 99, 7, 3)
		    || !ledger.Finalize(10, 99, 7, 3)
		    || !ledger.IsFinalized(10, 99, 7, 3)
		    || ledger.Acknowledge(10, 99, 7, 2)
		    || ledger.Count != 1
		    || !ledger.Acknowledge(10, 99, 7, 3)
		    || ledger.Count != 0)
		{
			return UnitTestResult.Fail(
				"Ready proof crossed a connection generation or finalization was not idempotent");
		}

		return UnitTestResult.Pass(
			"Ready proof finalization and removal require one exact connection generation");
	}

	[UnitTest(name: "Completed Ready proof pruning preserves finalized identity", category: "Sync")]
	public static UnitTestResult CompletedProofPruneReturnsExactState()
	{
		var ledger = new CompletedReadyProofLedger();
		var now = new System.DateTime(
			2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc);
		if (!ledger.Record(10, 101, 8, 4, now)
		    || !ledger.Record(11, 102, 9, 5, now.AddSeconds(200))
		    || !ledger.Finalize(10, 101, 8, 4))
			return UnitTestResult.Fail("Could not arrange distinct Ready proof leases");

		System.Collections.Generic.IReadOnlyList<CompletedReadyProof> removed =
			ledger.PruneExpired(
				now.AddSeconds(301), TimeSpan.FromSeconds(300));
		if (removed.Count != 1
		    || removed[0].ClientId != 10
		    || removed[0].ReconnectToken != 101
		    || removed[0].SnapshotGeneration != 8
		    || removed[0].ConnectionGeneration != 4
		    || !removed[0].Finalized
		    || ledger.Count != 1
		    || !ledger.IsExact(11, 102, 9, 5))
		{
			return UnitTestResult.Fail(
				"Lease pruning lost proof identity, finalization, or retained a stale entry");
		}

		return UnitTestResult.Pass(
			"Lease pruning reports the exact removed proof and preserves younger generations");
	}

	[UnitTest(
		name: "Reconnect authorization exposes and consumes one exact proof tuple",
		category: "Sync")]
	public static UnitTestResult
		ReconnectAuthorizationPreservesExactTupleForRotation()
	{
		var ledger = new CompletedReadyProofLedger();
		var now = new System.DateTime(
			2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc);
		bool pendingAuthorized =
			ledger.Record(10, 110, 9, 6, now)
			&& ledger.TryGetAuthorizedReconnectProof(
				20,
				110,
				requireSameClient: false,
				out CompletedReadyProof pending)
			&& pending.ClientId == 10
			&& pending.ReconnectToken == 110
			&& pending.SnapshotGeneration == 9
			&& pending.ConnectionGeneration == 6
			&& !pending.Finalized
			&& !ledger.TryGetAuthorizedReconnectProof(
				20,
				110,
				requireSameClient: true,
				out _)
			&& ledger.Count == 1;
		bool finalizedAuthorized =
			ledger.Finalize(10, 110, 9, 6)
			&& ledger.TryGetAuthorizedReconnectProof(
				10,
				110,
				requireSameClient: true,
				out CompletedReadyProof finalized)
			&& finalized.Finalized;
		bool exactConsumptionAndReuse =
			!ledger.Acknowledge(10, 110, 9, 7)
			&& ledger.Count == 1
			&& ledger.Acknowledge(10, 110, 9, 6)
			&& ledger.Count == 0
			&& ledger.Record(20, 110, 10, 7, now.AddSeconds(1))
			&& ledger.IsExact(20, 110, 10, 7);

		return pendingAuthorized
		       && finalizedAuthorized
		       && exactConsumptionAndReuse
			? UnitTestResult.Pass(
				"LAN and Steam policy share one exact tuple; rotation permits the token only after exact consumption")
			: UnitTestResult.Fail(
				$"Reconnect proof rotation drifted: pending="
				+ $"{pendingAuthorized},finalized={finalizedAuthorized},"
				+ $"reuse={exactConsumptionAndReuse}");
	}
}
