using System;
using PeterHan.PLib.UI;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>
    /// The one question a password-protected invite asks, on a page of its
    /// own.
    /// </summary>
    /// <remarks>
    /// An invited player arrives here from a single click in Steam's overlay
    /// and has exactly one thing to answer. Sending them to the full join page
    /// instead -- lobby browser, lobby code box, direct-connect address, and
    /// the password box somewhere among them -- makes them find the one
    /// control that applies out of three channels that do not.
    ///
    /// It is a separate dialog rather than a third state of the lobby page
    /// because an invite arrives unsolicited: it can land while the player is
    /// on the main menu with nothing open, and rebuilding the lobby page
    /// around it would throw away a host setup they were part-way through.
    /// </remarks>
    internal sealed class SteamInvitePromptDialog
    {
        private const string DialogName = "ONI_TogetherInvitePrompt";
        private const string JoinKey = "join";
        private const string CancelKey = "cancel";
        private const float ContentWidth = 400f;
        private const float FailureInset = 10f;
        private const int TextLayoutPriority = 10;

        private static SteamInvitePromptDialog _open;

        private readonly string _invitation;
        private readonly string _failure;
        private readonly Action<string> _onJoin;
        private readonly System.Action _onCancel;
        private string _password = string.Empty;

        private SteamInvitePromptDialog(
            string invitation,
            string failure,
            Action<string> onJoin,
            System.Action onCancel)
        {
            _invitation = invitation ?? string.Empty;
            _failure = failure ?? string.Empty;
            _onJoin = onJoin ?? throw new ArgumentNullException(nameof(onJoin));
            _onCancel = onCancel
                ?? throw new ArgumentNullException(nameof(onCancel));
        }

        /// <summary>
        /// Asks for the invited lobby's password. A non-empty
        /// <paramref name="failure"/> is the previous attempt's refusal, shown
        /// above the box so a mistyped password is a retry rather than a dead
        /// end.
        /// </summary>
        internal static void Show(
            string invitation,
            string failure,
            Action<string> onJoin,
            System.Action onCancel)
        {
            // A second prompt for the same invite would leave two boxes and
            // two JOIN buttons feeding one join.
            Close();
            _open = new SteamInvitePromptDialog(
                invitation, failure, onJoin, onCancel);
            _open.Build();
        }

        /// <summary>Takes the prompt down without answering it.</summary>
        internal static void Close()
        {
            SteamInvitePromptDialog current = _open;
            _open = null;
            current?.Retire();
        }

        private GameObject _root;

        private void Retire()
        {
            GameObject root = _root;
            _root = null;
            if (root == null) return;
            KScreen screen = root.GetComponent<KScreen>();
            if (screen != null) screen.Deactivate();
        }

        private void Build()
        {
            var dialog = new PDialog(DialogName)
            {
                Title = MultiplayerText.Get("COLONY INVITE"),
                Size = new Vector2(460.0f, 0.0f),
                MaxSize = new Vector2(460.0f, 400.0f),
                // Above the lobby page, which may be open behind it.
                SortKey = 240.0f,
                DialogClosed = Answer,
            };
            dialog.AddOnRealize(realized => _root = realized);
            dialog.AddButton(
                JoinKey, MultiplayerText.Get("JOIN"), null, PUITuning.Colors.ButtonPinkStyle);
            dialog.AddButton(
                CancelKey, MultiplayerText.Get("CANCEL"), null, PUITuning.Colors.ButtonBlueStyle);
            dialog.Body.Direction = PanelDirection.Vertical;
            dialog.Body.Alignment = TextAnchor.UpperLeft;
            dialog.Body.Spacing = 8;
            dialog.Body.Margin = new RectOffset(20, 20, 16, 16);
            AddDescription(dialog.Body);
            AddPasswordRow(dialog.Body);
            dialog.Show();
        }

        private void AddDescription(PPanel body)
        {
            body.AddChild(new PLabel("Invitation")
            {
                Text = _invitation,
                TextStyle = PUITuning.Fonts.UILightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => ConstrainText(realized, 0f)));
            if (_failure.Length != 0)
            {
                body.AddChild(new PLabel("Failure")
                {
                    Text = MultiplayerText.Get(_failure),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    BackColor = LobbyTheme.InviteFill,
                    Margin = new RectOffset(10, 10, 7, 7),
                    FlexSize = Vector2.right,
                }.AddOnRealize(realized => ConstrainText(realized, FailureInset)));
            }
            body.AddChild(new PLabel("Prompt")
            {
                Text = MultiplayerText.Get("This colony is password protected."),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            });
        }

        private void AddPasswordRow(PPanel body)
        {
            body.AddChild(new PPanel("PasswordRow")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                BackColor = LobbyTheme.Inset,
                Margin = new RectOffset(10, 10, 8, 8),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("PasswordLabel")
            {
                Text = MultiplayerText.Get("Password"),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
            })
            .AddChild(new PTextField("PasswordValue")
            {
                Text = _password,
                Type = PTextField.FieldType.Text,
                TextAlignment = TMPro.TextAlignmentOptions.Left,
                MinWidth = 240,
                FlexSize = Vector2.right,
                OnTextChanged = (_, text) => _password = text,
            }));
        }

        private static void ConstrainText(GameObject realized, float inset)
        {
            LocText text = realized.GetComponentInChildren<LocText>();
            // PLib has already locked the label at its unwrapped natural
            // width. Retire that layout before assigning the wrapped bounds.
            realized.GetComponent<RelativeLayoutGroup>().enabled = false;
            text.textWrappingMode = TMPro.TextWrappingModes.Normal;
            text.richText = false;
            text.overflowMode = TMPro.TextOverflowModes.Overflow;
            float width = ContentWidth - inset - inset;
            Vector2 measured = text.GetPreferredValues(
                text.text, width, float.PositiveInfinity);
            var layout = realized.AddComponent<UnityEngine.UI.LayoutElement>();
            layout.layoutPriority = TextLayoutPriority;
            layout.minWidth = layout.preferredWidth = ContentWidth;
            layout.flexibleWidth = 0f;
            layout.minHeight = layout.preferredHeight = measured.y + inset + inset;
            layout.flexibleHeight = 0f;
            RectTransform rect = text.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        /// <summary>
        /// Anything that is not the JOIN button is a decline, including the
        /// title bar's close and the escape key: a prompt dismissed without an
        /// answer must not leave a join half-begun.
        /// </summary>
        private void Answer(string key)
        {
            _root = null;
            if (!ReferenceEquals(_open, this)) return;
            _open = null;
            if (string.Equals(key, JoinKey, StringComparison.Ordinal))
            {
                _onJoin(_password);
                return;
            }
            _onCancel();
        }
    }
}
