using System.Security;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Social
{
	internal static class ChatDisplayFormatter
	{
		internal static string Format(
			string senderName, Color color, string message)
		{
			string colorHex = ColorUtility.ToHtmlStringRGB(color);
			return $"<color=#{colorHex}>{SecurityElement.Escape(senderName)}:</color> {SecurityElement.Escape(message)}";
		}
	}
}
