using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
    public class StatusBroadcaster : KMonoBehaviour, IRender200ms
    {
        public static readonly HashSet<int> SubscribedNetIds = new();
        public static readonly HashSet<int> PendingImmediate = new();
		private static readonly Dictionary<int, HashSet<ulong>> SubscribersByNetId = new();

		public static void ResetSessionState()
		{
			SubscribedNetIds.Clear();
			PendingImmediate.Clear();
			SubscribersByNetId.Clear();
		}

		public static void SetSubscription(ulong clientId, int netId, bool subscribe)
		{
			if (subscribe)
			{
				if (!SubscribersByNetId.TryGetValue(netId, out var clients))
					SubscribersByNetId[netId] = clients = new HashSet<ulong>();
				clients.Add(clientId);
				SubscribedNetIds.Add(netId);
				PendingImmediate.Add(netId);
				return;
			}

			if (!SubscribersByNetId.TryGetValue(netId, out var subscribers))
				return;
			subscribers.Remove(clientId);
			if (subscribers.Count != 0)
				return;
			SubscribersByNetId.Remove(netId);
			SubscribedNetIds.Remove(netId);
			PendingImmediate.Remove(netId);
		}

        private const float SoftSyncInterval = 0.5f;
        private const float FullRefreshInterval = 5f;

        [MyCmpGet] private NetworkIdentity identity;
        [MyCmpGet] private KSelectable selectable;

        private float timeSinceLastSoftSync;
        private float timeSinceFullRefresh;

        public override void OnSpawn()
        {
            using var _ = Profiler.Scope();
            base.OnSpawn();
            timeSinceLastSoftSync = 0f;
            timeSinceFullRefresh = 0f;
        }

        public void Render200ms(float dt)
        {
            using var _ = Profiler.Scope();
            if (!MultiplayerSession.InSession || !MultiplayerSession.IsTransportHost) return;
            if (identity == null || selectable == null) return;

            timeSinceLastSoftSync += dt;
            timeSinceFullRefresh += dt;

            bool isSubscribed = SubscribedNetIds.Contains(identity.NetId);
            bool doSoftSync = isSubscribed && timeSinceLastSoftSync >= SoftSyncInterval;
            bool doFullRefresh = timeSinceFullRefresh >= FullRefreshInterval;
            bool immediate = PendingImmediate.Remove(identity.NetId);

            if (immediate || doSoftSync || doFullRefresh)
            {
                if (doSoftSync || immediate) timeSinceLastSoftSync = 0f;
                if (doFullRefresh) timeSinceFullRefresh = 0f;

                try
                {
                    BroadcastSnapshot();
                }
                catch (Exception ex)
                {
                    DebugConsole.LogError($"[DuplicantStatusBroadcaster] Failed to broadcast for dupe {identity.NetId}: {ex}");
                }
            }
        }

        private void BroadcastSnapshot()
        {
            using var _ = Profiler.Scope();

            int cell = Grid.PosToCell(transform.position);
            if (!WorldStateSyncer.Instance.IsCellVisibleToAnyClientViewport(cell, margin: 4))
                return;

            var group = selectable.GetStatusItemGroup();
            if (group == null) return;

            var packet = new StatusItemsPacket { DupeNetId = identity.NetId };
            foreach (var entry in group)
            {
                if (packet.Entries.Count >= StatusItemsPacket.MaxEntries)
                    break;

                packet.Entries.Add(new StatusItemEntry
                {
                    ItemId = entry.item?.Id ?? string.Empty,
                    CategoryId = entry.category?.Id,
                    DisplayName = entry.GetName(),
                    Tooltip = entry.item?.GetTooltip(entry.data) ?? string.Empty,
                });
            }

            PacketSender.SendToAllClients(packet, PacketSendMode.Unreliable);
        }
    }
}
