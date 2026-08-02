using ONI_Together.Networking.Packets.Architecture;
using System;
using System.IO;
using System.Linq;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Packets.DuplicantActions
{
	public class ToolEquipPacket : IPacket, Shared.Interfaces.Networking.IHostOnlyPacket
	{
		public int TargetNetId;
		public string PrefabName;
		public string ParentBoneName;
		public string AnimName; // Optional
		public bool LoopAnim = true;
		public bool Equip;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(TargetNetId);
			writer.Write(PrefabName ?? "");
			writer.Write(ParentBoneName ?? "");
			writer.Write(AnimName ?? "");
			writer.Write(LoopAnim);
			writer.Write(Equip);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			TargetNetId = reader.ReadInt32();
			PrefabName = reader.ReadString();
			ParentBoneName = reader.ReadString();
			AnimName = reader.ReadString();
			LoopAnim = reader.ReadBoolean();
			Equip = reader.ReadBoolean();
		}

		public void OnDispatched()
			=> throw new InvalidOperationException(
				"ToolEquipPacket has no typed synchronized proposal contract.");

		public static Transform FindHandTransform(Transform root)
		{
			using var _ = Profiler.Scope();

			// Common ONI rigs use a KBatchedAnimTracker with symbol snapTo_rgtHand
			var trackers = root.GetComponentsInChildren<KBatchedAnimTracker>(true);
			foreach (var tracker in trackers)
			{
				if (tracker.symbol == new HashedString("snapTo_rgtHand"))
					return tracker.transform;
			}

			// Fallback: search transform hierarchy for naming clue
			var fallback = root.GetComponentsInChildren<Transform>(true)
						 .FirstOrDefault(t => t.name.IndexOf("rgtHand", StringComparison.OrdinalIgnoreCase) >= 0);

			return fallback;
		}

	}
}
