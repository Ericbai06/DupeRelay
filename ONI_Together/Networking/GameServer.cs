using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Handshake;
using ONI_Together.Networking.Packets.Core;
using Shared.Profiling;
using ONI_Together.Networking.States;
using Shared;
using Steamworks;
using System;
using System.Runtime.InteropServices;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using System.Security.Cryptography;

namespace ONI_Together.Networking
{
	public static class GameServer
	{
		private static ServerState _state = ServerState.Stopped;
		public static ServerState State => _state;

		private static void SetState(ServerState newState)
		{
			using var _ = Profiler.Scope();

			if (_state != newState)
			{
				_state = newState;
				DebugConsole.Log($"[GameServer] State changed to: {_state}");
				Game.Instance?.Trigger(MP_HASHES.GameServer_OnStateChanged);
			}
		}

		public static void Start()
		{
			using var _ = Profiler.Scope();

			SetState(ServerState.Preparing);

			NetworkConfig.TransportServer.OnError = () => SetState(ServerState.Error);
			NetworkConfig.TransportServer.Prepare();
			CursorManager.Instance.AssignColor();

			SetState(ServerState.Starting);

			MultiplayerSession.SetTransportHost(true);
			if (DeterministicSaveState.TryRestoreCurrent(
				    out DeterministicBaseline persistedBaseline))
				DeterministicSimulation.StartHost(persistedBaseline);
			else
				DeterministicSimulation.StartHost(
					CreateDeterministicSeed(),
					PresentationTickClock.CurrentTick);
			NetworkConfig.TransportServer.Start();

			DebugConsole.Log("[GameServer] Game Server started!");
			//MultiplayerSession.InSession = true;
			Game.Instance?.Trigger(MP_HASHES.OnConnected);
			Game.Instance?.Trigger(MP_HASHES.GameServer_OnServerStarted);
			//MultiplayerOverlay.Close();

			SetState(ServerState.Started);
		}

		private static ulong CreateDeterministicSeed()
		{
			var bytes = new byte[sizeof(ulong)];
			using (RandomNumberGenerator generator = RandomNumberGenerator.Create())
				generator.GetBytes(bytes);
			ulong seed = BitConverter.ToUInt64(bytes, 0);
			return seed == 0 ? 1UL : seed;
		}

		public static void Shutdown()
		{
			using var _ = Profiler.Scope();

			SetState(ServerState.Stopped);

			NetworkConfig.TransportServer.CloseConnections();
			NetworkConfig.TransportServer.Stop();
			MultiplayerSession.SetTransportHost(false);

			//MultiplayerSession.InSession = false;
			
			DebugConsole.Log("[GameServer] Shutdown complete.");
			DebugConsole.EndConnectionTrace("server-shutdown");
		}

		public static void Update()
		{
			using var _ = Profiler.Scope();

			switch (State)
			{
				case ServerState.Started:
					try
					{
						NetworkConfig.TransportServer.Update();
						NetworkConfig.TransportServer.OnMessageRecieved();
						HostBroadcastPacket.CheckReorderTimeouts(UnityEngine.Time.unscaledTime);
						ReadyManager.Update();

						// Check for lost chunks and retransmit specific missing chunks
						SaveFileTransferManager.CheckForLostChunks();
					}
					catch (Exception ex)
					{
						DebugConsole.LogError($"[GameServer] Error in server update: {ex}");
					}
					break;

				case ServerState.Preparing:
				case ServerState.Starting:
				case ServerState.Stopped:
				case ServerState.Error:
				default:
					// No server activity in these states.
					break;
			}
		}
	}
}
