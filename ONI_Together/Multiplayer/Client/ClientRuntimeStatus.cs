using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client
{
	public sealed class ClientRuntimeStatus
	{
		public bool IsBound { get; }
		public ClientEpochState EpochState { get; }
		public CanonicalEpochGeneration? CanonicalGeneration { get; }
		public bool IsTerminal { get; }

		internal ClientRuntimeStatus(
			ClientEpochState epochState,
			CanonicalEpochGeneration? canonicalGeneration,
			bool isTerminal)
		{
			bool isBound = canonicalGeneration.HasValue;
			if (!isBound && (epochState != ClientEpochState.Unbound || isTerminal))
				throw new ArgumentException(
					"Unbound client status cannot carry epoch or terminal state.");
			IsBound = isBound;
			EpochState = epochState;
			CanonicalGeneration = canonicalGeneration;
			IsTerminal = isTerminal;
		}

		internal static ClientRuntimeStatus Unbound { get; } =
			new ClientRuntimeStatus(
				ClientEpochState.Unbound, null, false);
	}
}
