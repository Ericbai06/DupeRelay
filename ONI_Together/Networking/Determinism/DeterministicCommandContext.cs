using System;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicCommandContext
	{
		private static int _depth;
		private static ulong _senderId;
		private static bool _issuedBySelf;

		internal static bool IsApplying => _depth > 0;
		internal static ulong SenderId => _senderId;
		internal static bool IssuedBySelf => IsApplying && _issuedBySelf;
		internal static bool SuppressRemoteFeedback => IsApplying && !_issuedBySelf;

		internal static Scope Enter(ulong senderId)
		{
			var scope = new Scope(_depth, _senderId, _issuedBySelf);
			_depth++;
			_senderId = senderId;
			_issuedBySelf = IsLocalSender(senderId);
			return scope;
		}

		private static bool IsLocalSender(ulong senderId)
		{
			if (senderId == 0)
				return false;
			ulong localId = NetworkConfig.GetLocalID();
			return localId != 0 && senderId == localId
			       || MultiplayerSession.IsTransportHost
			       && senderId == MultiplayerSession.HostUserID;
		}

		internal readonly struct Scope : IDisposable
		{
			private readonly int _previousDepth;
			private readonly ulong _previousSenderId;
			private readonly bool _previousIssuedBySelf;

			internal Scope(int depth, ulong senderId, bool issuedBySelf)
			{
				_previousDepth = depth;
				_previousSenderId = senderId;
				_previousIssuedBySelf = issuedBySelf;
			}

			public void Dispose()
			{
				_depth = _previousDepth;
				_senderId = _previousSenderId;
				_issuedBySelf = _previousIssuedBySelf;
			}
		}
	}
}
