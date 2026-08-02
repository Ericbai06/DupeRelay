#if DEBUG
namespace ONI_Together.DebugTools
{
	public partial class DebugMenu
	{
		private static bool CanRunFullUnitTests(bool inMultiplayerSession)
			=> !inMultiplayerSession;

		internal static bool CanRunFullUnitTestsForTests(bool inMultiplayerSession)
			=> CanRunFullUnitTests(inMultiplayerSession);
	}
}
#endif
