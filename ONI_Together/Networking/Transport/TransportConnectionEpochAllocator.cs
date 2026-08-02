using System;
using System.Threading;

namespace ONI_Together.Networking.Transport
{
	/// <summary>
	/// Allocates transport-host connection epochs for the lifetime of one
	/// multiplayer session. The counter deliberately does not belong to a
	/// MultiplayerPlayer: LAN reconnects may replace the player object and
	/// client id while stale socket callbacks are still in flight.
	/// </summary>
	internal static class TransportConnectionEpochAllocator
	{
		private static long _lastIssued;

		internal static long Next()
		{
			long next = Interlocked.Increment(ref _lastIssued);
			if (next <= 0)
				throw new InvalidOperationException(
					"Transport connection epoch space was exhausted.");
			return next;
		}

		internal static long LastIssued => Interlocked.Read(ref _lastIssued);

		/// <summary>
		/// Session teardown is the only legal reset boundary. Canonical world
		/// replacement intentionally never calls this method.
		/// </summary>
		internal static void ResetAfterSessionTeardown()
			=> Interlocked.Exchange(ref _lastIssued, 0);
	}
}
