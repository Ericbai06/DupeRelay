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
        private NativeOverlayLabels _nativeLabels;
        private readonly GUIContent _content = new GUIContent();
        private string _measuredMessage;
        private float _measuredWidth;
        private int _measuredFontSize;
        private float _measuredHeight;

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
                _message = MultiplayerText.Format(
                    "ONI ONLINE — disconnected from the host.\n"
                        + "Open Multiplayer to rejoin, or return to the main menu.",
                    "ONI ONLINE — 已与房主断开连接。\n打开“多人联机”重新加入，或返回主菜单。");
                return;
            }
            var loading = Runtime.SessionLoadingProgress.Read();
            if (loading.IsActive)
            {
                _message = "ONI ONLINE — " + SessionLoadingPresentation.Describe(loading);
                return;
            }
            if (!status.IsLive) return;

            long? silentMs = status.MillisecondsSinceAuthorityFrame;
            if (silentMs.HasValue && silentMs.Value >= WarnSilenceMs)
            {
                _alert = silentMs.Value >= AlertSilenceMs;
                _message = MultiplayerText.Format("ONI ONLINE — no word from the host for {0}s",
                        "ONI ONLINE — 已有 {0} 秒未收到房主消息", silentMs.Value / 1000)
                    + (_alert
                        ? MultiplayerText.Format(".\nThe session may have dropped. Leave and rejoin from the Multiplayer menu.",
                            "。\n连接可能已中断，请在“多人联机”中离开并重新加入。")
                        : MultiplayerText.Format(".", "。"));
                return;
            }

            int? behind = status.ClientTicksBehindAuthority;
            if (behind.HasValue && behind.Value >= WarnTicksBehind)
            {
                _alert = behind.Value >= AlertTicksBehind;
                _message = MultiplayerText.Format("ONI ONLINE — {0} ticks behind",
                        "ONI ONLINE — 落后 {0} 个模拟步", behind.Value)
                    + (_alert
                        ? MultiplayerText.Format(".\nLower the game speed to let this machine catch up.",
                            "。\n请降低游戏速度，让本机追上进度。")
                        : MultiplayerText.Format(".", "。"));
                return;
            }

            long? peerBehind = status.PeerWorstTicksBehind;
            if (peerBehind.HasValue && peerBehind.Value >= WarnTicksBehind)
            {
                _alert = peerBehind.Value >= AlertTicksBehind;
                _message = MultiplayerText.Format("ONI ONLINE — waiting for a player who is {0} ticks behind",
                        "ONI ONLINE — 正在等待落后 {0} 个模拟步的玩家", peerBehind.Value)
                    + (_alert
                        ? MultiplayerText.Format(".\nThe colony is held still until they catch up.",
                            "。\n殖民地已暂停，等待该玩家追上进度。")
                        : MultiplayerText.Format(".", "。"));
            }
        }

        private void OnGUI()
        {
            // This indicator has no input controls; Layout and mouse/key events
            // do not need to measure or update its native text a second time.
            if (Event.current.type != EventType.Repaint) return;
            if (string.IsNullOrEmpty(_message)) { _nativeLabels?.Hide(); return; }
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
            Color severity = _alert ? new Color(1f, 0.42f, 0.38f) : new Color(1f, 0.86f, 0.35f);
            if (_style.normal.textColor != severity) _style.normal.textColor = severity;
            float width = Mathf.Min(fontSize * 34f, Screen.width - 40f);
            if (_measuredMessage != _message || _measuredWidth != width || _measuredFontSize != fontSize)
            {
                _content.text = _message;
                int lines = 1;
                foreach (char character in _message) if (character == '\n') lines++;
                _measuredHeight = Mathf.Max(_style.CalcHeight(_content, width),
                    fontSize * (1.7f * lines + 1f));
                _measuredMessage = _message;
                _measuredWidth = width;
                _measuredFontSize = fontSize;
            }
            float height = _measuredHeight;
            // Below ONI's own resource bar, centred: the place a player already
            // looks when the colony stops responding.
            var area = new Rect(
                (Screen.width - width) / 2f, Screen.height * 0.06f, width, height);
            GUI.Box(area, GUIContent.none, _style);
            if (_nativeLabels == null) _nativeLabels = new NativeOverlayLabels(transform);
            _nativeLabels.BeginFrame();
            _nativeLabels.Draw("session-status", area, _message, _style.normal.textColor, fontSize, centered: true);
            _nativeLabels.EndFrame();
        }
    }
}
