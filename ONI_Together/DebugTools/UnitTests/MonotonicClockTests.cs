#if DEBUG
using System;
using ONI_Together.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MonotonicClockTests
	{
		[UnitTest(
			name: "Monotonic clock default source is headless-safe and nondecreasing",
			category: "Networking")]
		public static UnitTestResult DefaultSourceIsHeadlessSafe()
		{
			MonotonicClock.ResetTestOverrides();
			float first = MonotonicClock.RealtimeSinceStartup;
			float second = MonotonicClock.RealtimeSinceStartup;
			return !float.IsNaN(first)
			       && !float.IsInfinity(first)
			       && first >= 0f
			       && second >= first
				? UnitTestResult.Pass(
					"Default monotonic time is finite, nonnegative, nondecreasing, and independent of Unity ECalls")
				: UnitTestResult.Fail(
					$"Invalid default monotonic sequence: first={first}, second={second}");
		}

		[UnitTest(
			name: "Monotonic clock test override remains explicit and resettable",
			category: "Networking")]
		public static UnitTestResult OverrideIsExplicitAndResettable()
		{
			try
			{
				MonotonicClock.SetProviderForTests(static () => 42f);
				float overridden = MonotonicClock.RealtimeSinceStartup;
				MonotonicClock.ResetTestOverrides();
				float restored = MonotonicClock.RealtimeSinceStartup;
				return overridden == 42f
				       && !float.IsNaN(restored)
				       && !float.IsInfinity(restored)
				       && restored >= 0f
					? UnitTestResult.Pass(
						"Test time is exact while injected and returns to the process monotonic source after reset")
					: UnitTestResult.Fail(
						$"Clock override lifecycle drifted: override={overridden}, restored={restored}");
			}
			finally
			{
				MonotonicClock.ResetTestOverrides();
			}
		}
	}
}
#endif
