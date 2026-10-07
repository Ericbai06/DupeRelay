using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Presentation-only, bounded peer awareness. Never executes remote tools.</summary>
    internal sealed class PlayerPresenceOverlay : MonoBehaviour
    {
        private static PlayerPresenceOverlay _instance;
        private float _nextPublish;
        private IReadOnlyList<PlayerPresenceSnapshot> _peers = Array.Empty<PlayerPresenceSnapshot>();
        private sealed class PeerView
        {
            internal PlayerPresenceSnapshot Snapshot;
            internal readonly PlayerPresenceTextCache Text = new PlayerPresenceTextCache();
            internal string RowKey;
            internal string PointerKey;
            internal long SeenAction = -1;
            internal float ActionUntil;
            internal Color Color;
        }
        private readonly Dictionary<(bool, ulong), PeerView> _peerViews = new Dictionary<(bool, ulong), PeerView>();
        private readonly List<PeerView> _visiblePeers = new List<PeerView>();
        private static readonly Func<string, string> DescribeToolCached = DescribeTool;
        private string _title;
        private string _emptyText;
        private int _titlePeerCount = -1;
        private bool _titleCollapsed;
        private bool _textChinese;
        private Rect _blockerArea;
        private bool _blockerPositioned;
        private GUIStyle _label;
        private GUIStyle _button;
        private NativeOverlayLabels _nativeLabels;
        private Rect _panel;
        private bool _collapsed;
        private bool _live;
        private bool _warned;
        private Vector2 _scroll;
        private RectTransform _inputBlocker;

        internal static void EnsureInstalled()
        {
            if (_instance != null) return;
            var host = new GameObject("ONI_Together_PlayerPresence");
            DontDestroyOnLoad(host);
            _instance = host.AddComponent<PlayerPresenceOverlay>();
        }

        private void Update()
        {
            try
            {
                if (Time.unscaledTime < _nextPublish) { UpdateInputBlocker(); return; }
                _nextPublish = Time.unscaledTime + 0.2f;
                _live = MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(out RuntimeSessionStatus status)
                    && status != null && status.IsLive && Game.Instance != null
                    && CameraController.Instance?.baseCamera != null;
                UpdateInputBlocker();
                if (!_live)
                {
                    _nativeLabels?.Hide();
                    _peers = Array.Empty<PlayerPresenceSnapshot>();
                    _peerViews.Clear();
                    _visiblePeers.Clear();
                    return;
                }
                _peers = PlayerPresenceService.ReadRemote();
                _visiblePeers.Clear();
                foreach (PlayerPresenceSnapshot peer in _peers)
                {
                    var identity = (peer.IsHost, peer.ActorId);
                    if (!_peerViews.TryGetValue(identity, out PeerView view))
                    {
                        string key = (peer.IsHost ? "host:" : "peer:") + peer.ActorId;
                        view = new PeerView { RowKey = "row:" + key, PointerKey = "pointer:" + key, Color = PeerColor(peer) };
                        _peerViews.Add(identity, view);
                    }
                    view.Snapshot = peer;
                    if (view.SeenAction != peer.ActionSequence)
                    {
                        view.SeenAction = peer.ActionSequence;
                        if (peer.ActionSequence > 0) view.ActionUntil = Time.unscaledTime + 5f;
                    }
                    _visiblePeers.Add(view);
                }
                Camera camera = CameraController.Instance.baseCamera;
                Vector3 center = camera.transform.position;
                Vector3 cursor = camera.ScreenToWorldPoint(Input.mousePosition);
                InterfaceTool tool = PlayerController.Instance?.ActiveTool;
                bool inWorld = (UnityEngine.EventSystems.EventSystem.current == null || !UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
                    && !_panel.Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y))
                    && Grid.IsValidCell(Grid.PosToCell(cursor));
                DragTool drag = tool as DragTool;
                bool dragging = inWorld && drag != null && drag.Dragging;
                Vector3 start = dragging ? drag.downPos : cursor;
                string name = string.Empty;
                foreach (RuntimeSessionPlayerStatus player in status.Players)
                    if (player.IsLocal) { name = player.DisplayName; break; }
                // A hidden pointer uses an explicit empty tool and camera position;
                // the receiver still exposes the camera jump but draws no pointer.
                PlayerPresenceService.Publish(new PlayerPresenceSnapshot(
                    ClusterManager.Instance.activeWorldId, center.x, center.y,
                    cursor.x, cursor.y, dragging, start.x, start.y, cursor.x, cursor.y,
                    inWorld && tool != null ? tool.GetType().Name : string.Empty, name));
            }
            catch (Exception error)
            {
                _live = false;
                _nativeLabels?.Hide();
                if (_inputBlocker != null) _inputBlocker.gameObject.SetActive(false);
                if (!_warned)
                {
                    _warned = true;
                    Diagnostics.ProductionLog.LogWarning("[presence] overlay unavailable: " + error.Message);
                }
            }
        }

        // IMGUI draws this overlay, while the game routes tool clicks through
        // Unity UI. A matching transparent raycast surface keeps a roster click
        // from also placing a building or issuing a dig in the world beneath it.
        private void UpdateInputBlocker()
        {
            if (_inputBlocker == null)
            {
                var canvasObject = new GameObject("PresenceInputSurface", typeof(Canvas),
                    typeof(UnityEngine.UI.GraphicRaycaster));
                canvasObject.transform.SetParent(transform, false);
                var canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 10;
                var blocker = new GameObject("PresenceHitArea", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                blocker.transform.SetParent(canvasObject.transform, false);
                _inputBlocker = blocker.GetComponent<RectTransform>();
                _inputBlocker.anchorMin = _inputBlocker.anchorMax = new Vector2(0, 1);
                _inputBlocker.pivot = new Vector2(0, 1);
                blocker.GetComponent<UnityEngine.UI.Image>().color = Color.clear;
            }
            if (_inputBlocker.gameObject.activeSelf != _live) _inputBlocker.gameObject.SetActive(_live);
            if (!_blockerPositioned || _blockerArea != _panel)
            {
                _inputBlocker.anchoredPosition = new Vector2(_panel.x, -_panel.y);
                _inputBlocker.sizeDelta = _panel.size;
                _blockerArea = _panel;
                _blockerPositioned = true;
            }
        }

        private void OnGUI()
        {
            if (!_live) return;
            EnsureStyles();
            bool repaint = Event.current.type == EventType.Repaint;
            if (repaint)
            {
                if (_nativeLabels == null) _nativeLabels = new NativeOverlayLabels(transform);
                _nativeLabels.BeginFrame();
                RefreshText();
            }
            float scale = Mathf.Clamp(Screen.height / 900f, 1f, 2.5f);
            float width = Mathf.Min(320f * scale, Screen.width - 24f);
            float row = 44f * scale;
            float height = _collapsed ? row : Mathf.Min(row * (2 + _visiblePeers.Count), Screen.height * 0.45f);
            _panel = new Rect(12f * scale, Screen.height * 0.18f, width, height);
            GUI.Box(_panel, GUIContent.none);
            Rect titleArea = new Rect(_panel.x + 6, _panel.y + 3, width - 12, row - 6);
            if (repaint) _nativeLabels.Draw("title", titleArea, _title, Color.white, _button.fontSize);
            if (GUI.Button(titleArea, GUIContent.none, _button)) _collapsed = !_collapsed;
            if (!_collapsed)
            {
                Rect body = new Rect(_panel.x + 6, _panel.y + row, width - 12, height - row - 3);
                _scroll = GUI.BeginScrollView(body, _scroll,
                    new Rect(0, 0, body.width - 20, row * Math.Max(1, _visiblePeers.Count)));
                for (int index = 0; index < _visiblePeers.Count; index++)
                {
                    PeerView view = _visiblePeers[index];
                    PlayerPresenceSnapshot peer = view.Snapshot;
                    Rect peerArea = new Rect(body.x, body.y + row * index - _scroll.y, body.width - 22, row - 4);
                    if (repaint) _nativeLabels.Draw(view.RowKey, peerArea, view.Text.Row, view.Color, _button.fontSize, body);
                    if (GUI.Button(new Rect(0, row * index, body.width - 22, row - 4), GUIContent.none, _button))
                        JumpTo(peer);
                }
                if (repaint && _visiblePeers.Count == 0)
                    _nativeLabels.Draw("empty", new Rect(body.x + 4, body.y + 2, body.width - 24, row),
                        _emptyText, Color.white, _label.fontSize, body);
                GUI.EndScrollView();
            }
            if (repaint)
            {
                foreach (PeerView view in _visiblePeers) DrawPointer(view, scale);
                _nativeLabels.EndFrame();
            }
        }

        private void RefreshText()
        {
            bool chinese = MultiplayerText.IsChinese;
            if (_title == null || _titlePeerCount != _visiblePeers.Count || _titleCollapsed != _collapsed || _textChinese != chinese)
            {
                _title = MultiplayerText.Format("TEAMMATES ({0})  {1}", "队友（{0}）  {1}",
                    _visiblePeers.Count, _collapsed ? "+" : "−");
                _emptyText = MultiplayerText.Get("Waiting for teammate location…");
                _titlePeerCount = _visiblePeers.Count;
                _titleCollapsed = _collapsed;
                _textChinese = chinese;
            }
            foreach (PeerView view in _visiblePeers)
                view.Text.Update(view.Snapshot, !string.IsNullOrEmpty(view.Snapshot.LastAction)
                    && Time.unscaledTime < view.ActionUntil, chinese, DescribeToolCached);
        }

        private void DrawPointer(PeerView view, float scale)
        {
            PlayerPresenceSnapshot peer = view.Snapshot;
            if (peer.WorldId != ClusterManager.Instance.activeWorldId || string.IsNullOrEmpty(peer.ActiveTool)) return;
            Camera camera = CameraController.Instance.baseCamera;
            Vector3 screen = camera.WorldToScreenPoint(new Vector3(peer.CursorX, peer.CursorY, 0));
            if (screen.z <= 0 || screen.x < 0 || screen.x > Screen.width || screen.y < 0 || screen.y > Screen.height) return;
            Vector2 point = new Vector2(screen.x, Screen.height - screen.y);
            Color old = GUI.color;
            GUI.color = view.Color;
            float size = 7f * scale;
            GUI.DrawTexture(new Rect(point.x - size, point.y - 1, size * 2, 2), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(point.x - 1, point.y - size, 2, size * 2), Texture2D.whiteTexture);
            if (peer.Dragging)
            {
                Vector3 from = camera.WorldToScreenPoint(new Vector3(peer.DragStartX, peer.DragStartY, 0));
                Vector3 to = camera.WorldToScreenPoint(new Vector3(peer.DragEndX, peer.DragEndY, 0));
                Rect rect = Rect.MinMaxRect(Mathf.Min(from.x, to.x), Screen.height - Mathf.Max(from.y, to.y),
                    Mathf.Max(from.x, to.x), Screen.height - Mathf.Min(from.y, to.y));
                GUI.DrawTexture(new Rect(rect.x, rect.y, Math.Max(2, rect.width), 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(rect.x, rect.yMax, Math.Max(2, rect.width), 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(rect.x, rect.y, 2, Math.Max(2, rect.height)), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(rect.xMax, rect.y, 2, Math.Max(2, rect.height)), Texture2D.whiteTexture);
            }
            GUI.color = old;
            Rect captionArea = new Rect(Mathf.Clamp(point.x + 10, 0, Screen.width - 290 * scale),
                Mathf.Clamp(point.y + 10, 0, Screen.height - 58 * scale), 290 * scale, 58 * scale);
            GUI.Box(captionArea, GUIContent.none, _label);
            _nativeLabels.Draw(view.PointerKey, captionArea, view.Text.Caption, view.Color, _label.fontSize);
        }

        private static void JumpTo(PlayerPresenceSnapshot peer)
        {
            CameraController controller = CameraController.Instance;
            Vector3 target = new Vector3(peer.CameraX, peer.CameraY, -100f);
            int cell = Grid.PosToCell(target);
            if (controller == null || !Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != peer.WorldId) return;
            controller.SetTargetPos(target, controller.OrthographicSize, false);
        }

        private void EnsureStyles()
        {
            int size = Mathf.RoundToInt(Mathf.Clamp(Screen.height / 60f, 14f, 30f));
            if (_label != null && _label.fontSize == size) return;
            _label = new GUIStyle(GUI.skin.box) { fontSize = size, richText = false,
                alignment = TextAnchor.MiddleLeft, wordWrap = true, padding = new RectOffset(8, 8, 3, 3) };
            _button = new GUIStyle(GUI.skin.button) { fontSize = size, richText = false,
                alignment = TextAnchor.MiddleLeft, wordWrap = true };
        }

        private static Color PeerColor(PlayerPresenceSnapshot peer)
            => Color.HSVToRGB(peer.IsHost ? 0.08f : (peer.ActorId % 17) / 17f, 0.38f, 1f);

        internal static string DescribeTool(string value)
        {
            if (string.IsNullOrEmpty(value)) return MultiplayerText.Get("Viewing colony");
            string lower = value.ToLowerInvariant();
            string label = lower.Contains("deconstruct") ? "Deconstruct"
                : lower.Contains("build") ? "Build"
                : lower.Contains("dig") ? "Dig"
                : lower.Contains("cancel") ? "Cancel orders"
                : lower.Contains("priorit") ? "Priority"
                : lower.Contains("sweep") || lower.Contains("clear") ? "Sweep"
                : lower.Contains("mop") ? "Mop"
                : lower.Contains("harvest") ? "Harvest"
                : lower.Contains("attack") ? "Attack"
                : lower.Contains("capture") ? "Capture"
                : lower.Contains("move") ? "Move"
                : lower.Contains("select") ? "Select"
                : lower.Contains("speed") ? "Game speed"
                : lower.Contains("pause") ? "Pause"
                : value;
            return MultiplayerText.Get(label);
        }
    }
}
