using ONI_Together.Networking.Transport.Steamworks;
using System.Collections.Generic;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	public partial class WorldStateSyncer : MonoBehaviour
	{
		public static WorldStateSyncer Instance { get; private set; }

		// Game info update - runs regardless of client count for lobby browser
		private float _lastGameInfoTime;
		private const float GAME_INFO_INTERVAL = 5f;

		/// <summary>
		/// All the connected players viewports as updated by their Player Cursor Packet
		/// </summary>
		private readonly Dictionary<ulong, RectInt> _clientViewports = new Dictionary<ulong, RectInt>();

		private void Awake()
		{
			using var _ = Profiler.Scope();

			Instance = this;
		}

		public void UpdateClientView(ulong userId, int minX, int minY, int maxX, int maxY)
		{
			using var _ = Profiler.Scope();

			// Update or add
			_clientViewports[userId] = new RectInt(minX, minY, maxX - minX, maxY - minY);
		}

		public void GetClientsViewingCell(int cell, HashSet<ulong> recipients, int margin = 2)
		{
			using var _ = Profiler.Scope();

			recipients.Clear();
			if (!Grid.IsValidCell(cell))
				return;

			Grid.CellToXY(cell, out int x, out int y);
			foreach (var kvp in _clientViewports)
			{
				if (!MultiplayerSession.ConnectedPlayers.TryGetValue(kvp.Key, out var player)
				    || !CanReceiveViewportRuntime(player))
					continue;

				var rect = kvp.Value;
				if (x >= rect.xMin - margin
					&& x < rect.xMax + margin
					&& y >= rect.yMin - margin
					&& y < rect.yMax + margin)
				{
					recipients.Add(kvp.Key);
				}
			}
		}

		internal static bool CanReceiveViewportRuntime(MultiplayerPlayer player)
			=> player?.Connection != null
			   && player.ProtocolVerified
			   && SyncBarrier.IsExactReady(player.readyState);

		public bool IsCellVisibleToAnyClient(int cell, int margin = 2)
		{
			using var _ = Profiler.Scope();

			var recipients = new HashSet<ulong>();
			GetClientsViewingCell(cell, recipients, margin);
			return recipients.Count > 0;
		}

		/// <summary>
		/// Uses the existing _clientViewports list to check if it is visible
		/// </summary>
        public bool IsCellInPlayerViewport(ulong userId, int cell, int margin = 2)
        {
            if (!_clientViewports.TryGetValue(userId, out var rect))
                return false;
            Grid.CellToXY(cell, out int x, out int y);
            return x >= rect.xMin - margin && x < rect.xMax + margin &&
                   y >= rect.yMin - margin && y < rect.yMax + margin;
        }

		/// <summary>
		/// Uses the existing _clientViewports list to check if it is visible
		/// </summary>
        public bool IsCellVisibleToAnyClientViewport(int cell, int margin = 2)
        {
            if (!Grid.IsValidCell(cell)) return false;
            Grid.CellToXY(cell, out int x, out int y);
            foreach (var kvp in _clientViewports)
            {
                if (!MultiplayerSession.ConnectedPlayers.TryGetValue(kvp.Key, out var player)
                    || !CanReceiveViewportRuntime(player))
                    continue;
                var rect = kvp.Value;
                if (x >= rect.xMin - margin && x < rect.xMax + margin &&
                    y >= rect.yMin - margin && y < rect.yMax + margin)
                    return true;
            }
            return false;
        }

        public static bool IsCellInRect(int cell, RectInt rect, int margin = 2)
        {
            Grid.CellToXY(cell, out int x, out int y);
            return x >= rect.xMin - margin && x < rect.xMax + margin &&
                   y >= rect.yMin - margin && y < rect.yMax + margin;
        }

        public static bool TryGetLocalViewport(out RectInt viewport, int margin = 2)
		{
			using var _ = Profiler.Scope();

			viewport = default;
			if (Camera.main == null || Grid.WidthInCells == 0 || Grid.HeightInCells == 0)
				return false;

			Camera cam = Camera.main;
			Vector3 bl = cam.ViewportToWorldPoint(new Vector3(0, 0, 0));
			Vector3 tr = cam.ViewportToWorldPoint(new Vector3(1, 1, 0));
			Grid.PosToXY(bl, out int x1, out int y1);
			Grid.PosToXY(tr, out int x2, out int y2);

			x1 = Mathf.Max(0, x1 - margin);
			y1 = Mathf.Max(0, y1 - margin);
			x2 = Mathf.Min(Grid.WidthInCells, x2 + margin);
			y2 = Mathf.Min(Grid.HeightInCells, y2 + margin);

			viewport = new RectInt(x1, y1, Mathf.Max(0, x2 - x1), Mathf.Max(0, y2 - y1));
			return viewport.width > 0 && viewport.height > 0;
		}

		private void Update()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InSession || !MultiplayerSession.IsTransportHost)
				return;

			// Update game info even when no clients connected (for lobby browser)
			// This runs every 5 seconds regardless of client count
			if (Time.unscaledTime - _lastGameInfoTime > GAME_INFO_INTERVAL)
			{
				_lastGameInfoTime = Time.unscaledTime;
				SteamLobby.UpdateGameInfo();
			}

		}

	}
}
