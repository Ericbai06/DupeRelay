using System;
using System.Collections.Generic;
using System.Globalization;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Presentation-only translations. Protocol values and user names stay unchanged.</summary>
    internal static class MultiplayerText
    {
        private static readonly Dictionary<string, string> Chinese =
            new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ROOM CHAT", "房间聊天" },
            { "SEND MESSAGE", "发送消息" },
            { "CLOSE CHAT", "收起聊天" },
            { "Write a message…", "输入消息…" },
            { "Chat is ready.", "可以发送消息。" },
            { "Message sent.", "消息已发送。" },
            { "Waiting for the host to confirm…", "正在等待房主确认…" },
            { "Please wait before sending again.", "请稍后再发送。" },
            { "Enter a message of 1 to 1024 characters.", "请输入 1 至 1024 个字符的消息。" },
            { "Chat is disconnected.", "聊天连接已断开。" },
            { "Message could not be sent. Try again.", "发送失败，请重试。" },
            { "The host rejected this message. Try again.", "房主未接受此消息，请重试。" },
            { "Player action", "玩家操作" },
            { "Disconnect utilities", "断开管线" },
            { "Disinfect", "消毒" },
            { "Empty pipe", "排空管道" },
            { "Normal speed", "以正常速度运行" },
            { "Double speed", "以二倍速度运行" },
            { "Triple speed", "以三倍速度运行" },
            { "Jump to view", "跳转视角" },
            { "Waiting for teammate location…", "正在等待队友的位置…" },
            { "Viewing colony", "查看殖民地" },
            { " (preview)", "（预览）" },
            { "Deconstruct", "拆除" },
            { "Build", "建造" },
            { "Dig", "挖掘" },
            { "Cancel orders", "取消指令" },
            { "Priority", "优先级" },
            { "Sweep", "清扫" },
            { "Mop", "擦拭" },
            { "Harvest", "收获" },
            { "Attack", "攻击" },
            { "Capture", "捕获" },
            { "Move", "移动" },
            { "Select", "选择" },
            { "Game speed", "游戏速度" },
            { "Pause", "暂停" },
            { "MULTIPLAYER", "多人联机" },
            { "HOST A COLONY", "创建联机殖民地" },
            { "JOIN A COLONY", "加入殖民地" },
            { "YOUR COLONIES", "你的殖民地" },
            { "Pick the colony to open for friends.", "选择一个殖民地，与好友一起游玩。" },
            { "SESSION OPTIONS", "联机设置" },
            { "Password", "密码" },
            { "Leave empty to let anyone who finds you join.", "留空即可允许找到房间的玩家加入。" },
            { "ADVANCED SETTINGS", "高级设置" },
            { "OPEN THIS COLONY", "开放此殖民地" },
            { "FRIENDS I INVITE", "仅受邀好友" },
            { "ANYONE ON STEAM", "Steam 公开房间" },
            { "LAN / DIRECT", "局域网 / 直连" },
            { "Only needed when the host set one.", "仅在房主设置了密码时填写。" },
            { "STEAM LOBBIES", "Steam 房间" },
            { "Pick a lobby to join it. Friends' lobbies are starred.", "点击房间即可加入，好友的房间会标有星号。" },
            { "Searching for lobbies…", "正在搜索房间…" },
            { "REFRESH", "刷新" },
            { "STEAM FRIENDS", "Steam 好友" },
            { "LOBBY CODE", "房间代码" },
            { "The number on the host's screen joins their lobby directly.", "输入房主界面上的数字代码，即可直接加入。" },
            { "Code", "代码" },
            { "JOIN", "加入" },
            { "DIRECT CONNECT", "直接连接" },
            { "For LAN, Tailscale, or a forwarded port: the host's address.", "使用局域网、Tailscale 或端口转发时，填写房主地址。" },
            { "Address", "地址" },
            { "Port", "端口" },
            { "CONNECT", "连接" },
            { "This lobby has a password. Type it below, then JOIN.", "此房间需要密码。请在下方输入密码，再点击“加入”。" },
            { "DISMISS", "忽略" },
            { "No colonies were found to host.", "没有找到可用于联机的殖民地存档。" },
            { "Bind", "监听地址" },
            { "HOSTING", "正在主持联机" },
            { "CONNECTED", "已连接" },
            { "CONNECTING", "正在连接" },
            { "The colony is running in multiplayer.", "殖民地正在联机运行。" },
            { "Waiting for the multiplayer session to become ready.", "正在等待联机会话准备就绪。" },
            { "INVITE PLAYERS", "邀请玩家" },
            { "COPY", "复制" },
            { "HOST", "房主" },
            { "YOU", "你" },
            { "PLAYER", "玩家" },
            { "STOP HOSTING", "结束联机" },
            { "LEAVE SESSION", "离开房间" },
            { "INVITE FRIENDS", "邀请好友" },
            { "COLONY INVITE", "殖民地邀请" },
            { "CANCEL", "取消" },
            { "This colony is password protected.", "此殖民地需要密码才能加入。" },
            { "CLOSE", "关闭" },
            { "Not connected.", "未连接。" },
            { "Choose how you want to play together.", "选择创建房间或加入好友的殖民地。" },
            { "Only friends you invite through Steam can get in, so they are never asked for a password.", "只有通过 Steam 邀请的好友可以加入，无需设置密码。" },
            { "Your lobby is listed for anyone to find. A password keeps strangers out.", "任何玩家都能搜索到此房间；设置密码可限制陌生人加入。" },
            { "Friends connect to your address directly. A password keeps strangers out.", "好友通过你的地址直接连接；设置密码可限制陌生人加入。" },
            { "That colony cannot be opened right now.", "暂时无法打开此殖民地。" },
            { "The save is no longer on disk.", "存档文件已不存在。" },
            { "Ready to host.", "已准备好创建房间。" },
            { "Nothing to host yet.", "尚未选择殖民地。" },
            { "Pick a colony from the list first.", "请先从列表中选择殖民地。" },
            { "That port will not work.", "端口无效。" },
            { "Use a number from 1 to 65535.", "请输入 1 至 65535 之间的数字。" },
            { "Creating Steam lobby…", "正在创建 Steam 房间…" },
            { "Waiting for Steam.", "正在等待 Steam 响应。" },
            { "The multiplayer runtime is not ready.", "联机组件尚未就绪。" },
            { "No address.", "尚未填写地址。" },
            { "Enter the host's address or hostname.", "请输入房主的 IP 地址或主机名。" },
            { "That is not a lobby code.", "房间代码无效。" },
            { "A lobby code is the number the host's screen shows.", "请填写房主界面上显示的数字代码。" },
            { "Joining Steam lobby…", "正在加入 Steam 房间…" },
            { "Waiting for Steam lobby metadata.", "正在获取 Steam 房间信息。" },
            { "Steam lobby join did not start.", "未能开始加入 Steam 房间。" },
            { "You are already in a session.", "你已经在联机房间中。" },
            { "Leave it first, then accept the invite from the join page.", "请先离开当前房间，再从加入页面接受邀请。" },
            { "Steam is not ready.", "Steam 尚未就绪。" },
            { "Searching…", "正在搜索…" },
            { "No open lobbies found.", "没有找到公开房间。" },
            { "That lobby is gone.", "此房间已关闭。" },
            { "Refresh the list and try again.", "请刷新列表后重试。" },
            { "That lobby needs a password.", "此房间需要密码。" },
            { "Type it in the password box, then pick the lobby again.", "请先输入密码，再点击此房间。" },
            { "Start the game through Steam.", "请通过 Steam 启动游戏。" },
            { "No Steam lobby yet.", "尚未创建 Steam 房间。" },
            { "Host through Steam first.", "请先创建 Steam 联机房间。" },
            { "Lobby code copied.", "已复制房间代码。" },
            { "Steam lobby failed.", "Steam 房间操作失败。" },
            { "That did not work.", "操作失败。" },
            { "Not accepted.", "请求未获接受。" },
            { "Session ended.", "联机会话已结束。" },
            { "Working on it…", "正在处理…" },
            { "Waiting for the session to come up.", "正在等待联机会话启动。" },
            { "That password is too long.", "密码过长。" },
            { "Host", "房主" },
            { "Client", "加入者" },
            { "Connected", "已连接" },
            { "Disconnected", "已断开" },
            { "Connecting", "正在连接" },
            { "Joining", "正在加入" },
            { "Loading", "正在加载" },
            { "Live", "已连接" },
            { "Ready", "已就绪" },
            { "Starting host session...", "正在启动房主会话…" },
            { "Connecting...", "正在连接…" },
            { "Receiving world data...", "正在接收世界数据…" },
            { "the lobby password does not match this host's lobby password.", "房间密码不正确，请重新输入。" },
            { "save artifact is unavailable", "存档不可用。" },
            { "host save loading is not accepted in this state", "当前状态无法加载房主存档。" },
            { "another host save is already loading", "已有另一个房主存档正在加载。" },
            { "host is not accepted in the current session state", "当前会话状态无法创建房间。" },
            { "join is not accepted in the current session state", "当前会话状态无法加入房间。" },
            { "terminate is not accepted in the current session state", "当前会话状态无法结束联机。" },
        };

        internal static bool IsChinese => IsChineseLocale(ReadLocaleCode());

        internal static bool IsChineseLocale(string code)
            => string.Equals(code, "zh", StringComparison.OrdinalIgnoreCase)
                || (code != null && (code.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)
                    || code.StartsWith("zh_", StringComparison.OrdinalIgnoreCase)));

        internal static string Get(string text) => Translate(text, ReadLocaleCode());

        internal static string Translate(string text, string localeCode)
            => text != null && IsChineseLocale(localeCode)
                && Chinese.TryGetValue(text, out string translated)
                    ? translated : text ?? string.Empty;

        internal static string Format(string english, string chinese, params object[] args)
            => string.Format(CultureInfo.CurrentCulture, IsChinese ? chinese : english, args);

        private static string ReadLocaleCode()
        {
            // A main menu can be built before Localization has initialized.
            // Keep the original English until the game's selected locale exists.
            try { return ReadGameLocaleCode(); }
            catch (Exception) { return null; }
        }

        // Keep the game dependency behind the guarded call so a headless
        // presenter can also fall back when the game assembly is unavailable.
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string ReadGameLocaleCode() => Localization.GetLocale()?.Code;
    }
}
