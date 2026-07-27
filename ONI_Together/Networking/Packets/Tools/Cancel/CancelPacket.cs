using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Cancel
{
	public class CancelPacket : DragToolPacket, IDeterministicGameCommand
	{
		public CancelPacket()
		{
			using var _ = Profiler.Scope();

			ToolInstance = CancelTool.Instance;
			ToolMode = DragToolMode.OnDragTool;
		}
	}
}
