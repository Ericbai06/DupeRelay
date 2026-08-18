using System;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using PeterHan.PLib.UI;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>
    /// The lobby's visual composition, kept apart from its behaviour.
    /// </summary>
    /// <remarks>
    /// Split out because the two change for unrelated reasons: layout moves
    /// when the design does, and the other half moves when session activation
    /// does. Keeping them in one file made every restyle a diff against the
    /// session logic, which is how the first pass ended up with pink on the
    /// wrong controls and every label centred -- nobody could see the styling
    /// for the plumbing.
    /// </remarks>
    internal sealed partial class MultiplayerLobbyDialog
    {
        private const int RowHeight = 34;
        private const int SaveListViewportHeight = 204;

        /// <summary>
        /// The state line: a lamp, what is happening, and what to do next.
        /// </summary>
        /// <remarks>
        /// Two lines rather than one. "Not connected." says the state but not
        /// the next move, and a dialog whose whole purpose is to get the player
        /// into a session should not make them infer that.
        /// </remarks>
        private IUIComponent BuildStatusPanel()
            => new PPanel("StatusPanel")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                BackColor = LobbyTheme.Inset,
                Margin = new RectOffset(12, 12, 10, 10),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("StatusDot")
            {
                Text = "●",
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleCenter,
            }.AddOnRealize(realized => _statusDot = realized))
            .AddChild(new PPanel("StatusLines")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 2,
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("StatusText")
            {
                Text = _status,
                TextStyle = PUITuning.Fonts.UILightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => _statusLabel = realized))
            .AddChild(new PLabel("StatusHint")
            {
                Text = _hint,
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => _hintLabel = realized)));

        /// <summary>
        /// A section: a tinted heading tag, a sentence of purpose, then body.
        /// </summary>
        private static IUIComponent BuildSection(
            string heading, string purpose, Sprite icon, IUIComponent body)
            => new PPanel("Section" + heading)
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 6,
                Margin = new RectOffset(0, 0, 8, 4),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("Tag")
            {
                Text = heading,
                Sprite = icon,
                // Without SpriteSize the sprite draws at its source
                // resolution: the rocket came in ~800px tall and swallowed
                // the whole section. PLib does not constrain it for you.
                SpriteSize = new Vector2(22.0f, 22.0f),
                SpritePosition = TextAnchor.MiddleLeft,
                TextStyle = PUITuning.Fonts.UILightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                BackColor = LobbyTheme.HeadingTag,
                Margin = new RectOffset(10, 14, 4, 4),
            })
            .AddChild(new PLabel("Purpose")
            {
                Text = purpose,
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                Margin = new RectOffset(4, 4, 0, 2),
                FlexSize = Vector2.right,
            })
            .AddChild(body);

        /// <summary>
        /// One save: name on the left, cycle on the right, a star for the
        /// current pick. The cycle is right-aligned so the numbers form a
        /// column the eye can scan instead of floating after each name.
        /// </summary>
        private IUIComponent BuildSaveRow(SaveArtifactSummary artifact)
        {
            string id = artifact.ArtifactId;
            // A colony the current DLC configuration cannot open still shows,
            // the way the game's own load screen shows it: visible, greyed,
            // and saying what to change. Hiding it would read as a lost save.
            bool hostable = artifact.IsHostable;
            var row = new PPanel("Save_" + id)
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 6,
                BackColor = hostable
                    ? LobbyTheme.RowFill
                    : LobbyTheme.RowFillBlocked,
                Margin = new RectOffset(10, 10, 5, 5),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("Name")
            {
                Text = artifact.DisplayName,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            })
            .AddChild(new PLabel("Cycle")
            {
                Text = hostable
                    ? "cycle " + artifact.Cycle
                    : artifact.HostBlockReason,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            });
            if (!hostable)
                return row.AddOnRealize(realized => _rows[id] = realized);
            return row
                .AddChild(new PLabel("Star")
                {
                    Text = "\u2606",
                    TextStyle = PUITuning.Fonts.TextDarkStyle,
                    TextAlignment = TextAnchor.MiddleCenter,
                }.AddOnRealize(realized => _stars[id] = realized))
                .AddOnRealize(realized => MakeRowClickable(realized, id));
        }

        private IUIComponent BuildAdvancedSettings()
            => new PPanel("AdvancedSettings")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 10,
                BackColor = LobbyTheme.Inset,
                Margin = new RectOffset(10, 10, 8, 8),
                FlexSize = Vector2.right,
            }
            .AddChild(BuildField(
                "Bind", _bindAddress, 240, PTextField.FieldType.Text,
                text => _bindAddress = text, flex: true))
            .AddChild(BuildField(
                "Port", _bindPort, 80, PTextField.FieldType.Integer,
                text => _bindPort = text, flex: false))
            // Empty means an open lobby, which is a password, not the absence
            // of one: joiners who leave their own box empty match it and
            // joiners who type something do not.
            .AddChild(BuildField(
                "Password", _hostPassword, 140, PTextField.FieldType.Text,
                text => _hostPassword = text, flex: false))
            .AddOnRealize(realized =>
            {
                _advancedSettingsPanel = realized;
                realized.SetActive(_advancedSettingsExpanded);
            });

        private void ToggleAdvancedSettings()
        {
            _advancedSettingsExpanded = !_advancedSettingsExpanded;
            if (_advancedSettingsPanel == null) return;
            _advancedSettingsPanel.SetActive(_advancedSettingsExpanded);
            PUIUtils.ForceLayoutRebuild(
                _advancedSettingsPanel.transform.parent.gameObject);
        }

        private static IUIComponent BuildPlayerRow(
            RuntimeSessionPlayerStatus player)
        {
            string role = player.IsHost ? "HOST" : player.IsLocal ? "YOU" : "PLAYER";
            string latency = player.LatencyMs.HasValue
                ? player.LatencyMs.Value + " ms"
                : "—";
            return new PPanel("PlayerRow")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                BackColor = LobbyTheme.RowFill,
                Margin = new RectOffset(10, 10, 6, 6),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("PlayerName")
            {
                Text = player.DisplayName,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            })
            .AddChild(new PLabel("PlayerRole")
            {
                Text = role + "  " + player.ConnectionState,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            })
            .AddChild(new PLabel("PlayerLatency")
            {
                Text = latency,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            });
        }

        /// <summary>
        /// Turns a laid-out row panel into a button.
        /// </summary>
        /// <remarks>
        /// The row needs three independently aligned columns *and* one click
        /// target over all of them. PButton is a text component and takes no
        /// children, so it cannot do the columns; TMP `pos` tags were tried
        /// instead and rendered the name and the cycle on top of each other,
        /// because the tag positions against a line width the layout has not
        /// resolved yet. A panel gets the columns from the layout system, and
        /// the click comes from a Button added once the panel is real -- its
        /// BackColor image is already a raycast target.
        /// </remarks>
        private void MakeRowClickable(GameObject realized, string artifactId)
        {
            if (realized == null) return;
            _rows[artifactId] = realized;
            var button = realized.AddComponent<UnityEngine.UI.Button>();
            var image = realized.GetComponent<UnityEngine.UI.Image>();
            if (image != null)
            {
                image.raycastTarget = true;
                button.targetGraphic = image;
                var colors = button.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1.0f);
                colors.pressedColor = new Color(0.88f, 0.88f, 0.88f, 1.0f);
                button.colors = colors;
            }
            button.onClick.AddListener(() => SelectArtifact(artifactId));
        }

        private IUIComponent BuildSessionActions(bool host)
        {
            var actions = new PPanel("SessionActions")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                Margin = new RectOffset(0, 0, 4, 0),
                FlexSize = Vector2.right,
            };
            if (host && SteamLobby.InLobby)
            {
                actions.AddChild(BuildInviteFriendsButton(
                    "InviteFriendsLive", remember: false));
            }
            return actions.AddChild(new PButton("Leave")
            {
                Text = host ? "STOP HOSTING" : "LEAVE SESSION",
                Color = LobbyTheme.Quiet,
                OnClick = _ => LeaveSession(),
                Margin = new RectOffset(18, 18, 6, 6),
            });
        }

        private IUIComponent BuildInviteFriendsButton(
            string name,
            bool remember)
        {
            var button = new PButton(name)
            {
                Text = "INVITE FRIENDS",
                Sprite = LobbyTheme.Icon("icon_steam", "steam"),
                Color = LobbyTheme.Quiet,
                OnClick = _ => InviteFriends(),
                Margin = new RectOffset(14, 18, 6, 6),
            };
            if (!remember) return button;
            return button.AddOnRealize(realized =>
            {
                _inviteFriendsButton = realized;
                PButton.SetButtonEnabled(realized, SteamLobby.InLobby);
            });
        }

        /// <summary>A labelled field, label left, value left inside the box.</summary>
        private static IUIComponent BuildField(
            string label,
            string value,
            int width,
            PTextField.FieldType type,
            Action<string> onChanged,
            bool flex)
            => new PPanel("Field" + label)
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 6,
                FlexSize = flex ? Vector2.right : Vector2.zero,
            }
            .AddChild(new PLabel("Label" + label)
            {
                Text = label,
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
            })
            .AddChild(new PTextField("Value" + label)
            {
                Text = value,
                // Standard rather than Alphanumeric: the latter strips '.',
                // '-' and ':', which makes both IPv4 and any Tailscale
                // MagicDNS name impossible to type.
                Type = type,
                TextAlignment = TMPro.TextAlignmentOptions.Left,
                MinWidth = width,
                FlexSize = flex ? Vector2.right : Vector2.zero,
                OnTextChanged = (_, text) => onChanged(text),
            });

        /// <summary>
        /// An action pair: the primary in Klei pink, the alternate route quiet.
        /// </summary>
        private static IUIComponent BuildActions(
            string primaryText,
            System.Action primary,
            string secondaryText,
            System.Action secondary,
            Sprite secondaryIcon)
            => new PPanel("Actions" + primaryText)
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                Margin = new RectOffset(0, 0, 4, 0),
                FlexSize = Vector2.right,
            }
            .AddChild(new PButton("Primary")
            {
                Text = primaryText,
                OnClick = _ => primary(),
                Margin = new RectOffset(22, 22, 6, 6),
            }.SetKleiPinkStyle())
            .AddChild(new PButton("Secondary")
            {
                Text = secondaryText,
                Sprite = secondaryIcon,
                Color = LobbyTheme.Quiet,
                OnClick = _ => secondary(),
                Margin = new RectOffset(14, 18, 6, 6),
            });
    }
}
