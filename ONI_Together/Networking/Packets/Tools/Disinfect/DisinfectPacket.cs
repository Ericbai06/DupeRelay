using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Disinfect
{
    public class DisinfectPacket : DragToolPacket, IDeterministicGameCommand
    {
        public DisinfectPacket()
        {
            using var _ = Profiler.Scope();

            ToolInstance = DisinfectTool.Instance;
            ToolMode     = DragToolMode.OnDragTool;
        }
    }
}
