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
        private const int SaveListViewportHeight = 136;

        /// <summary>
        /// How much of a page is on screen at once.
        /// </summary>
        /// <remarks>
        /// The page scrolls rather than the dialog growing to fit it. Sized in
        /// arithmetic the layout system does not have to agree with: the first
        /// build let the dialog take whatever height its content wanted, and
        /// on a 1056-point-tall game window that put the title bar above the
        /// top edge and the CLOSE button below the bottom one. The join page is
        /// the taller of the two, so a bound that only the host page had to
        /// satisfy would have failed the moment anyone switched tabs.
        /// </remarks>
        private const int PageViewportHeight = 470;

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
                Spacing = 10,
                BackColor = LobbyTheme.Inset,
                Margin = new RectOffset(14, 14, 10, 10),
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
                Text = MultiplayerText.Get(_status),
                TextStyle = PUITuning.Fonts.UILightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => _statusLabel = realized))
            .AddChild(new PLabel("StatusHint")
            {
                Text = MultiplayerText.Get(_hint),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => _hintLabel = realized)));

        /// <summary>
        /// Two equal tabs. The active one is Klei pink; switching swaps the
        /// visible page in place rather than rebuilding the dialog, so typed
        /// fields survive a look at the other tab.
        /// </summary>
        private IUIComponent BuildTabBar()
            => new PPanel("TabBar")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleCenter,
                Spacing = 8,
                Margin = new RectOffset(0, 0, 2, 2),
                FlexSize = Vector2.right,
            }
            .AddChild(new PButton("HostTab")
            {
                Text = MultiplayerText.Get("HOST A COLONY"),
                Sprite = LobbyTheme.Icon("icon_category_rocketry", "icon_rocket", "rocket"),
                SpriteSize = new Vector2(20.0f, 20.0f),
                Color = LobbyTheme.Quiet,
                OnClick = _ => SwitchTab(LobbyTab.Host),
                Margin = new RectOffset(24, 24, 8, 8),
                FlexSize = Vector2.right,
            }.AddOnRealize(realized =>
            {
                _hostTabButton = realized;
                StyleTabButton(realized, _activeTab == LobbyTab.Host);
            }))
            .AddChild(new PButton("JoinTab")
            {
                Text = MultiplayerText.Get("JOIN A COLONY"),
                Sprite = LobbyTheme.Icon("icon_world", "icon_category_planets", "world"),
                SpriteSize = new Vector2(20.0f, 20.0f),
                Color = LobbyTheme.Quiet,
                OnClick = _ => SwitchTab(LobbyTab.Join),
                Margin = new RectOffset(24, 24, 8, 8),
                FlexSize = Vector2.right,
            }.AddOnRealize(realized =>
            {
                _joinTabButton = realized;
                StyleTabButton(realized, _activeTab == LobbyTab.Join);
            }));

        /// <summary>
        /// A card: a full-width tinted heading, a sentence of purpose, then
        /// its body, all inside one inset so the card reads as one thing.
        /// </summary>
        private static IUIComponent BuildCard(
            string heading, string purpose, IUIComponent body)
        {
            var card = new PPanel("Card" + heading)
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 6,
                BackColor = LobbyTheme.CardFill,
                Margin = new RectOffset(12, 12, 10, 12),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("Heading")
            {
                Text = MultiplayerText.Get(heading),
                TextStyle = PUITuning.Fonts.UILightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            });
            if (!string.IsNullOrEmpty(purpose))
            {
                card.AddChild(new PLabel("Purpose")
                {
                    Text = MultiplayerText.Get(purpose),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    FlexSize = Vector2.right,
                });
            }
            return card.AddChild(body);
        }

        /// <summary>
        /// Both pages inside one bounded viewport. Only one is ever active, so
        /// what scrolls is whichever tab is showing.
        /// </summary>
        private IUIComponent BuildPages()
            => new PScrollPane("PageScroll")
            {
                Child = new PPanel("Pages")
                {
                    Direction = PanelDirection.Vertical,
                    Alignment = TextAnchor.UpperLeft,
                    Spacing = 0,
                    FlexSize = Vector2.right,
                }
                .AddChild(BuildHostSection())
                .AddChild(BuildJoinSection()),
                ScrollVertical = true,
                AlwaysShowVertical = true,
                TrackSize = 10.0f,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized =>
            {
                var layout = realized.GetComponent<UnityEngine.UI.LayoutElement>()
                    ?? realized.AddComponent<UnityEngine.UI.LayoutElement>();
                layout.minHeight = PageViewportHeight;
                layout.preferredHeight = PageViewportHeight;
                layout.flexibleHeight = 0.0f;
            });

        private IUIComponent BuildHostSection()
            => new PPanel("HostSection")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 8,
                FlexSize = Vector2.right,
            }
            .AddChild(BuildCard(
                "YOUR COLONIES",
                "Pick the colony to open for friends.",
                BuildSaveList()))
            .AddChild(BuildCard(
                "SESSION OPTIONS",
                null,
                new PPanel("HostOptions")
                {
                    Direction = PanelDirection.Vertical,
                    Alignment = TextAnchor.UpperLeft,
                    Spacing = 6,
                    FlexSize = Vector2.right,
                }
                .AddChild(BuildVisibilityChoice())
                .AddChild(new PPanel("HostPasswordRow")
                {
                    Direction = PanelDirection.Horizontal,
                    Alignment = TextAnchor.MiddleLeft,
                    Spacing = 10,
                    FlexSize = Vector2.right,
                }
                .AddChild(BuildField(
                    "Password", _hostPassword, 160, PTextField.FieldType.Text,
                    text => _hostPassword = text, flex: false))
                .AddChild(new PLabel("HostPasswordHint")
                {
                    Text = MultiplayerText.Get("Leave empty to let anyone who finds you join."),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    FlexSize = Vector2.right,
                })
                .AddOnRealize(realized =>
                {
                    _hostPasswordRow = realized;
                    realized.SetActive(_hostMode != HostMode.InviteOnly);
                }))
                .AddChild(new PButton("AdvancedSettingsToggle")
                {
                    Text = MultiplayerText.Get("ADVANCED SETTINGS"),
                    Color = LobbyTheme.Quiet,
                    OnClick = _ => ToggleAdvancedSettings(),
                    Margin = new RectOffset(14, 18, 5, 5),
                })
                .AddChild(BuildAdvancedSettings())))
            .AddChild(new PPanel("HostActions")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                Margin = new RectOffset(0, 0, 4, 0),
                FlexSize = Vector2.right,
            }
            .AddChild(new PButton("StartHosting")
            {
                Text = MultiplayerText.Get("OPEN THIS COLONY"),
                OnClick = _ => StartHosting(),
                Margin = new RectOffset(22, 22, 7, 7),
            }.SetKleiPinkStyle()))
            .AddOnRealize(realized =>
            {
                _hostSectionPanel = realized;
                realized.SetActive(_activeTab == LobbyTab.Host);
            });

        /// <summary>
        /// Who may reach this lobby, as two exclusive choices rather than a
        /// checkbox beside a password box.
        /// </summary>
        /// <remarks>
        /// The wording names the gate, not the setting: a host reading
        /// "friends you invite" should not have to work out that this is why
        /// the password row disappeared, or wonder whether an invited friend
        /// will still be asked for one.
        /// </remarks>
        private IUIComponent BuildVisibilityChoice()
        {
            var buttons = new PPanel("HostModeButtons")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 6,
                FlexSize = Vector2.right,
            };
            foreach ((HostMode mode, string label) in new[]
                     {
                         (HostMode.InviteOnly, "FRIENDS I INVITE"),
                         (HostMode.Public, "ANYONE ON STEAM"),
                         (HostMode.Lan, "LAN / DIRECT"),
                     })
            {
                HostMode captured = mode;
                buttons.AddChild(new PButton("HostMode" + mode)
                {
                    Text = MultiplayerText.Get(label),
                    Color = LobbyTheme.Quiet,
                    OnClick = _ => SetHostMode(captured),
                    Margin = new RectOffset(12, 12, 6, 6),
                    FlexSize = Vector2.right,
                }.AddOnRealize(realized =>
                {
                    _hostModeButtons[(int)captured] = realized;
                    StyleTabButton(realized, _hostMode == captured);
                }));
            }
            return new PPanel("HostModeChoice")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 4,
                FlexSize = Vector2.right,
            }
            .AddChild(buttons)
            .AddChild(new PLabel("HostModeHint")
            {
                Text = MultiplayerText.Get(DescribeHostMode(_hostMode)),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => _hostModeHintLabel = realized));
        }

        private IUIComponent BuildJoinSection()
        {
            var section = new PPanel("JoinSection")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 8,
                FlexSize = Vector2.right,
            };
            if (_pendingInvite != null)
                section.AddChild(BuildInviteBanner());
            return section
                .AddChild(new PPanel("JoinPasswordRow")
                {
                    Direction = PanelDirection.Horizontal,
                    Alignment = TextAnchor.MiddleLeft,
                    Spacing = 10,
                    Margin = new RectOffset(12, 12, 0, 0),
                    FlexSize = Vector2.right,
                }
                .AddChild(BuildField(
                    "Password", _joinPassword, 160, PTextField.FieldType.Text,
                    text => _joinPassword = text, flex: false))
                .AddChild(new PLabel("JoinPasswordHint")
                {
                    Text = MultiplayerText.Get("Only needed when the host set one."),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    FlexSize = Vector2.right,
                }))
                .AddChild(BuildCard(
                    "STEAM LOBBIES",
                    "Pick a lobby to join it. Friends' lobbies are starred.",
                    new PPanel("BrowserBody")
                    {
                        Direction = PanelDirection.Vertical,
                        Alignment = TextAnchor.UpperLeft,
                        Spacing = 4,
                        FlexSize = Vector2.right,
                    }
                    .AddChild(BuildLobbyBrowser())
                    .AddChild(new PLabel("BrowserStatus")
                    {
                        Text = MultiplayerText.Get("Searching for lobbies…"),
                        TextStyle = PUITuning.Fonts.TextLightStyle,
                        TextAlignment = TextAnchor.MiddleLeft,
                        FlexSize = Vector2.right,
                    }.AddOnRealize(realized => _browserStatusLabel = realized))
                    .AddChild(new PPanel("BrowserActions")
                    {
                        Direction = PanelDirection.Horizontal,
                        Alignment = TextAnchor.MiddleLeft,
                        Spacing = 8,
                        FlexSize = Vector2.right,
                    }
                    .AddChild(new PButton("RefreshLobbies")
                    {
                        Text = MultiplayerText.Get("REFRESH"),
                        Color = LobbyTheme.Quiet,
                        OnClick = _ => RefreshLobbyBrowser(),
                        Margin = new RectOffset(14, 14, 5, 5),
                    })
                    .AddChild(new PButton("SteamFriends")
                    {
                        Text = MultiplayerText.Get("STEAM FRIENDS"),
                        Sprite = LobbyTheme.Icon("icon_steam", "steam"),
                        SpriteSize = new Vector2(18.0f, 18.0f),
                        Color = LobbyTheme.Quiet,
                        OnClick = _ => OpenSteamFriends(),
                        Margin = new RectOffset(14, 14, 5, 5),
                    }))))
                .AddChild(BuildCard(
                    "LOBBY CODE",
                    "The number on the host's screen joins their lobby directly.",
                    new PPanel("CodeRow")
                    {
                        Direction = PanelDirection.Horizontal,
                        Alignment = TextAnchor.MiddleLeft,
                        Spacing = 10,
                        FlexSize = Vector2.right,
                    }
                    .AddChild(BuildField(
                        "Code", _joinLobbyCode, 240, PTextField.FieldType.Text,
                        text => _joinLobbyCode = text, flex: true))
                    .AddChild(new PButton("JoinByCode")
                    {
                        Text = MultiplayerText.Get("JOIN"),
                        OnClick = _ => JoinSteam(),
                        Margin = new RectOffset(22, 22, 6, 6),
                    }.SetKleiPinkStyle())))
                .AddChild(BuildCard(
                    "DIRECT CONNECT",
                    "For LAN, Tailscale, or a forwarded port: the host's address.",
                    new PPanel("DirectRow")
                    {
                        Direction = PanelDirection.Horizontal,
                        Alignment = TextAnchor.MiddleLeft,
                        Spacing = 10,
                        FlexSize = Vector2.right,
                    }
                    .AddChild(BuildField(
                        "Address", _joinAddress, 200, PTextField.FieldType.Text,
                        text => _joinAddress = text, flex: true))
                    .AddChild(BuildField(
                        "Port", _joinPort, 80, PTextField.FieldType.Integer,
                        text => _joinPort = text, flex: false))
                    .AddChild(new PButton("JoinByAddress")
                    {
                        Text = MultiplayerText.Get("CONNECT"),
                        OnClick = _ => JoinLan(),
                        Margin = new RectOffset(22, 22, 6, 6),
                    }.SetKleiPinkStyle())))
                .AddOnRealize(realized =>
                {
                    _joinSectionPanel = realized;
                    realized.SetActive(_activeTab == LobbyTab.Join);
                });
        }

        /// <summary>
        /// The invite that brought the player here, waiting at the top of the
        /// join page. An open lobby is already being joined when this shows;
        /// a protected one waits for the password box just below it.
        /// </summary>
        private IUIComponent BuildInviteBanner()
        {
            PendingSteamInvite invite = _pendingInvite;
            var banner = new PPanel("InviteBanner")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 6,
                BackColor = LobbyTheme.InviteFill,
                Margin = new RectOffset(12, 12, 10, 10),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("InviteTitle")
            {
                Text = MultiplayerText.Format("You are invited to {0}.", "你受邀加入 {0}。", invite.Describe()),
                TextStyle = PUITuning.Fonts.UILightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            });
            if (invite.RequiresPassword)
            {
                banner.AddChild(new PLabel("InviteHint")
                {
                    Text = MultiplayerText.Get("This lobby has a password. Type it below, then JOIN."),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    FlexSize = Vector2.right,
                });
            }
            return banner.AddChild(new PPanel("InviteActions")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                FlexSize = Vector2.right,
            }
            .AddChild(new PButton("AcceptInvite")
            {
                Text = MultiplayerText.Get("JOIN"),
                OnClick = _ => AcceptPendingInvite(),
                Margin = new RectOffset(22, 22, 6, 6),
            }.SetKleiPinkStyle())
            .AddChild(new PButton("DismissInvite")
            {
                Text = MultiplayerText.Get("DISMISS"),
                Color = LobbyTheme.Quiet,
                OnClick = _ => DismissPendingInvite(),
                Margin = new RectOffset(14, 14, 6, 6),
            }));
        }

        /// <summary>
        /// A fixed set of row slots the async lobby search repaints. Slots are
        /// built once with the page and shown or hidden per result, because
        /// PLib realizes controls with the dialog rather than on demand.
        /// </summary>
        private IUIComponent BuildLobbyBrowser()
        {
            var list = new PPanel("LobbyList")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 3,
                FlexSize = Vector2.right,
            };
            for (int index = 0; index < BrowserSlotCount; index++)
                list.AddChild(BuildLobbySlot(index));
            return list;
        }

        private IUIComponent BuildLobbySlot(int index)
            => new PPanel("Lobby_" + index)
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 8,
                BackColor = LobbyTheme.RowFill,
                Margin = new RectOffset(10, 10, 5, 5),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("LobbyName")
            {
                Text = string.Empty,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized => _browserSlotNames[index] = realized))
            .AddChild(new PLabel("LobbyInfo")
            {
                Text = string.Empty,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            }.AddOnRealize(realized => _browserSlotInfos[index] = realized))
            .AddOnRealize(realized =>
            {
                _browserSlots[index] = realized;
                realized.SetActive(false);
                MakeSlotClickable(realized, () => JoinBrowserSlot(index));
            });

        private IUIComponent BuildSaveList()
        {
            var list = new PPanel("SaveList")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 0,
                FlexSize = Vector2.right,
            };
            if (_artifacts.Count == 0)
            {
                list.AddChild(new PLabel("NoSaves")
                {
                    Text = MultiplayerText.Get("No colonies were found to host."),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(10, 10, 8, 8),
                    FlexSize = Vector2.right,
                });
            }
            foreach (SaveArtifactSummary artifact in _artifacts)
                list.AddChild(BuildSaveRow(artifact));
            return new PScrollPane("SaveScroll")
            {
                Child = list,
                ScrollVertical = true,
                AlwaysShowVertical = _artifacts.Count > 5,
                BackColor = LobbyTheme.Inset,
                TrackSize = 10.0f,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized =>
            {
                BoundHeight(realized, SaveListViewportHeight);
            });
        }

        /// <summary>
        /// Caps a realized control's height against PLib's own layout.
        /// </summary>
        /// <remarks>
        /// A PLib scroll pane carries a <c>PScrollPaneLayout</c>, which is an
        /// <see cref="UnityEngine.UI.ILayoutElement"/> reporting the height its
        /// *content* wants. Unity resolves competing layout elements on one
        /// object by <c>layoutPriority</c>, so a plain LayoutElement at the
        /// default priority is simply outvoted -- which is why this list has
        /// been growing with the number of colonies all along, and why a save
        /// list of a dozen pushed the dialog's title bar off the top of the
        /// screen. The source-text contract asserting a bounded save list
        /// passed throughout: it checked that a height was declared, not that
        /// anything obeyed it.
        /// </remarks>
        private static void BoundHeight(GameObject realized, int height)
        {
            if (realized == null) return;
            var layout = realized.GetComponent<UnityEngine.UI.LayoutElement>()
                ?? realized.AddComponent<UnityEngine.UI.LayoutElement>();
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleHeight = 0.0f;
            layout.layoutPriority = 10;
        }

        /// <summary>
        /// One save: what it is on the left, cycle and save time on the right,
        /// a star for the current pick. Both right-hand values are right
        /// aligned so they form columns the eye can scan instead of floating
        /// after each name.
        /// </summary>
        /// <remarks>
        /// The left-hand text is not just the display name. A colony's display
        /// name comes from inside the save, so several saves of one colony
        /// produce several identical rows -- four of them, two also sharing a
        /// cycle, in the save directory this was measured against.
        /// <see cref="SaveRowLabels"/> decides how much of the artifact id each
        /// row has to add to stand alone, which is nothing at all for the
        /// player who has one save per colony.
        /// </remarks>
        private IUIComponent BuildSaveRow(SaveArtifactSummary artifact)
        {
            string id = artifact.ArtifactId;
            _saveQualifiers.TryGetValue(id, out string qualifier);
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
                Text = SaveRowLabels.NameWithQualifier(
                    artifact.DisplayName, qualifier),
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            })
            .AddChild(new PLabel("Cycle")
            {
                Text = hostable
                    ? MultiplayerText.Format("cycle {0}", "第 {0} 周期", artifact.Cycle)
                    : MultiplayerText.Get(artifact.HostBlockReason),
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            })
            .AddChild(new PLabel("Saved")
            {
                Text = SaveRowLabels.SavedAt(artifact.LastWriteTimeUtc),
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            });
            if (!hostable)
                return row.AddOnRealize(realized => _rows[id] = realized);
            return row
                .AddChild(new PLabel("Star")
                {
                    Text = "☆",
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

        /// <summary>
        /// What a live session replaces host and join with: who you are, who
        /// is here, every channel that brings another player in, and the one
        /// action that gets you out.
        /// </summary>
        private IUIComponent BuildSessionSummary()
        {
            RuntimeSessionStatus status = _currentStatus;
            bool host = status != null
                && status.Role == MultiplayerRuntimeRole.Host;
            bool live = status != null && status.IsLive;
            var players = new PPanel("PlayerList")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 3,
                FlexSize = Vector2.right,
            };
            if (status != null)
            {
                foreach (RuntimeSessionPlayerStatus player in status.Players)
                    players.AddChild(BuildPlayerRow(player));
            }
            int playerCount = status?.Players.Count ?? 0;
            return BuildCard(
                live ? (host ? "HOSTING" : "CONNECTED") : "CONNECTING",
                live
                    ? "The colony is running in multiplayer."
                    : "Waiting for the multiplayer session to become ready.",
                new PPanel("SessionBody")
                {
                    Direction = PanelDirection.Vertical,
                    Alignment = TextAnchor.UpperLeft,
                    Spacing = 6,
                    FlexSize = Vector2.right,
                }
                .AddChild(new PLabel("PlayerCount")
                {
                    Text = MultiplayerText.Format(playerCount == 1 ? "{0} player" : "{0} players", "{0} 位玩家", playerCount),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(4, 4, 0, 2),
                    FlexSize = Vector2.right,
                })
                .AddChild(players)
                .AddChild(BuildInvitePanel(host))
                .AddChild(BuildSessionActions(host)));
        }

        /// <summary>
        /// The host's ways of bringing people in, shown while the session is
        /// up. A Steam host has the lobby code and the overlay invite; a LAN
        /// host has the port to hand out. JOIN A COLONY asks a joiner for
        /// exactly these values, and until the code was surfaced here a host
        /// could invite through Steam or not at all.
        /// </summary>
        private IUIComponent BuildInvitePanel(bool host)
        {
            if (!host)
                return new PPanel("NoInvitePanel") { FlexSize = Vector2.right };
            var panel = new PPanel("InvitePanel")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 6,
                BackColor = LobbyTheme.Inset,
                Margin = new RectOffset(10, 10, 8, 8),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("InviteHeading")
            {
                Text = MultiplayerText.Get("INVITE PLAYERS"),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            });
            if (SteamLobby.InLobby)
            {
                string code = SteamLobby.CurrentLobby.m_SteamID.ToString(
                    System.Globalization.CultureInfo.InvariantCulture);
                panel.AddChild(new PPanel("LobbyCodeRow")
                {
                    Direction = PanelDirection.Horizontal,
                    Alignment = TextAnchor.MiddleLeft,
                    Spacing = 8,
                    FlexSize = Vector2.right,
                }
                .AddChild(new PLabel("LobbyCodeValue")
                {
                    Text = MultiplayerText.Format("Lobby code  {0}", "房间代码  {0}", code),
                    TextStyle = PUITuning.Fonts.UILightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    FlexSize = Vector2.right,
                })
                .AddChild(new PButton("CopyLobbyCode")
                {
                    Text = MultiplayerText.Get("COPY"),
                    Color = LobbyTheme.Quiet,
                    OnClick = _ => CopyLobbyCode(),
                    Margin = new RectOffset(14, 14, 4, 4),
                }));
            }
            else
            {
                panel.AddChild(new PLabel("LanShareHint")
                {
                    Text = MultiplayerText.Format("Ask the host for this session's address and port.",
                        "请向房主获取本次房间的地址和端口。"),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    FlexSize = Vector2.right,
                });
            }
            return panel;
        }

        private IUIComponent BuildPlayerRow(
            RuntimeSessionPlayerStatus player)
        {
            string role = player.IsHost ? "HOST" : player.IsLocal ? "YOU" : "PLAYER";
            string latency = FormatLatency(player.LatencyMs);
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
                Text = MultiplayerText.Get(role) + "  " + MultiplayerText.Get(player.ConnectionState),
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            })
            .AddChild(new PLabel("PlayerLatency")
            {
                Text = latency,
                TextStyle = PUITuning.Fonts.TextDarkStyle,
                TextAlignment = TextAnchor.MiddleRight,
            }.AddOnRealize(realized => _playerLatencyLabels.Add(realized)));
        }

        /// <summary>
        /// Turns a laid-out row panel into a button.
        /// </summary>
        /// <remarks>
        /// The row needs independently aligned columns *and* one click target
        /// over all of them. PButton is a text component and takes no
        /// children, so it cannot do the columns; a panel gets the columns
        /// from the layout system, and the click comes from a Button added
        /// once the panel is real -- its BackColor image is already a raycast
        /// target.
        /// </remarks>
        private void MakeRowClickable(GameObject realized, string artifactId)
        {
            if (realized == null) return;
            _rows[artifactId] = realized;
            MakeSlotClickable(realized, () => SelectArtifact(artifactId));
        }

        private static void MakeSlotClickable(
            GameObject realized, System.Action onClick)
        {
            if (realized == null) return;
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
            button.onClick.AddListener(() => onClick());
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
                    "InviteFriendsLive"));
            }
            return actions.AddChild(new PButton("Leave")
            {
                Text = MultiplayerText.Get(host ? "STOP HOSTING" : "LEAVE SESSION"),
                Color = LobbyTheme.Quiet,
                OnClick = _ => LeaveSession(),
                Margin = new RectOffset(18, 18, 6, 6),
            });
        }

        private IUIComponent BuildInviteFriendsButton(string name)
            => new PButton(name)
            {
                Text = MultiplayerText.Get("INVITE FRIENDS"),
                Sprite = LobbyTheme.Icon("icon_steam", "steam"),
                SpriteSize = new Vector2(18.0f, 18.0f),
                Color = LobbyTheme.Quiet,
                OnClick = _ => InviteFriends(),
                Margin = new RectOffset(14, 18, 6, 6),
            }.AddOnRealize(realized => _inviteFriendsButton = realized);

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
                Text = MultiplayerText.Get(label),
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
            Sprite icon,
            bool iconOnPrimary = false)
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
                Text = MultiplayerText.Get(primaryText),
                Sprite = iconOnPrimary ? icon : null,
                SpriteSize = new Vector2(18.0f, 18.0f),
                OnClick = _ => primary(),
                Margin = new RectOffset(22, 22, 6, 6),
            }.SetKleiPinkStyle())
            .AddChild(new PButton("Secondary")
            {
                Text = MultiplayerText.Get(secondaryText),
                Sprite = iconOnPrimary ? null : icon,
                SpriteSize = new Vector2(18.0f, 18.0f),
                Color = LobbyTheme.Quiet,
                OnClick = _ => secondary(),
                Margin = new RectOffset(14, 18, 6, 6),
            });
    }
}
