using System;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    public sealed class SessionEntryView
    {
        public bool CanHost { get; }
        public bool CanJoin { get; }
        public bool CanTerminate { get; }
        public string Banner { get; }

        internal SessionEntryView(
            bool canHost,
            bool canJoin,
            bool canTerminate,
            string banner)
        {
            CanHost = canHost;
            CanJoin = canJoin;
            CanTerminate = canTerminate;
            Banner = banner ?? string.Empty;
        }
    }

    public static class SessionEntryPresenter
    {
        public static SessionEntryView Read(
            ISessionActivationPort activation)
        {
            if (activation == null)
                throw new ArgumentNullException(nameof(activation));

            SessionActivationStatus status = activation.Read();
            if (status == null)
                throw new InvalidOperationException(
                    "Session activation returned no status.");

            switch (status.State)
            {
                case SessionState.Idle:
                    return new SessionEntryView(true, true, false, string.Empty);
                case SessionState.HostArming:
                    return Busy("Starting host session...");
                case SessionState.HostLoading:
                    return Busy("Starting host session...");
                case SessionState.HostLive:
                    return new SessionEntryView(false, false, true, "Connected");
                case SessionState.ClientJoining:
                    return Busy("Connecting...");
                case SessionState.ClientLoading:
                    return Busy("Receiving world data...");
                case SessionState.ClientLive:
                    return new SessionEntryView(false, false, true, "Connected");
                case SessionState.Terminated:
                    return new SessionEntryView(
                        false,
                        false,
                        false,
                        status.Detail);
                default:
                    throw new InvalidOperationException(
                        "Unknown session activation state: " + status.State);
            }
        }

        private static SessionEntryView Busy(string banner)
            => new SessionEntryView(false, false, false, banner);
    }
}
