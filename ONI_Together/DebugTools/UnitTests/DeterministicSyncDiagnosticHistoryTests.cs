using System.Linq;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class DeterministicSyncDiagnosticHistoryTests
	{
		[UnitTest(
			name: "Debug sync opinion history is bounded and ordered",
			category: "Determinism")]
		internal static UnitTestResult SyncOpinionHistoryIsBoundedAndOrdered()
		{
			var journal = new DeterministicSyncDiagnosticJournal(128);
			journal.BeginEpoch();
			for (int tick = 1; tick <= 160; tick++)
			{
				journal.Record(
					tick,
					(ulong)tick,
					(ulong)(tick + 1),
					(ulong)(tick + 2),
					(ulong)(tick + 3),
					(ulong)(tick + 4),
					(ulong)(tick + 6),
					(ulong)(tick + 7),
					tick + 8,
					(ulong)(tick + 9),
					(ulong)(tick + 10));
			}

			var full = journal.Recent(512);
			var recent = journal.Recent(64);
			bool bounded = full.Count == 128
				               && full[0].Tick == 33
				               && full[127].Tick == 160
				               && full.All(item => item.Epoch == 1);
			bool ordered = recent.Count == 64
			               && recent[0].Tick == 97
			               && recent[63].Tick == 160
			               && recent.Select(item => item.Tick)
				               .SequenceEqual(Enumerable.Range(97, 64)
					               .Select(value => (long)value));
			return bounded && ordered
				? UnitTestResult.Pass(
					"Per-tick sync diagnostics retain the newest 128 ordered opinions")
				: UnitTestResult.Fail(
					$"Sync diagnostic history drifted: full={full.Count}, "
					+ $"recent={recent.Count}, first={full.FirstOrDefault().Tick}, "
					+ $"last={full.LastOrDefault().Tick}");
		}

		[UnitTest(
			name: "Debug sync diagnostics preserve prior epochs across reconnect reset",
			category: "Determinism")]
		internal static UnitTestResult SyncOpinionHistoryPreservesEpochs()
		{
			var journal = new DeterministicSyncDiagnosticJournal(4);
			journal.BeginEpoch();
			Record(journal, tick: 91);
			journal.BeginEpoch();
			Record(journal, tick: 1);
			var history = journal.Recent(4);
			bool preserved = history.Count == 2
			                 && history[0].Epoch == 1
			                 && history[0].Tick == 91
			                 && history[1].Epoch == 2
			                 && history[1].Tick == 1
			                 && journal.Last.Epoch == 2;
			return preserved
				? UnitTestResult.Pass(
					"Reconnect reset starts a new diagnostic epoch without deleting the first failure")
				: UnitTestResult.Fail(
					"Reconnect reset deleted or conflated prior sync diagnostics");
		}

		[UnitTest(
			name: "Debug Unity RNG trace covers game and firstpass callers",
			category: "Determinism")]
		internal static UnitTestResult UnityRandomTraceCoversFirstpass()
		{
			string[] assemblies = DeterministicUnityRandomTracePatch
				.TargetAssemblies()
				.Select(assembly => assembly.GetName().Name)
				.ToArray();
			bool covered = assemblies.Contains(typeof(Game).Assembly.GetName().Name)
			               && assemblies.Contains(typeof(Util).Assembly.GetName().Name);
			return covered
				? UnitTestResult.Pass(
					"Unity RNG trace covers Assembly-CSharp and Assembly-CSharp-firstpass")
				: UnitTestResult.Fail(
					$"Unity RNG trace assembly coverage drifted: "
					+ string.Join(",", assemblies));
		}

		[UnitTest(
			name: "Debug Unity RNG trace reset preserves prior failure history",
			category: "Determinism")]
		internal static UnitTestResult UnityRandomTracePreservesPriorEpoch()
		{
			var before = DeterministicUnityRandomTrace.Recent(64);
			long epoch = DeterministicUnityRandomTrace.CurrentEpoch;
			DeterministicUnityRandomTrace.Reset();
			var after = DeterministicUnityRandomTrace.Recent(64);
			bool preserved = before.SequenceEqual(after)
			                 && DeterministicUnityRandomTrace.CurrentEpoch > epoch;
			return preserved
				? UnitTestResult.Pass(
					"Unity RNG trace begins a new epoch without deleting pre-reconnect evidence")
				: UnitTestResult.Fail(
					"Unity RNG trace reset deleted prior failure evidence or reused its epoch");
		}

		private static void Record(
			DeterministicSyncDiagnosticJournal journal, long tick)
			=> journal.Record(
				tick,
				1,
				2,
				3,
				4,
				5,
				6,
				7,
				8,
				9,
				10);
	}
}
