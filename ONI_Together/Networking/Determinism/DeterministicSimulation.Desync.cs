using System.Collections.Generic;
using System.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;

namespace ONI_Together.Networking.Determinism
{
	internal static partial class DeterministicSimulation
	{
		private static readonly Dictionary<long, DeterministicSyncOpinion>
			HostOpinionHistory = new();

		private static void PauseForDesync(
			string reason,
			DeterministicSyncOpinion expected,
			DeterministicSyncOpinion actual)
		{
			if (_desynced)
				return;
			_desynced = true;
			_desyncReason = reason ?? string.Empty;
			DebugConsole.LogError($"[DeterministicSync] Desync: {reason}", false);
			PacketSender.SendToHost(new DeterministicDesyncReportPacket
			{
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

		private static bool TryValidateRemoteDesync(
			ulong reporterId,
			DeterministicSyncOpinion reportedExpected,
			DeterministicSyncOpinion reportedActual)
		{
			bool valid = MultiplayerSession.GetPlayer(reporterId)?.ProtocolVerified == true
			             && reportedExpected.Tick == reportedActual.Tick
			             && HostOpinionHistory.TryGetValue(
				             reportedExpected.Tick, out DeterministicSyncOpinion hostExpected)
			             && hostExpected.Matches(reportedExpected)
			             && !hostExpected.Matches(reportedActual);
			if (valid)
				return true;
			RejectDesyncReporter(reporterId);
			return false;
		}

		private static void RejectDesyncReporter(ulong reporterId)
		{
			DebugConsole.LogWarning(
				$"[DeterministicSimulation] Rejected unverified desync report from {reporterId}");
			if (MultiplayerSession.GetPlayer(reporterId) is MultiplayerPlayer player)
				player.ProtocolVerified = false;
			NetworkConfig.TransportServer?.KickClient(reporterId);
		}

		private static string TruncateReason(string reason)
			=> reason.Length <= 1024 ? reason : reason.Substring(0, 1024);

		private static void PauseGame()
		{
			SpeedControlScreen speed = SpeedControlScreen.Instance;
			if (speed != null && !speed.IsPaused)
				speed.Pause(false);
		}
	}
}
