namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>A native modal input screen; it owns no gameplay pause or commands.</summary>
    internal sealed class RoomChatInputGuard : KScreen
    {
        private System.Action _close;
        private bool _retired;
        internal void Bind(System.Action close) => _close = close;
        public override float GetSortKey() => 251;
        public override bool IsModal() => true;
        public override void OnKeyDown(KButtonEvent e)
        {
            bool close = e.TryConsume(global::Action.Escape);
            e.Consumed = true;
            if (close) _close?.Invoke();
        }
        public override void OnKeyUp(KButtonEvent e) => e.Consumed = true;
        internal void Retire()
        {
            if (_retired) return;
            _retired = true;
            _close = null;
            if (IsActive()) Deactivate();
        }
    }

}
