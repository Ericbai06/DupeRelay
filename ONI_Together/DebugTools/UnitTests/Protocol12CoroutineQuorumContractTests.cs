using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.States;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12CoroutineQuorumContractTests
	{
		[UnitTest(
			name: "Protocol 12 hashes immutable initial coroutine payloads",
			category: "Determinism")]
		public static UnitTestResult InitialCoroutinePayloadAffectsHash()
		{
			// Given
			ulong first = HashForPayload(11);
			ulong second = HashForPayload(12);

			// When
			bool differs = first != second;

			// Then
			return differs
				? UnitTestResult.Pass("Different initial coroutine payloads have different hashes")
				: UnitTestResult.Fail("Initial coroutine payload was omitted from the hash");
		}

		[UnitTest(
			name: "Protocol 12 snapshots only Ready and protocol-verified coroutine peers",
			category: "Determinism")]
		public static UnitTestResult CoroutineQuorumSnapshotsReadyVerifiedPeers()
		{
			// Given
			ulong originalHostId = MultiplayerSession.HostUserID;
			bool originalHost = MultiplayerSession.IsTransportHost;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			DeterministicGameplayCoroutineScheduler.Reset();

			// When
			bool exactSnapshot;
			bool stalePeersSkipped;
			try
			{
				MultiplayerSession.SetTransportHost(false);
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerPlayer admitted = Player(
					2, true, ClientReadyState.Ready, out _);
				MultiplayerPlayer unverified = Player(
					3, false, ClientReadyState.Ready, out _);
				MultiplayerPlayer loading = Player(
					4, true, ClientReadyState.Loading, out _);
				MultiplayerPlayer disconnected = Player(
					5, true, ClientReadyState.Ready, out object disconnectedConnection);
				MultiplayerSession.ConnectedPlayers.Add(2, admitted);
				MultiplayerSession.ConnectedPlayers.Add(3, unverified);
				MultiplayerSession.ConnectedPlayers.Add(4, loading);
				MultiplayerSession.ConnectedPlayers.Add(5, disconnected);
				DeterministicGameplayCoroutineScheduler.Start(OneTick());
				object task = CurrentTask();
				Dictionary<ulong, long> required = RequiredPeers(task);
				long admittedGeneration = admitted.ConnectionGeneration;
				long disconnectedGeneration = disconnected.ConnectionGeneration;
				exactSnapshot = required.Count == 3
				                && required[1] == 0
				                && required[2] == admittedGeneration
				                && required[5] == disconnectedGeneration;
				admitted.BeginConnection(new object());
				disconnected.EndConnection(
					disconnectedConnection, disconnectedGeneration);
				ReadyPeers(task).Add(1);
				stalePeersSkipped = AllReadyPeersReported(task);
			}
			finally
			{
				DeterministicGameplayCoroutineScheduler.Reset();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalHost);
			}

			// Then
			return exactSnapshot && stalePeersSkipped
				? UnitTestResult.Pass("Coroutine quorum snapshots Ready peers and skips stale generations")
				: UnitTestResult.Fail(
					$"Coroutine quorum drifted: snapshot={exactSnapshot}, " +
					$"staleSkipped={stalePeersSkipped}");
		}

		private static MultiplayerPlayer Player(
			ulong id, bool verified, ClientReadyState ready, out object connection)
		{
			var player = new MultiplayerPlayer(id);
			connection = new object();
			player.BeginConnection(connection);
			player.ProtocolVerified = verified;
			player.readyState = ready;
			return player;
		}

		private static object CurrentTask()
		{
			var tasks = (IList)AccessTools.Field(
				typeof(DeterministicGameplayCoroutineScheduler), "Tasks")
				.GetValue(null);
			return tasks[0];
		}

		private static Dictionary<ulong, long> RequiredPeers(object task)
			=> (Dictionary<ulong, long>)task.GetType()
				.GetField("RequiredPeers", BindingFlags.Instance | BindingFlags.NonPublic)
				.GetValue(task);

		private static HashSet<ulong> ReadyPeers(object task)
			=> (HashSet<ulong>)task.GetType()
				.GetField("ReadyPeers", BindingFlags.Instance | BindingFlags.NonPublic)
				.GetValue(task);

		private static bool AllReadyPeersReported(object task)
			=> (bool)AccessTools.Method(
					typeof(DeterministicGameplayCoroutineScheduler),
					"AllReadyPeersReported")
				.Invoke(null, new[] { task });

		private static IEnumerator OneTick()
		{
			yield return null;
		}

		private static ulong HashForPayload(int payload)
		{
			DeterministicGameplayCoroutineScheduler.Reset();
			DeterministicGameplayCoroutineScheduler.Start(
				PayloadRoutine(payload, new List<int> { 3, 5, 8 }));
			ulong hash = DeterministicGameplayCoroutineScheduler.StateHash();
			DeterministicGameplayCoroutineScheduler.Reset();
			return hash;
		}

		private static IEnumerator PayloadRoutine(int payload, List<int> vector)
		{
			yield return null;
			if (payload == int.MinValue)
				vector.Clear();
		}
	}
}
