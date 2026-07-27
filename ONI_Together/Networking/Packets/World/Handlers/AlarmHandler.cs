using UnityEngine;
using ONI_Together.DebugTools;
using Shared;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.World.Handlers
{
	/// <summary>
	/// Handles LogicAlarm (Automated Notifier) buildings.
	/// </summary>
	public class AlarmHandler : IBuildingConfigHandler
	{
		private static readonly int[] _hashes = new int[]
		{
			// New hash names (from side screen patches)
			NetworkingHash.ForConfigKey("AlarmName"),
			NetworkingHash.ForConfigKey("AlarmTooltip"),
			NetworkingHash.ForConfigKey("AlarmPause"),
			NetworkingHash.ForConfigKey("AlarmZoom"),
			NetworkingHash.ForConfigKey("AlarmType"),
		};

		public int[] SupportedConfigHashes => _hashes;

		public bool TryApplyConfig(GameObject go, BuildingConfigPacket packet)
		{
			using var _ = Profiler.Scope();

			var alarm = go.GetComponent<LogicAlarm>();
			if (alarm == null) return false;

			int hash = packet.ConfigHash;

			if (hash == NetworkingHash.ForConfigKey("AlarmName"))
			{
				if (packet.ConfigType == BuildingConfigType.String
				    && (packet.StringValue?.Length ?? 0) <= 256)
				{
					alarm.notificationName = packet.StringValue ?? "";
					alarm.UpdateNotification(true);
					//DebugConsole.Log($"[AlarmHandler] Set notificationName='{packet.StringValue}' on {go.name}");
					return true;
				}
			}

			if (hash == NetworkingHash.ForConfigKey("AlarmTooltip"))
			{
				if (packet.ConfigType == BuildingConfigType.String)
				{
					alarm.notificationTooltip = packet.StringValue ?? "";
					alarm.UpdateNotification(true);
					//DebugConsole.Log($"[AlarmHandler] Set notificationTooltip='{packet.StringValue}' on {go.name}");
					return true;
				}
			}

			if (hash == NetworkingHash.ForConfigKey("AlarmPause"))
			{
				if (packet.ConfigType != BuildingConfigType.Boolean
				    || !BuildingConfigPacket.IsBooleanValue(packet.Value))
					return false;
				alarm.pauseOnNotify = packet.Value > 0.5f;
				alarm.UpdateNotification(true);
				//DebugConsole.Log($"[AlarmHandler] Set pauseOnNotify={alarm.pauseOnNotify} on {go.name}");
				return true;
			}

			if (hash == NetworkingHash.ForConfigKey("AlarmZoom"))
			{
				if (packet.ConfigType != BuildingConfigType.Boolean
				    || !BuildingConfigPacket.IsBooleanValue(packet.Value))
					return false;
				alarm.zoomOnNotify = packet.Value > 0.5f;
				alarm.UpdateNotification(true);
				//DebugConsole.Log($"[AlarmHandler] Set zoomOnNotify={alarm.zoomOnNotify} on {go.name}");
				return true;
			}

			if (hash == NetworkingHash.ForConfigKey("AlarmType"))
			{
				if (packet.ConfigType != BuildingConfigType.Float
				    || !BuildingConfigPacket.IsIntegralValue(packet.Value)
				    || !System.Enum.IsDefined(typeof(NotificationType), (int)packet.Value))
					return false;
				alarm.notificationType = (NotificationType)(int)packet.Value;
				alarm.UpdateNotification(true);
				//DebugConsole.Log($"[AlarmHandler] Set notificationType={alarm.notificationType} on {go.name}");
				return true;
			}

			return false;
		}
	}
}
