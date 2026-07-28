using System.Collections.Generic;
using System.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.States;

namespace ONI_Together.Networking.Determinism
{
	internal static partial class DeterministicSimulation
	{
		private const int RemoteDesyncQuorum = 2;
		private const int RemoteDesyncWindowTicks = 8;

		private sealed class VerifiedMismatchGroup
		{
			internal long Generation;
			internal DeterministicSyncOpinion Expected;
			internal DeterministicSyncOpinion Actual;
			internal readonly HashSet<ulong> Reporters = new();
		}

		private static readonly Dictionary<long, DeterministicSyncOpinion>
			HostOpinionHistory = new();
		private static readonly List<VerifiedMismatchGroup> VerifiedMismatches = new();
		private static long _desyncReportGeneration;

		private static void ReportLocalDesync(
			DeterministicDesyncReportKind kind,
			long tick,
			string reason,
			DeterministicSyncOpinion expected = default,
			DeterministicSyncOpinion actual = default)
		{
			if (_desynced)
				return;
			if (MultiplayerSession.IsTransportHost)
			{
				EscalateSessionDesync(
					MultiplayerSession.HostUserID, tick, reason);
				return;
			}
			_desynced = true;
			_desyncReason = reason ?? string.Empty;
			DebugConsole.LogError($"[DeterministicSync] Local desync: {reason}", false);
			PacketSender.SendToHost(new DeterministicDesyncReportPacket
			{
				Kind = kind,
				Tick = tick,
				Expected = expected,
				Actual = actual,
				Reason = TruncateReason(_desyncReason),
			}, PacketSendMode.ReliableImmediate);
			PauseGame();
		}

		private static void RememberHostOpinion(DeterministicSyncOpinion opinion)
		{
			HostOpinionHistory[opinion.Tick] = opinion;
			long oldest = opinion.Tick - MaxBufferedHostOpinionTicks;
			foreach (long tick in HostOpinionHistory.Keys
				         .Where(tick => tick < oldest).ToArray())
				HostOpinionHistory.Remove(tick);
			VerifiedMismatches.RemoveAll(group =>
				group.Generation != _desyncReportGeneration
				|| group.Expected.Tick < opinion.Tick - RemoteDesyncWindowTicks);
		}

		private static void PublishHostOpinion(DeterministicSyncOpinion opinion)
		{
			RememberHostOpinion(opinion);
			PacketSender.SendToAllClients(new DeterministicTickPacket
			{
				Tick = opinion.Tick,
				CommandSequence = opinion.CommandSequence,
				RandomStateHash = opinion.RandomStateHash,
				DeltaTime = opinion.DeltaTime,
				StateHashes = opinion.StateHashes,
			}, PacketSendMode.ReliableImmediate);
		}

		internal static void AcceptRemoteDesync(
			ulong reporterId,
			long connectionGeneration,
			DeterministicDesyncReportKind kind,
			long tick,
			DeterministicSyncOpinion reportedExpected,
			DeterministicSyncOpinion reportedActual,
			string reason)
		{
			if (!MultiplayerSession.IsTransportHost || reporterId == 0)
				return;
			bool verified = TryValidateRemoteDesync(
				reporterId, connectionGeneration, kind, tick,
				reportedExpected, reportedActual);
			IsolateDesyncReporter(reporterId);
			if (!verified || kind != DeterministicDesyncReportKind.StateMismatch)
				return;
			VerifiedMismatchGroup group = FindOrCreateMismatchGroup(
				reportedExpected, reportedActual);
			if (!group.Reporters.Add(reporterId)
			    || group.Reporters.Count < RemoteDesyncQuorum)
				return;
			EscalateSessionDesync(
				reporterId,
				tick,
				$"verified mismatch quorum at tick {tick}: {reason}");
		}

		private static bool TryValidateRemoteDesync(
			ulong reporterId,
			long connectionGeneration,
			DeterministicDesyncReportKind kind,
			long tick,
			DeterministicSyncOpinion expected,
			DeterministicSyncOpinion actual)
		{
			MultiplayerPlayer player = MultiplayerSession.GetPlayer(reporterId);
			if (player == null || !player.IsConnected || !player.ProtocolVerified
			    || player.ConnectionGeneration != connectionGeneration
			    || tick < Timeline.CurrentTick - MaxBufferedHostOpinionTicks
			    || tick > Timeline.CurrentTick + MaxBufferedHostOpinionTicks
			    || !IsKnownReportTick(tick))
				return false;
			if (kind != DeterministicDesyncReportKind.StateMismatch)
				return true;
			return expected.Tick == tick && actual.Tick == tick
			       && HostOpinionHistory.TryGetValue(
				       tick, out DeterministicSyncOpinion hostExpected)
			       && hostExpected.Matches(expected)
			       && !hostExpected.Matches(actual);
		}

		private static bool IsKnownReportTick(long tick)
			=> HostOpinionHistory.ContainsKey(tick)
			   || tick >= Timeline.CurrentTick
			   && tick <= Timeline.CurrentTick + MaxBufferedHostOpinionTicks;

		private static VerifiedMismatchGroup FindOrCreateMismatchGroup(
			DeterministicSyncOpinion expected,
			DeterministicSyncOpinion actual)
		{
			VerifiedMismatchGroup group = VerifiedMismatches.Find(candidate =>
				candidate.Generation == _desyncReportGeneration
				&& candidate.Expected.Matches(expected)
				&& candidate.Actual.Matches(actual));
			if (group != null)
				return group;
			group = new VerifiedMismatchGroup
			{
				Generation = _desyncReportGeneration,
				Expected = expected,
				Actual = actual,
			};
			VerifiedMismatches.Add(group);
			return group;
		}

		private static void IsolateDesyncReporter(ulong reporterId)
		{
			DebugConsole.LogWarning(
				$"[DeterministicSimulation] Isolating desync reporter {reporterId}");
			if (MultiplayerSession.GetPlayer(reporterId) is MultiplayerPlayer player)
			{
				player.ProtocolVerified = false;
				player.readyState = ClientReadyState.Unready;
			}
			ForgetClientTick(reporterId);
			DeterministicGameplayCoroutineScheduler.ForgetPeer(reporterId);
			ReadyManager.CancelPendingReadyCommit(reporterId);
			ReadyManager.AbortSyncBarrier(reporterId);
			NetworkConfig.TransportServer?.KickClient(reporterId);
		}

		private static void EscalateSessionDesync(
			ulong reporterId, long tick, string reason)
		{
			if (_desynced)
				return;
			_desynced = true;
			_desyncReason = reason ?? string.Empty;
			DebugConsole.LogError($"[DeterministicSync] Session desync: {reason}", false);
			PauseGame();
			if (!MultiplayerSession.IsTransportHost)
				return;
			PacketSender.SendToAllClients(new DeterministicSessionDesyncPacket
			{
				Tick = tick,
				ReporterId = reporterId,
				Reason = TruncateReason(_desyncReason),
			}, PacketSendMode.ReliableImmediate);
		}

		private static void ResetDesyncReports()
		{
			HostOpinionHistory.Clear();
			VerifiedMismatches.Clear();
			_desyncReportGeneration++;
			if (_desyncReportGeneration <= 0)
				_desyncReportGeneration = 1;
		}

		private static string TruncateReason(string reason)
			=> (reason ?? string.Empty).Length <= 1024
				? reason ?? string.Empty
				: reason.Substring(0, 1024);

		private static void PauseGame()
		{
			SpeedControlScreen speed = SpeedControlScreen.Instance;
			if (speed == null || speed.IsPaused)
				return;
			ONI_Together.Patches.SpeedControlScreen_SendSpeedPacketPatch.SafetyFreezeActive = true;
			try
			{
				speed.Pause(false);
			}
			finally
			{
				ONI_Together.Patches.SpeedControlScreen_SendSpeedPacketPatch.SafetyFreezeActive = false;
			}
		}
	}
}
