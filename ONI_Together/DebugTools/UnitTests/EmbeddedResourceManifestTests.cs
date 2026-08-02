#if DEBUG
using System;
using System.Collections.Generic;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class EmbeddedResourceManifestTests
	{
		[UnitTest(
			name: "Release UI embedded resources use loadable manifest names",
			category: "Resources")]
		public static UnitTestResult RequiredResourcesAreEmbedded()
		{
			var actual = new HashSet<string>(
				typeof(MultiplayerMod).Assembly.GetManifestResourceNames(),
				StringComparer.Ordinal);
			string[] required =
			{
				"ONI_Together.mod_mascot.png",
				"ONI_Together.oni_together_logo.png",
				"ONI_Together.discord.png",
				"ONI_Together.playercursor_win.bundle",
				"ONI_Together.playercursor_mac.bundle",
				"ONI_Together.playercursor_lin.bundle",
				"ONI_Together.networkindicators_win.bundle",
				"ONI_Together.networkindicators_mac.bundle",
				"ONI_Together.networkindicators_lin.bundle",
			};
			foreach (string name in required)
				if (!actual.Contains(name))
					return UnitTestResult.Fail($"Missing embedded resource: {name}");
			return UnitTestResult.Pass("All UI resources match their manifest names");
		}
	}
}
#endif
