using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Mop
{
	public class MopToolPacket : DragToolPacket, IDeterministicGameCommand
	{
		public MopToolPacket()
		{
			using var _ = Profiler.Scope();

			ToolInstance = MopTool.Instance;
			ToolMode     = DragToolMode.OnDragTool;
		}
	}
}
