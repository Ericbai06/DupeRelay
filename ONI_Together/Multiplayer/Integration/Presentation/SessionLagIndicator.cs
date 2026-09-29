using System;
using UnityEngine;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>
    /// The one thing on screen that says whether this session is still a
    /// session.
    /// </summary>
    /// <remarks>
    /// Two different silences need a voice, and neither had one.
    ///
    /// A joiner that stops receiving authority frames simply stops. Its colony
    /// holds still, every status field it publishes keeps saying ClientLive
    /// with no fault, and nothing anywhere counts the seconds. Measured
    /// 2026-08-30: nine minutes of that while the host ran two thousand ticks
    /// past it. Backlog cannot report it -- a client receiving nothing has an
    /// empty backlog and looks perfectly caught up -- so this reads time since
    /// contact, which is the only local quantity that moves.
    ///
    /// A host that is holding its ticks for a drowning peer also simply stops,
    /// and that hold is deliberately unbounded now. Freezing someone's game
    /// with no explanation is only acceptable for as long as it takes to say
    /// why, so the host gets the same indicator from the other side.
    ///
    /// Modelled on RimWorld Multiplayer's ticks-behind indicator, including its
    /// escalation: green is silent, yellow warns, red says what to do about it.
    /// Green draws nothing at all rather than a green badge -- an always-on
    /// widget in the corner of a base-building game is a cost paid every frame
    /// of every session for information that only matters when it is bad.
    /// </remarks>
    internal sealed class SessionLagIndicator : MonoBehaviour
    {
        /// <summary>Backlog past which the client is visibly behind.</summary>
        private const int WarnTicksBehind = 15;

        /// <summary>Backlog past which it needs saying loudly.</summary>
        private const int AlertTicksBehind = 30;

        /// <summary>
        /// Silence past which contact is worth doubting. Well past the client's
        /// 160ms report cadence and any single frame hitch.
        /// </summary>
        private const long WarnSilenceMs = 3000;

        /// <summary>
        /// Silence past which the session is presumed broken. The host retires
        /// an unresponsive peer at thirty seconds, so this leaves the player
        /// twenty seconds of warning before that happens to them.
        /// </summary>
        private const long AlertSilenceMs = 10000;

        private const float PollIntervalSeconds = 0.25f;

        private static SessionLagIndicator _instance;

        private float _nextPoll;
        private string _message;
        private bool _alert;
        private GUIStyle _style;

        /// <summary>
        /// Installed from the frame pump, in every configuration. This is not a
        /// diagnostic: it is the only feedback a player gets that their session
        /// has stopped, so it must not compile away with the debug tools.
        /// </summary>
        internal static void EnsureInstalled()
        {
            if (_instance != null) return;
            var host = new GameObject("ONI_Together_SessionLagIndicator");
            DontDestroyOnLoad(host);
            _instance = host.AddComponent<SessionLagIndicator>();
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + PollIntervalSeconds;
            try
            {
                Poll();
            }
            catch (Exception)
            {
                // An indicator that can throw is worse than no indicator: it
                // would take the frame pump with it.
                _message = null;
            }
        }

        private void Poll()
        {
            _message = null;
            _alert = false;
            if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                    out RuntimeSessionStatus status)
                || status == null)
                return;

            if (status.IsClientTerminal)
            {
                _alert = true;
                _message = "ONI ONLINE — disconnected from the host.\n"
                    + "Open Multiplayer to rejoin, or return to the main menu.";
                return;
            }
            if (!status.IsLive) return;

            long? silentMs = status.MillisecondsSinceAuthorityFrame;
            if (silentMs.HasValue && silentMs.Value >= WarnSilenceMs)
            {
                _alert = silentMs.Value >= AlertSilenceMs;
                _message = "ONI ONLINE — no word from the host for "
                    + (silentMs.Value / 1000) + "s"
                    + (_alert
                        ? ".\nThe session may have dropped. Leave and rejoin"
                            + " from the Multiplayer menu."
                        : ".");
                return;
            }

            int? behind = status.ClientTicksBehindAuthority;
            if (behind.HasValue && behind.Value >= WarnTicksBehind)
            {
                _alert = behind.Value >= AlertTicksBehind;
                _message = "ONI ONLINE — " + behind.Value + " ticks behind"
                    + (_alert
                        ? ".\nLower the game speed to let this machine catch up."
                        : ".");
                return;
            }

            long? peerBehind = status.PeerWorstTicksBehind;
            if (peerBehind.HasValue && peerBehind.Value >= WarnTicksBehind)
            {
                _alert = peerBehind.Value >= AlertTicksBehind;
                _message = "ONI ONLINE — waiting for a player who is "
                    + peerBehind.Value + " ticks behind"
                    + (_alert
                        ? ".\nThe colony is held still until they catch up."
                        : ".");
            }
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(_message)) return;
            // Raw pixels, on a display that may be Retina: a fixed point size
            // is unreadable at 3844px wide, which is what the first live
            // capture of this banner showed.
            int fontSize = Mathf.RoundToInt(
                Mathf.Clamp(Screen.height / 45f, 14f, 40f));
            if (_style == null || _style.fontSize != fontSize)
                _style = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                    fontStyle = FontStyle.Bold,
                    fontSize = fontSize,
                    padding = new RectOffset(
                        fontSize, fontSize, fontSize / 2, fontSize / 2),
                };
            // Tinting GUI.color tints the box *and* its text together, which
            // washed the message out to near-invisible against the game. The
            // backing stays the skin's opaque dark; only the text takes the
            // severity colour.
            _style.normal.textColor = _alert
                ? new Color(1f, 0.42f, 0.38f)
                : new Color(1f, 0.86f, 0.35f);
            GUIContent content = new GUIContent(_message);
            float width = Mathf.Min(fontSize * 34f, Screen.width - 40f);
            float height = _style.CalcHeight(content, width);
            // Below ONI's own resource bar, centred: the place a player already
            // looks when the colony stops responding.
            var area = new Rect(
                (Screen.width - width) / 2f, Screen.height * 0.06f, width, height);
            GUI.Box(area, content, _style);
        }
    }
}
