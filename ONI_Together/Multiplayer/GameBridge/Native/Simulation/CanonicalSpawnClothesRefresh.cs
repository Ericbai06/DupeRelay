using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Orders only loaded duplicants' delayed clothing registrations within a canonical scheduler pump.</summary>
    internal static class CanonicalSpawnClothesRefresh
    {
        private static readonly List<Pending> Queue = new();
        private static bool _pumping;

        private sealed class Pending
        {
            internal CreatureSimTemperatureTransfer Transfer;
            internal MinionIdentity Minion;
            internal int SavedId;
            internal int Ordinal;
        }

        internal static void ResetWorld()
        {
            Queue.Clear();
            _pumping = false;
        }

        internal static void BeginPump()
        {
            if (_pumping || Queue.Count != 0)
                throw new InvalidOperationException("Spawn clothing refresh crossed a scheduler pump.");
            _pumping = true;
        }

        internal static void Refresh(CreatureSimTemperatureTransfer transfer)
        {
            MinionIdentity minion = transfer == null ? null : transfer.GetComponent<MinionIdentity>();
            if (!_pumping || minion == null
                || !LoadedPrefabIdentity.TryGetSavedId(minion.GetComponent<KPrefabID>(), out int savedId))
            {
                transfer.RefreshRegistration();
                return;
            }
            Validate(transfer, minion, savedId);
            Queue.Add(new Pending { Transfer = transfer, Minion = minion,
                SavedId = savedId, Ordinal = Queue.Count });
        }

        internal static void Flush()
        {
            var identities = new Dictionary<int, MinionIdentity>();
            foreach (Pending pending in Queue)
            {
                Validate(pending.Transfer, pending.Minion, pending.SavedId);
                if (identities.TryGetValue(pending.SavedId, out MinionIdentity previous)
                    && !ReferenceEquals(previous, pending.Minion))
                    throw new InvalidOperationException("Loaded minions share a saved clothing refresh identity.");
                identities[pending.SavedId] = pending.Minion;
            }
            Queue.Sort((a, b) => a.SavedId != b.SavedId
                ? a.SavedId.CompareTo(b.SavedId) : a.Ordinal.CompareTo(b.Ordinal));
            foreach (Pending pending in Queue) pending.Transfer.RefreshRegistration();
        }

        internal static void EndPump()
        {
            Queue.Clear();
            _pumping = false;
        }

        private static void Validate(CreatureSimTemperatureTransfer transfer,
            MinionIdentity minion, int savedId)
        {
            if (transfer == null || minion == null)
                throw new InvalidOperationException("Loaded clothing refresh target was destroyed within its scheduler pump.");
            KPrefabID prefab = minion.GetComponent<KPrefabID>();
            LoadedPrefabIdentity.Validate(prefab, savedId);
        }
    }
}
