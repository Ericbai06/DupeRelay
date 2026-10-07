using System;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Position packets do not change player-facing copy.</summary>
    internal sealed class PlayerPresenceTextCache
    {
        private PlayerPresenceSnapshot _source;
        private bool _recent;
        private bool _chinese;
        internal string Row { get; private set; }
        internal string Caption { get; private set; }

        internal void Update(PlayerPresenceSnapshot peer, bool recent, bool chinese,
            Func<string, string> describeTool)
        {
            if (_source != null && _recent == recent && _chinese == chinese
                && _source.DisplayName == peer.DisplayName && _source.WorldId == peer.WorldId
                && _source.ActiveTool == peer.ActiveTool && _source.Dragging == peer.Dragging
                && _source.LastAction == peer.LastAction && _source.ActorId == peer.ActorId
                && _source.IsHost == peer.IsHost) return;
            _source = peer;
            _recent = recent;
            _chinese = chinese;
            string name = PlayerPresenceLabels.PlayerName(peer);
            string tool = describeTool(peer.ActiveTool);
            string submission = recent ? MultiplayerText.Format("Submitted: {0}", "已提交：{0}",
                PlayerActionLabels.Describe(peer.LastAction)) : null;
            Row = name + "  ·  " + MultiplayerText.Format("World {0}", "世界 {0}", peer.WorldId)
                + "\n" + (submission ?? tool) + "  ·  " + MultiplayerText.Get("Jump to view");
            Caption = name + " · " + tool
                + (peer.Dragging ? MultiplayerText.Get(" (preview)") : string.Empty)
                + (recent ? "\n" + submission : string.Empty);
        }
    }
}
