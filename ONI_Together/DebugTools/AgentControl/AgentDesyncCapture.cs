#if DEBUG
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    internal static class AgentDesyncCapture
    {
        private static AgentDesyncCaptureBuffer _buffer;
        private static readonly JArray Errors = new JArray();
        private static bool _armed, _installed;
        private static string _runId, _directory, _reason;
        private static long _attempts, _errorOverflow;
        private static double _captureMilliseconds, _exportMilliseconds, _spillMilliseconds;
        private static SimulationTickLease _active;
        private static JObject _trailingMessages;
        private static JObject _identity;
        private static AgentDesyncCaptureStorage _storage;
        private const long MaximumDiskBytes = 536870912, MaximumMetadataBytes = 33554432;
        private const int MaximumDiskFrames = 8192;

        internal static void Install(Harmony harmony)
        {
            if (_installed) return;
#if OS_MAC
            // Optional local-only helper; validates the exact native image before
            // observing consumption and writes. No helper is shipped in Release.
            AgentNativeConsumerTrace.Install(harmony);
#endif
            AgentDesyncMessages.Install(harmony);
            AgentDesyncCaptureHooks.Install(harmony);
            Application.quitting += OnQuitting;
            _installed = true;
        }

        private static void OnQuitting() => Freeze("application quitting");

        internal static JObject Configure(JObject args)
        {
            if (args == null) throw new ArgumentException("desync capture arguments required.");
            string operation = args.Value<string>("operation") ?? "arm";
            if (operation == "freeze") { Freeze(args.Value<string>("reason") ?? "requested"); return Status(); }
            if (operation == "disarm") { Freeze("disarmed"); return Status(); }
            if (operation != "arm") throw new ArgumentException("operation must be arm, freeze, or disarm.");
            string runId = args.Value<string>("runId");
            if (runId == null || !Regex.IsMatch(runId, "\\A[A-Za-z0-9][A-Za-z0-9_-]{0,79}\\z"))
                throw new ArgumentException("runId must be 1-80 ASCII letters, numbers, underscore or hyphen, starting with a letter or number.");
            int frames = args.Value<int?>("maxFrames") ?? 128;
            long bytes = args.Value<long?>("maxBytes") ?? 268435456;
            if (frames < 2 || frames > 1024 || bytes < 1048576 || bytes > 1073741824)
                throw new ArgumentException("maxFrames must be 2-1024; maxBytes must be 1 MiB-1 GiB.");
            long[] thermalWriterNetIds = AgentThermalWriterTrace.ValidateTargets(args["thermalWriterNetIds"]);
            if (_armed && _runId == runId) return Status();
            if (_armed) throw new InvalidOperationException("A different run is armed; freeze it before arming another run.");
            string root = Path.Combine(Application.persistentDataPath, "ONI_Together", "desync-captures");
            string directory = Path.Combine(root, runId + "-" + System.DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            _buffer = new AgentDesyncCaptureBuffer(frames, bytes) { Spill = Spill };
            _storage = new AgentDesyncCaptureStorage(directory, MaximumDiskBytes, MaximumMetadataBytes, MaximumDiskFrames);
            Errors.Clear(); _errorOverflow = 0; _attempts = 0;
            _captureMilliseconds = 0; _exportMilliseconds = 0; _spillMilliseconds = 0;
            _runId = runId; _directory = directory; _reason = null; _active = null; _trailingMessages = null;
            _identity = new JObject();
            CaptureIdentity("mod", typeof(AgentDesyncCapture).Assembly.Location);
            CaptureIdentity("game", typeof(Game).Assembly.Location);
            CaptureIdentity("firstpass", typeof(StateMachineUpdater).Assembly.Location);
            if (!_installed) Install(new Harmony("ONI_Together.DebugDesyncCapture"));
            AgentDesyncMessages.Reset(true);
            AgentThermalWriterTrace.SetTargets(thermalWriterNetIds);
            _armed = true;
            return Status();
        }

        internal static JObject Status() => new JObject
        {
            ["schemaVersion"] = 1, ["runId"] = _runId, ["armed"] = _armed,
            ["identity"] = _identity?.DeepClone(),
            ["enabled"] = _armed, ["frozen"] = !_armed && _directory != null,
            ["directory"] = _directory, ["manifestPath"] = _directory == null ? null : Path.Combine(_directory, "manifest.json"), ["reason"] = _reason,
            ["attemptedFrames"] = _attempts, ["retainedFrames"] = _buffer?.Frames.Count ?? 0,
            ["retainedBytes"] = _buffer?.Bytes ?? 0, ["maxFrames"] = _buffer?.MaximumFrames ?? 0,
            ["maxBytes"] = _buffer?.MaximumBytes ?? 0,
            ["dropped"] = Dropped(), ["errors"] = Errors.DeepClone(),
            ["persistedFrames"] = _storage?.Frames.Count ?? 0, ["diskBytes"] = _storage?.DiskBytes ?? 0, ["maxDiskBytes"] = MaximumDiskBytes,
            ["evicted"] = new JObject { ["frames"] = _storage?.EvictedFrames ?? 0, ["bytes"] = _storage?.EvictedBytes ?? 0 },
            ["captureMilliseconds"] = _captureMilliseconds, ["spillMilliseconds"] = _spillMilliseconds, ["exportMilliseconds"] = _exportMilliseconds,
        };

        internal static void BeginTick(SimulationTickLease lease)
        {
            if (!_armed || lease == null) return;
            _active = lease;
            CanonicalUpdaterEntryDispatch.BeginExecutionTrace();
            try { AgentDesyncMessages.BeginTick(lease.CanonicalGeneration.Value, lease.Tick); }
            catch (Exception error) { RecordError("messages/begin", error); }
            Capture(lease, "PreExecution", null);
        }

        internal static void EndTick(SimulationTickLease lease)
        {
            if (!_armed || lease == null) return;
            JObject messages = null;
            try { messages = AgentDesyncMessages.CaptureAndReset(); }
            catch (Exception error) { RecordError("messages", error); }
            Capture(lease, "PostExecution", messages);
            _active = null;
        }

        private static unsafe void Capture(SimulationTickLease lease, string phase, JObject messages)
        {
            var timer = Stopwatch.StartNew();
            long index = ++_attempts;
            try
            {
                string[] updaterEntryDispatchRows = Array.Empty<string>();
                bool updaterEntryDispatchTruncated = false;
                if (phase == "PostExecution")
                    updaterEntryDispatchRows = CanonicalUpdaterEntryDispatch.FinishExecutionTrace(
                        out updaterEntryDispatchTruncated);
                int width = Grid.WidthInCells, height = Grid.HeightInCells;
                if ((long)width * height * 15 > _buffer.MaximumBytes)
                    throw new InvalidOperationException("Grid alone exceeds maxBytes; no snapshot allocated.");
                byte[] grid = AgentDesyncCaptureBuffer.CopyGrid(width, height,
                    (IntPtr)Grid.elementIdx, (IntPtr)Grid.mass, (IntPtr)Grid.temperature,
                    (IntPtr)Grid.diseaseIdx, (IntPtr)Grid.diseaseCount);
                var diagnostics = new JObject
                {
                    ["clock"] = new JObject { ["unityTime"] = Time.time, ["unityDeltaTime"] = Time.deltaTime,
                        ["gameCycle"] = GameClock.Instance == null ? (int?)null : GameClock.Instance.GetCycle(),
                        ["gameSecondsInCycle"] = GameClock.Instance == null ? (float?)null : GameClock.Instance.GetTimeSinceStartOfCycle() },
                    ["messages"] = messages,
                    ["rng"] = phase == "PostExecution" ? TryDiagnostic("rng", CaptureRandomWindows) : null,
                    ["buckets"] = phase == "PostExecution" ? TryDiagnostic("buckets", () => AgentBucketLayoutQuery.CaptureCanonicalSummary()) : null,
                    ["state"] = TryDiagnostic("state", () => phase == "PostExecution"
                        ? AgentDesyncState.Capture() : AgentDesyncState.CaptureMinions()),
                    ["updaterEntryDispatch"] = phase == "PostExecution"
                        ? new JObject { ["rows"] = new JArray(updaterEntryDispatchRows), ["truncated"] = updaterEntryDispatchTruncated }
                        : null,
                    ["nativeStep"] = new JObject { ["schemaVersion"] = lease.NativeStepPlan.SchemaVersion, ["deltaTime"] = lease.NativeStepPlan.DeltaTime },
                };
                _buffer.Add(new AgentDesyncCaptureFrame
                {
                    Generation = lease.CanonicalGeneration.Value, Tick = lease.Tick,
                    Sequence = lease.LastExecutedSequence, CaptureIndex = index,
                    Width = width, Height = height, Phase = phase, Grid = grid,
                    Diagnostics = diagnostics.ToString(Formatting.None), CaptureMilliseconds = timer.Elapsed.TotalMilliseconds,
                });
            }
            catch (Exception error) { RecordError("capture/" + phase, error); }
            finally { _captureMilliseconds += timer.Elapsed.TotalMilliseconds; }
        }

        // Synchronous by design: the failure path may dispose the world immediately after this returns.
        // Failed exports retain the ring and remain retryable; successfully frozen evidence is never reset by session cleanup.
        internal static void Freeze(string reason)
        {
            if (!_armed || _buffer == null) return;
            _reason = reason;
            var timer = Stopwatch.StartNew();
            try
            {
                if (_trailingMessages == null) _trailingMessages = AgentDesyncMessages.CaptureAndReset();
                foreach (var frame in _buffer.Frames)
                    if (!Spill(frame)) { _buffer.DroppedFrames++; _buffer.DroppedBytes += frame.Bytes; }
                var frames = new JArray();
                foreach (var stored in _storage.Frames)
                {
                    var row = JObject.Parse(stored.Metadata);
                    row["gridFile"] = stored.GridFile;
                    row["baseGridFile"] = stored.BaseGridFile;
                    row["gridEncoding"] = stored.BaseGridFile == null ? "full-gzip" : "xor-gzip";
                    row["compressedBytes"] = stored.DiskBytes;
                    frames.Add(row);
                }
                _exportMilliseconds = timer.Elapsed.TotalMilliseconds;
                var manifest = Status();
                manifest["armed"] = false; manifest["enabled"] = false; manifest["frozen"] = true;
                manifest["createdUtc"] = System.DateTime.UtcNow.ToString("O");
                manifest["frames"] = frames;
                manifest["coverage"] = new JObject
                {
                    ["fullGrid"] = true, ["intervalTicks"] = 1,
                    ["phases"] = new JArray("PreExecution", "PostExecution"),
                    ["phaseBoundary"] = new JObject
                    {
                        ["PreExecution"] = "After BeginSimEveryTick/sink.Begin (commands may already have executed), before Game.SimEveryTick body; not the protocol state-hash PreExecution seal.",
                        ["PostExecution"] = "After Game.SimEveryTick, component cleanup and random-window close, before sink.Complete.",
                        ["outsideExecutionMessages"] = "Keep their observed original generation/tick/phase stamps; do not assign them retroactively to the next execution window.",
                    },
                    ["gridEncoding"] = "little-endian contiguous arrays: elementIdx:u16,mass:f32,temperature:f32,diseaseIdx:u8,diseaseCount:i32; gzip full or XOR against baseGridFile; no header; max 32 frames per keyframe group",
                    ["complete"] = frames.Count > 0 && Errors.Count == 0 && _errorOverflow == 0 && _buffer.DroppedFrames == 0,
                    ["retainedWindowOnly"] = _storage.EvictedFrames > 0,
                    ["retainedFrames"] = frames.Count, ["attemptedFrames"] = _attempts,
                    ["nativeAppliedReadbackSnapshots"] = false,
                    ["bucketSummary"] = true, ["bucketOrder"] = "sampled; completeness and identity limits are in each diagnostics.state.bucketOrder", ["randomWindowsEachTick"] = true, ["allGameComponentState"] = false,
                    ["minimumThirtyTickWindow"] = frames.Cast<JObject>().GroupBy(frame => frame.Value<long>("canonicalGeneration") + ":" + frame.Value<long>("tick")).Count(group => group.Count() == 2) >= 30,
                };
                manifest["diagnostics"] = new JObject { ["trailingMessages"] = _trailingMessages.DeepClone() };
                File.WriteAllText(Path.Combine(_directory, "manifest.json"), manifest.ToString(Formatting.None));
                _armed = false; _active = null;
                AgentDesyncMessages.Reset(false);
            }
            catch (Exception error)
            {
                RecordError("export", error);
                // A partial directory has no manifest; write an explicit failure marker when possible.
                try { if (_directory != null) File.WriteAllText(Path.Combine(_directory, "export-error.json"), Status().ToString()); }
                catch (Exception markerError) { RecordError("export-error-marker", markerError); }
            }
            finally { _exportMilliseconds = timer.Elapsed.TotalMilliseconds; }
        }

        private static bool Spill(AgentDesyncCaptureFrame frame)
        {
            var timer = Stopwatch.StartNew();
            try
            {
                var metadata = new JObject
                {
                    ["canonicalGeneration"] = frame.Generation, ["tick"] = frame.Tick,
                    ["phase"] = frame.Phase, ["sequence"] = frame.Sequence, ["ordinal"] = 0,
                    ["captureIndex"] = frame.CaptureIndex,
                    ["width"] = frame.Width, ["height"] = frame.Height,
                    ["gridBytes"] = frame.Grid.Length, ["captureMilliseconds"] = frame.CaptureMilliseconds,
                    ["spillMilliseconds"] = timer.Elapsed.TotalMilliseconds,
                    ["diagnostics"] = JObject.Parse(frame.Diagnostics),
                };
                _storage.Add(frame, metadata.ToString(Formatting.None));
                var stored = _storage.Frames.LastOrDefault();
                if (stored != null && stored.CaptureIndex == frame.CaptureIndex)
                {
                    metadata["spillMilliseconds"] = timer.Elapsed.TotalMilliseconds;
                    stored.Metadata = metadata.ToString(Formatting.None);
                }
                return true;
            }
            catch (Exception error) { RecordError("spill/" + frame.CaptureIndex, error); return false; }
            finally { _spillMilliseconds += timer.Elapsed.TotalMilliseconds; }
        }

        private static void CaptureIdentity(string name, string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                using (var hash = SHA256.Create())
                    _identity[name + "Sha256"] = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                _identity[name + "Path"] = path;
            }
            catch (Exception error) { RecordError("identity/" + name, error); }
        }

        private static JToken TryDiagnostic(string name, Func<JToken> capture)
        {
            try { return capture(); }
            catch (Exception error) { RecordError("diagnostic/" + name, error); return null; }
        }

        private static JObject CaptureRandomWindows()
        {
            var result = new JObject();
            foreach (var contributor in CanonicalRandomWindowObservation.Contributors)
            {
                var payload = contributor.CaptureCanonicalState();
                result[contributor.ContributorId] = payload == null ? null : Convert.ToBase64String(payload.ToArray());
            }
            return result;
        }

        private static JObject Dropped() => new JObject
        {
            ["frames"] = _buffer?.DroppedFrames ?? 0, ["bytes"] = _buffer?.DroppedBytes ?? 0,
            ["errors"] = _errorOverflow,
        };

        private static void RecordError(string stage, Exception error)
        {
            if (Errors.Count >= 32) { _errorOverflow++; return; }
            string message = error.Message ?? "";
            Errors.Add(new JObject { ["stage"] = stage, ["type"] = error.GetType().Name,
                ["message"] = message.Length > 2048 ? message.Substring(0, 2048) : message,
                ["canonicalGeneration"] = _active?.CanonicalGeneration.Value,
                ["tick"] = _active?.Tick, ["attempt"] = _attempts });
        }
    }
}
#endif
