#if DEBUG
using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.DebugTools
{
	internal static class DebugRuntimeDependencies
	{
		private static readonly object Gate = new();
		private static IIntentPort _intentPort;
		private static IReadOnlyQueryPort _queryPort;
		private static ISessionActivationPort _sessionActivation;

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

		internal static void InstallSessionActivation(
			ISessionActivationPort sessionActivation)
		{
			if (sessionActivation == null)
				throw new ArgumentNullException(nameof(sessionActivation));
			lock (Gate)
			{
				if (_sessionActivation != null)
					throw new InvalidOperationException(
						"Debug session activation port is already installed.");
				_sessionActivation = sessionActivation;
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

		internal static bool TryGetSessionActivation(
			out ISessionActivationPort sessionActivation)
		{
			lock (Gate)
			{
				sessionActivation = _sessionActivation;
				return sessionActivation != null;
			}
		}

		internal static void Reset()
		{
			lock (Gate)
			{
				_intentPort = null;
				_queryPort = null;
				_sessionActivation = null;
			}
		}
	}
}
#endif
