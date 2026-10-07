using PeterHan.PLib.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal sealed partial class RoomChatOverlay
    {
        private void BuildDialog()
        {
            var dialog = new PDialog("ONI_TogetherRoomChat")
            {
                Title = MultiplayerText.Get("ROOM CHAT"),
                Size = new Vector2(600, 460),
                MaxSize = new Vector2(600, 580),
                SortKey = 250,
                DialogClosed = _ => DialogDestroyed(),
            };
            dialog.Body.Direction = PanelDirection.Vertical;
            dialog.Body.Alignment = TextAnchor.UpperLeft;
            dialog.Body.Spacing = 10;
            dialog.Body.Margin = new RectOffset(12, 12, 8, 8);
            var history = new PLabel("RoomChatMessages")
            {
                Text = _history.Render(MultiplayerText.IsChinese),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.UpperLeft,
                FlexSize = Vector2.right,
                Margin = new RectOffset(8, 8, 8, 8),
            }.AddOnRealize(realized =>
            {
                _historyLabel = realized;
                SetLiteral(realized, _history.Render(MultiplayerText.IsChinese));
                var layout = realized.GetComponent<LayoutElement>() ?? realized.AddComponent<LayoutElement>();
                layout.minWidth = layout.preferredWidth = 540;
                LocText text = realized.GetComponentInChildren<LocText>(true);
                if (text != null) text.textWrappingMode = TextWrappingModes.Normal;
            });
            dialog.Body.AddChild(new PScrollPane("RoomChatHistoryScroll")
            {
                Child = history,
                ScrollVertical = true,
                AlwaysShowVertical = true,
                TrackSize = 12,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized =>
            {
                var layout = realized.GetComponent<LayoutElement>() ?? realized.AddComponent<LayoutElement>();
                layout.minHeight = layout.preferredHeight = 290;
                layout.flexibleHeight = 0;
            }));
            dialog.Body.AddChild(new PTextField("RoomChatInput")
            {
                Type = PTextField.FieldType.Text,
                MaxLength = 1024,
                MinWidth = 540,
                FlexSize = Vector2.right,
                PlaceholderText = MultiplayerText.Get("Write a message…"),
                TextAlignment = TextAlignmentOptions.Left,
            }.AddOnRealize(realized =>
            {
                _input = realized.GetComponent<TMP_InputField>();
                if (_input != null)
                {
                    _input.richText = false;
                    _input.textComponent.richText = false;
                    _input.characterLimit = 1024;
                }
            }));
            dialog.Body.AddChild(new PPanel("RoomChatActions")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("RoomChatStatus")
            {
                Text = MultiplayerText.Get("Chat is ready."),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => _statusLabel = realized))
            .AddChild(new PButton("RoomChatSend")
            {
                Text = MultiplayerText.Get("SEND MESSAGE"),
                OnClick = _ => Send(),
                Margin = new RectOffset(16, 16, 8, 8),
            }.SetKleiPinkStyle().AddOnRealize(realized => _sendButton = realized)));
            dialog.AddButton("close", MultiplayerText.Get("CLOSE CHAT"), null, PUITuning.Colors.ButtonBlueStyle);
            dialog.AddOnRealize(realized =>
            {
                _dialog = realized;
                realized.GetComponent<KScreen>().SetIsEditing(true);
                var backdrop = new GameObject("RoomChatInputBackdrop", typeof(RectTransform), typeof(Image));
                backdrop.transform.SetParent(realized.transform, false);
                backdrop.transform.SetAsFirstSibling();
                var area = (RectTransform)backdrop.transform;
                area.anchorMin = area.anchorMax = area.pivot = new Vector2(0.5f, 0.5f);
                area.sizeDelta = new Vector2(Screen.width * 2, Screen.height * 2);
                backdrop.GetComponent<Image>().color = new Color(0, 0, 0, 0.15f);
                backdrop.GetComponent<Image>().raycastTarget = true;
                _guard = backdrop.AddComponent<RoomChatInputGuard>();
                _guard.Bind(Close);
                _guard.Activate();
                realized.AddComponent<RoomChatDialogLifetime>().Owner = this;
            });
            dialog.Show();
            RefreshFeedback();
        }
    }

    internal sealed class RoomChatDialogLifetime : MonoBehaviour
    {
        internal RoomChatOverlay Owner;
        private void OnDestroy() => Owner?.DialogDestroyed();
    }
}
