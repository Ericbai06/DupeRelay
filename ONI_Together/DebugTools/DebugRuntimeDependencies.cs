#if DEBUG
using System;
using ONI_Together.Multiplayer.Common.Control;

namespace ONI_Together.DebugTools
{
	internal static class DebugRuntimeDependencies
	{
		private static readonly object Gate = new();
		private static IIntentPort _intentPort;
		private static IReadOnlyQueryPort _queryPort;

		internal static void InstallIntentPort(IIntentPort intentPort)
		{
			if (intentPort == null)
				throw new ArgumentNullException(nameof(intentPort));
			lock (Gate)
			{
				if (_intentPort != null)
					throw new InvalidOperationException(
						"Debug intent port is already installed.");
				_intentPort = intentPort;
			}
		}

		internal static void InstallQueryPort(IReadOnlyQueryPort queryPort)
		{
			if (queryPort == null)
				throw new ArgumentNullException(nameof(queryPort));
			lock (Gate)
			{
				if (_queryPort != null)
					throw new InvalidOperationException(
						"Debug query port is already installed.");
				_queryPort = queryPort;
			}
		}

		internal static bool TryGetQueryPort(out IReadOnlyQueryPort queryPort)
		{
			lock (Gate)
			{
				queryPort = _queryPort;
				return queryPort != null;
			}
		}

		internal static bool TryGetIntentPort(out IIntentPort intentPort)
		{
			lock (Gate)
			{
				intentPort = _intentPort;
				return intentPort != null;
			}
		}

		internal static void Reset()
		{
			lock (Gate)
			{
				_intentPort = null;
				_queryPort = null;
			}
		}
	}
}
#endif
