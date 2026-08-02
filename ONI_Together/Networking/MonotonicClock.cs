using System;
using System.Diagnostics;

namespace ONI_Together.Networking
{
	internal static class MonotonicClock
	{
		private static readonly long StartedAt = Stopwatch.GetTimestamp();

#if DEBUG
		private static Func<float> _providerForTests;
#endif

		internal static float RealtimeSinceStartup
		{
			get
			{
#if DEBUG
				if (_providerForTests != null)
					return _providerForTests();
#endif
				return (float)(
					(Stopwatch.GetTimestamp() - StartedAt)
					/ (double)Stopwatch.Frequency);
			}
		}

#if DEBUG
		internal static void SetProviderForTests(Func<float> provider)
			=> _providerForTests = provider
			   ?? throw new ArgumentNullException(nameof(provider));

		internal static void ResetTestOverrides()
			=> _providerForTests = null;
#endif
	}
}
