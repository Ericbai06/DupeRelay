using System;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicPresentationContext
	{
		[ThreadStatic] private static int _depth;
		private static bool _focusTargetPending;

		internal static bool Active => _depth > 0;
		internal static bool FocusTargetPending => _focusTargetPending;

		internal static void Enter()
			=> _depth++;

		internal static void Exit()
		{
			if (_depth <= 0)
				throw new InvalidOperationException(
					"Deterministic presentation scope underflow");
			_depth--;
		}

		internal static void BeginFocusTarget()
		{
			if (_focusTargetPending)
				throw new InvalidOperationException(
					"A deterministic FocusTarget sequence is already pending");
			_focusTargetPending = true;
		}

		internal static void CompleteFocusTarget()
			=> _focusTargetPending = false;

		internal static void Reset()
		{
			_depth = 0;
			_focusTargetPending = false;
		}
	}
}
