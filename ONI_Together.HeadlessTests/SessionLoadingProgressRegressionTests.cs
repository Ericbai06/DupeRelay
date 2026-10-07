using System.Reflection;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport.Native.Steam;

namespace ONI_Together.HeadlessTests;

internal static class SessionLoadingProgressRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS session loading progress regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL session loading progress regression: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        var progress = new Tracker();
        progress.Begin(SessionLoadingStage.Connecting);
        progress.Now = 4;
        Require(progress.Read().ElapsedSeconds == 4, "connecting time was not observed");
        Require(progress.Read().TotalBytes == null, "unknown transfer size became a percentage");

        progress.Receive(7, 20, 100);
        progress.Now = 6;
        progress.Receive(7, 70, 100);
        Require(progress.Read().StageElapsedSeconds == 2,
            "packet arrival reset the stage timer");
        progress.Receive(7, 30, 100);
        Require(progress.Read().CompletedBytes == 70, "same transfer regressed");
        progress.Receive(7, 101, 100);
        Require(progress.Read().CompletedBytes == 70, "invalid progress was accepted");
        progress.Receive(8, 10, 200);
        Require(progress.Read().CompletedBytes == 10 && progress.Read().TotalBytes == 200,
            "replacement transfer retained old byte counts");
        progress.ForgetTransfer();
        Require(progress.Read().TotalBytes == null, "abandoned transfer retained its percentage");

        progress.SetStage(SessionLoadingStage.LoadingWorld);
        progress.Now = 8;
        progress.SetStage(SessionLoadingStage.LoadingWorld);
        progress.Receive(8, 200, 200);
        Require(progress.Read().Stage == SessionLoadingStage.LoadingWorld
            && progress.Read().TotalBytes == null && progress.Read().StageElapsedSeconds == 2,
            "late bytes rewound world loading or repeated observation reset its clock");
        progress.SetStage(SessionLoadingStage.Complete);
        progress.Now = 28;
        progress.Receive(9, 10, 100);
        Require(!progress.Read().IsActive && progress.Read().ElapsedSeconds == 8,
            "completed loading kept accumulating time or late packets revived it");

        progress.Begin(SessionLoadingStage.Connecting);
        Require(progress.Read().ElapsedSeconds == 0 && progress.Read().TotalBytes == null,
            "rejoin inherited the previous attempt's timer or byte progress");
        progress.SetStage(SessionLoadingStage.Failed);
        progress.Receive(9, 100, 100);
        Require(progress.Read().Stage == SessionLoadingStage.Failed,
            "a late transfer revived the failed attempt");
        progress.Begin(SessionLoadingStage.None);
        Require(!progress.Read().IsActive && progress.Read().TotalBytes == null,
            "session cleanup left loading progress active");
        VerifyMeasuredReassemblyBytes();
        VerifyDeferredRetirementProtectsLoadedAndPendingWorlds();
    }

    private static void VerifyDeferredRetirementProtectsLoadedAndPendingWorlds()
    {
        string root = Path.Combine(Path.GetTempPath(), "oni-retirement-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string old = CreateWorld(root, "session-old");
            string loaded = CreateWorld(root, "session-loaded");
            string pending = CreateWorld(root, "session-pending");
            string unrelated = CreateWorld(root, "player-data");
            var work = new Queue<Action>();
            var failures = new List<string>();
            Type type = typeof(SessionLoadingProgress).Assembly.GetType(
                "ONI_Together.Multiplayer.GameBridge.Native.SessionWorldDirectoryRetirement", true)!;
            object retirement = Activator.CreateInstance(type,
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { (Action<Action>)work.Enqueue, (Action<string>)failures.Add }, null)!;
            void Call(string method, params object[] args)
                => type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(retirement, args);
            Call("ProtectPending", loaded);
            Call("MarkLoaded");
            Call("ProtectPending", pending);
            var captured = new List<string> { old, loaded, pending };
            Call("Queue", captured);
            captured.Add(unrelated);
            string next = CreateWorld(root, "session-next");
            Require(Directory.Exists(old) && work.Count == 1,
                "recursive retirement ran synchronously on the loading caller");
            work.Dequeue()();
            Require(!Directory.Exists(old) && Directory.Exists(loaded)
                && Directory.Exists(pending) && Directory.Exists(next)
                && Directory.Exists(unrelated),
                "retirement deleted a live/pending world or a folder absent from its snapshot");

            Call("MarkLoaded");
            Call("Queue", new List<string> { loaded, pending, next });
            // The worker was already scheduled before the next load protected
            // this folder. It must check current protection when it executes.
            Call("ProtectPending", next);
            work.Dequeue()();
            Require(!Directory.Exists(loaded) && Directory.Exists(pending)
                && Directory.Exists(next),
                "delayed retirement raced a later load or kept obsolete world data");
            Require(failures.Count == 0, "ordinary retirement emitted a failure");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateWorld(string root, string name)
    {
        string directory = Path.Combine(root, name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "world.sav"), "snapshot fixture");
        return directory;
    }

    private static void VerifyMeasuredReassemblyBytes()
    {
        byte[] payload = new byte[200_123];
        IReadOnlyList<byte[]> frames = SteamWireTransfer.Fragment(payload, 17);
        var receiver = new SteamWireReassembler();
        Require(!receiver.TryAccept(frames[0], out _), "first fragment unexpectedly completed");
        int received = ReadCounter(receiver, "AcceptedBytes");
        Require(received > 0 && received < payload.Length,
            "received-byte progress is not a partial payload count");
        Require(ReadCounter(receiver, "TotalBytes") == payload.Length,
            "total bytes do not match the actual transfer");
        Require(!receiver.TryAccept(frames[2], out _), "out-of-order fragment was accepted");
        Require(ReadCounter(receiver, "AcceptedBytes") == 0
            && ReadCounter(receiver, "TotalBytes") == 0,
            "invalid fragment left stale reassembly progress");
        byte[]? complete = null;
        foreach (byte[] frame in frames) receiver.TryAccept(frame, out complete);
        Require(complete?.Length == payload.Length, "progress instrumentation broke reassembly");
        Require(ReadCounter(receiver, "AcceptedBytes") == 0
            && ReadCounter(receiver, "TotalBytes") == 0,
            "completed transfer left stale byte counters");
    }

    private static int ReadCounter(SteamWireReassembler target, string property)
        => (int)typeof(SteamWireReassembler).GetProperty(property,
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private sealed class Tracker
    {
        private readonly object _tracker;
        private readonly Type _type;
        internal double Now { get; set; }

        internal Tracker()
        {
            _type = typeof(SessionLoadingProgress).Assembly.GetType(
                "ONI_Together.Multiplayer.Integration.Runtime.SessionLoadingProgressTracker", true)!;
            _tracker = Activator.CreateInstance(_type,
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { (Func<double>)(() => Now) }, null)!;
        }

        private object? Invoke(string method, params object[] args)
            => _type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_tracker, args);
        internal void Begin(SessionLoadingStage stage) => Invoke("Begin", stage);
        internal void SetStage(SessionLoadingStage stage) => Invoke("SetStage", stage);
        internal void Receive(ulong id, long completed, long total)
            => Invoke("ReceiveBytes", id, completed, total);
        internal void ForgetTransfer() => Invoke("ForgetTransfer");
        internal SessionLoadingProgressSnapshot Read()
            => (SessionLoadingProgressSnapshot)Invoke("Read")!;
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
