using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Chat;
using PeterHan.PLib.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Local native UI for the room's independent chat channel.</summary>
    internal sealed partial class RoomChatOverlay : MonoBehaviour
    {
        private static RoomChatOverlay _instance;
        private readonly RoomChatHistory _history = new RoomChatHistory();
        private GameObject _launcher, _dialog, _historyLabel, _statusLabel, _sendButton;
        private TMP_InputField _input;
        private RoomChatInputGuard _guard;
        private float _nextRefresh;
        private bool _available, _readable, _warned, _chinese;
        private string _feedback;
        private readonly RoomChatPendingConfirmation _pending = new RoomChatPendingConfirmation();
        private Game _world;

        internal static void EnsureInstalled()
        {
            if (_instance != null) return;
            var host = new GameObject("ONI_Together_RoomChatController");
            DontDestroyOnLoad(host);
            _instance = host.AddComponent<RoomChatOverlay>();
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;
            try
            {
                // A scene transition retires the old input screen immediately.
                if (_world != Game.Instance)
                {
                    _pending.Clear();
                    _feedback = null;
                    Close();
                    if (_launcher != null) Destroy(_launcher);
                    _launcher = null;
                    _world = Game.Instance;
                }
                RoomChatReadResult result = RoomChatService.Read(_history.AfterSequence, 100, _history.RoomId);
                if (_pending.Synchronize(result)) _feedback = null;
                _available = result.Ok && result.Available && Game.Instance != null;
                _readable = result.Ok && result.RoomId != null && Game.Instance != null;
                if (!_readable)
                {
                    Close();
                    if (_launcher != null) _launcher.SetActive(false);
                    return;
                }
                EnsureLauncher();
                if (_launcher == null) return;
                _launcher.SetActive(true);
                bool changed = _history.Apply(result);
                // Drain a retained history in at most three bounded reads.
                for (int page = 0; result.HasMore && page < 2; page++)
                {
                    result = RoomChatService.Read(_history.AfterSequence, 100, _history.RoomId);
                    if (!result.Ok || result.RoomId == null) break;
                    changed |= _history.Apply(result);
                }
                if (_pending.TryReject(result.Requests, out string rejectedText, out string errorCode))
                {
                    _feedback = RoomChatPendingConfirmation.DescribeFailure(errorCode, true);
                    if (_input != null)
                        _input.SetTextWithoutNotify(RoomChatPendingConfirmation.RecoverDraft(_input.text, rejectedText));
                }
                else if (_pending.TryConfirm(_history, result.SelfSenderId))
                {
                    _feedback = "Message sent.";
                }
                bool chinese = MultiplayerText.IsChinese;
                if (changed || _chinese != chinese)
                {
                    _chinese = chinese;
                    SetLiteral(_historyLabel, _history.Render(chinese));
                    SetLiteral(_launcher, MultiplayerText.Get("ROOM CHAT"));
                }
                RefreshFeedback();
            }
            catch (Exception error)
            {
                _available = false;
                _readable = false;
                _pending.Clear();
                _feedback = null;
                Close();
                if (_launcher != null) _launcher.SetActive(false);
                if (!_warned)
                {
                    _warned = true;
                    ProductionLog.LogWarning("[room-chat] UI unavailable: " + error.Message);
                }
            }
        }

        private void EnsureLauncher()
        {
            if (_launcher != null || GameScreenManager.Instance == null) return;
            _launcher = new PButton("RoomChatOpen")
            {
                Text = MultiplayerText.Get("ROOM CHAT"),
                OnClick = _ => Open(),
                Margin = new RectOffset(16, 16, 8, 8),
            }.SetKleiBlueStyle().Build();
            _launcher.transform.SetParent(GameScreenManager.Instance.ssOverlayCanvas.transform, false);
            RectTransform rect = (RectTransform)_launcher.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0);
            rect.anchoredPosition = new Vector2(-20, 90);
            rect.sizeDelta = new Vector2(160, 42);
            SetLiteral(_launcher, MultiplayerText.Get("ROOM CHAT"));
        }

        private void Open()
        {
            if (_dialog != null) return;
            if (!_readable) return;
            _feedback = null;
            BuildDialog();
        }

        private void Send()
        {
            if (!_available) { RefreshFeedback(); return; }
            string text = _input?.text ?? string.Empty;
            RoomChatSendResult sent = RoomChatService.Send(text);
            if (sent.Ok)
            {
                _input.SetTextWithoutNotify(string.Empty);
                if (sent.Status == "queued") _pending.Queue(sent.RequestId, sent.RoomId, text);
                else _pending.Clear();
                _feedback = sent.Status == "queued" ? "Waiting for the host to confirm…" : "Message sent.";
            }
            else
            {
                _feedback = RoomChatPendingConfirmation.DescribeFailure(sent.ErrorCode, false);
            }
            RefreshFeedback();
            _nextRefresh = 0;
        }

        private void RefreshFeedback()
        {
            if (_dialog == null) return;
            SetLiteral(_statusLabel, _available ? MultiplayerText.Get(_feedback ?? "Chat is ready.")
                : MultiplayerText.Format("Connection is recovering. Previous messages remain available.",
                    "正在恢复连接，可查看之前的聊天记录。"));
            if (_sendButton != null) PButton.SetButtonEnabled(_sendButton, _available);
            if (_input != null) _input.interactable = _available;
        }

        private void Close()
        {
            GameObject current = _dialog;
            _dialog = null;
            _guard?.Retire();
            _guard = null;
            _input = null;
            _historyLabel = _statusLabel = _sendButton = null;
            if (current != null) current.GetComponent<KScreen>()?.Deactivate();
        }

        internal void DialogDestroyed()
        {
            _dialog = null;
            _guard?.Retire();
            _guard = null;
            _input = null;
            _historyLabel = _statusLabel = _sendButton = null;
        }

        private void OnDestroy()
        {
            Close();
            if (_launcher != null) Destroy(_launcher);
            if (_instance == this) _instance = null;
        }

        private static void SetLiteral(GameObject target, string value)
        {
            if (target == null) return;
            LocText label = target.GetComponentInChildren<LocText>(true);
            if (label == null) return;
            label.key = string.Empty;
            label.richText = false;
            label.SetText(value ?? string.Empty);
            if (target.transform is RectTransform rect) LayoutRebuilder.MarkLayoutForRebuild(rect);
        }
    }
}
