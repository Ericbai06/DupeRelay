using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools
{
	internal class EmptyPipePacket : DragToolPacket
	{
		public EmptyPipePacket()
		{
			using var _ = Profiler.Scope();
			ToolInstance = EmptyPipeTool.Instance;
			ToolMode = DragToolMode.OnDragTool;
		}
	}
}
