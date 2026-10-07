using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class RoomChatPresentationTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS room chat presentation behavior"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        string directory = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together/Multiplayer/Integration/Presentation");
        string models = File.ReadAllText(Path.Combine(directory, "../Chat/RoomChatModels.cs"));
        models = models.Substring(0, models.IndexOf("    internal static class RoomChatValidation", StringComparison.Ordinal)) + "}\n";
        const string fixture = """
            using System;
            using System.Linq;
            using ONI_Together.Multiplayer.Integration.Chat;
            using ONI_Together.Multiplayer.Integration.Presentation;
            public enum Action { Escape, Dig, Build }
            public sealed class KButtonEvent
            {
                public bool Consumed;
                public Action Action;
                public bool TryConsume(Action action) { if (action != Action) return false; Consumed = true; return true; }
            }
            public class KScreen
            {
                public bool Active = true;
                public int Deactivations;
                public bool IsActive() => Active;
                public void Deactivate() { Active = false; Deactivations++; }
                public virtual float GetSortKey() => 0;
                public virtual bool IsModal() => false;
                public virtual void OnKeyDown(KButtonEvent e) { }
                public virtual void OnKeyUp(KButtonEvent e) { }
            }
            public static class RoomChatPresentationProbe
            {
                public static void Run()
                {
                    var history = new RoomChatHistory();
                    var messages = Enumerable.Range(1, 300).Select(index => new RoomChatMessage {
                        Sequence = index, RequestId = "request" + index, Text = "<b>中文消息</b>" + index,
                        SenderId = "self", Host = index % 2 == 0, SenderName = "小王\n名字", TimestampUtc = "2026-10-04T00:00:00Z"
                    }).ToArray();
                    var read = new RoomChatReadResult { Available = true, RoomId = "room-a", Messages = messages };
                    Check(history.Apply(read), "first read must update");
                    Check(history.Count == 256 && history.AfterSequence == 300, "history must be bounded with latest cursor");
                    Check(!history.Apply(read), "duplicate page must preserve cursor and avoid redraw");
                    Check(!history.ContainsRequest("request1", "self") && history.ContainsRequest("request300", "self"), "confirmation only matches retained request");
                    string chinese = history.Render(true), english = history.Render(false);
                    Check(chinese.Contains("房主 · 小王 名字") && chinese.Contains("玩家 · 小王 名字"), "Chinese sender roles and safe single-line name");
                    Check(english.Contains("HOST ·") && english.Contains("PLAYER ·"), "English sender roles");
                    Check(chinese.Contains("<b>中文消息</b>300"), "payload must remain literal for richText=false renderer");
                    Check(!chinese.Contains("</b>44\n"), "old history is evicted");
                    Check(history.Apply(new RoomChatReadResult { Available = true, RoomId = "room-b" }), "new room resets display");
                    Check(history.Count == 0 && history.AfterSequence == 0, "old room cursor must be cleared");
                    Check(history.Render(true) == "还没有消息。", "empty Chinese history");
                    history.Apply(new RoomChatReadResult { RoomId = "room-b", Messages = new[] { messages[0] } });
                    history.Apply(new RoomChatReadResult { RoomId = "room-b", ResetRequired = true });
                    Check(history.Count == 0, "host cursor reset must clear stale messages");
                    var pending = new RoomChatPendingConfirmation();
                    var foreign = new RoomChatMessage { Sequence = 1, RequestId = "shared-request", SenderId = "foreign", Text = "foreign" };
                    var own = new RoomChatMessage { Sequence = 2, RequestId = "shared-request", SenderId = "self", Text = "own" };
                    var confirmedHistory = new RoomChatHistory();
                    confirmedHistory.Apply(new RoomChatReadResult { Available = true, RoomId = "room-c", Messages = new[] { foreign } });
                    pending.Queue("shared-request", "room-c");
                    Check(!pending.TryConfirm(confirmedHistory, "self") && pending.HasRequest, "foreign sender must not confirm local request with same id");
                    Check(!pending.TryConfirm(confirmedHistory, null) && pending.HasRequest, "unknown local identity cannot confirm");
                    confirmedHistory.Apply(new RoomChatReadResult { Available = true, RoomId = "room-c", Messages = new[] { own } });
                    Check(pending.TryConfirm(confirmedHistory, "self") && !pending.HasRequest, "authenticated local sender confirms own request");
                    pending.Queue("shared-request", "room-c");
                    Check(pending.Synchronize(new RoomChatReadResult { Available = true, RoomId = "room-d" }) && !pending.HasRequest, "room change clears pending confirmation");
                    pending.Queue("shared-request", "room-c");
                    Check(pending.Synchronize(new RoomChatReadResult { Available = false, RoomId = "room-c" }) && !pending.HasRequest, "disconnect clears pending confirmation");
                    Check(!pending.TryConfirm(confirmedHistory, "self"), "old room retained messages cannot revive cleared request");
                    pending.Queue("local-reject", "room-c", "原始中文消息");
                    var unknownReject = new RoomChatRequestStatus { RequestId = "foreign-request", Status = "rejected", ErrorCode = "rate_limited" };
                    Check(!pending.TryReject(new[] { unknownReject }, out _, out _) && pending.HasRequest, "unknown request rejection cannot settle local pending");
                    Check(!pending.TryReject(new[] { new RoomChatRequestStatus { RequestId = "local-reject", Status = "queued" } }, out _, out _), "queued status remains pending");
                    var reject = new RoomChatRequestStatus { RequestId = "local-reject", Status = "rejected", ErrorCode = "rate_limited" };
                    Check(pending.TryReject(new[] { reject }, out string originalText, out string rejectCode) && !pending.HasRequest,
                        "rejection settles local pending instead of waiting forever");
                    Check(originalText == "原始中文消息" && rejectCode == "rate_limited", "rejection retains original text and clear failure reason");
                    Check(RoomChatPendingConfirmation.DescribeFailure(rejectCode, true) == "Please wait before sending again.", "host rate limit replaces waiting feedback");
                    Check(RoomChatPendingConfirmation.DescribeFailure("request_conflict", true) == "The host rejected this message. Try again.", "unknown host rejection has clear feedback");
                    Check(RoomChatPendingConfirmation.RecoverDraft("", originalText) == "原始中文消息", "empty draft recovers rejected original text");
                    Check(RoomChatPendingConfirmation.RecoverDraft("新草稿", originalText) == "新草稿", "rejection cannot overwrite a newer draft");
                    pending.Queue("local-reject", "room-c", "旧房间消息");
                    pending.Synchronize(new RoomChatReadResult { Available = true, RoomId = "room-d" });
                    Check(!pending.TryReject(new[] { reject }, out _, out _), "old room rejection cannot recover a cleared message");
                    var guard = new RoomChatInputGuard();
                    int closed = 0;
                    guard.Bind(() => closed++);
                    Check(guard.IsModal() && guard.GetSortKey() > 250, "guard must run above dialog/world screens");
                    foreach (Action action in new[] { Action.Dig, Action.Build }) {
                        var down = new KButtonEvent { Action = action }; guard.OnKeyDown(down); Check(down.Consumed, "world key down blocked");
                        var up = new KButtonEvent { Action = action }; guard.OnKeyUp(up); Check(up.Consumed, "world key up blocked");
                    }
                    guard.OnKeyDown(new KButtonEvent { Action = Action.Escape });
                    Check(closed == 1, "Escape closes once");
                    guard.Retire(); guard.Retire();
                    Check(guard.Deactivations == 1 && !guard.Active, "input ownership released exactly once");
                    guard.OnKeyDown(new KButtonEvent { Action = Action.Escape });
                    Check(closed == 1, "retired guard cannot trigger close callbacks");
                }
                static void Check(bool value, string detail) { if (!value) throw new InvalidOperationException(detail); }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("RoomChatPresentation_" + Guid.NewGuid(),
            new[] { models, File.ReadAllText(Path.Combine(directory, "RoomChatHistory.cs")),
                File.ReadAllText(Path.Combine(directory, "RoomChatInputGuard.cs")),
                File.ReadAllText(Path.Combine(directory, "RoomChatPendingConfirmation.cs")), fixture }.Select(source => CSharpSyntaxTree.ParseText(source)),
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("RoomChatPresentationProbe")!.GetMethod("Run")!.Invoke(null, null);
    }
}
