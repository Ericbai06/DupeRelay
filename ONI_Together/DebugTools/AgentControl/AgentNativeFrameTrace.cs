#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
    internal static class AgentNativeFrameTrace
    {
        private static readonly AgentNativeFrameCounters Counters = new();
        private static bool _enabled;
        private static string _error;
        private static JArray _regions = new();
        private static JObject _submittedClock = new();
        private const int InitialSubmissionLimit = 8;
        private static JArray _initialSubmissions = new();
        private static JArray _initialClockUpdates = new();

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(SimMessages), nameof(SimMessages.NewGameFrame)),
                postfix: new HarmonyMethod(typeof(AgentNativeFrameTrace), nameof(NewFramePostfix)));
            harmony.Patch(AccessTools.Method(typeof(Sim), nameof(Sim.HandleMessage),
                    new[] { typeof(SimMessageHashes), typeof(int), typeof(byte[]) }),
                postfix: new HarmonyMethod(typeof(AgentNativeFrameTrace), nameof(ReadbackPostfix)));
            harmony.Patch(AccessTools.Method(typeof(GameClock), nameof(GameClock.Sim33ms)),
                prefix: new HarmonyMethod(typeof(AgentNativeFrameTrace), nameof(ClockUpdatePrefix)));
        }

        internal static void Reset(bool enabled)
        {
            _enabled = enabled;
            _error = null;
            _regions = new JArray();
            _submittedClock = new JObject();
            _initialSubmissions = new JArray();
            _initialClockUpdates = new JArray();
            Counters.Reset();
        }

        /// <summary>
        /// The part that moves tick to tick, for one cell sample.
        /// </summary>
        /// <remarks>
        /// The first submissions and clock callbacks are deliberately not here.
        /// They were, and since every sample deep-cloned both, a sustained
        /// capture repeated the same two blocks 256 times: after about fifteen
        /// minutes the cell_samples response passed the 1 MiB control ceiling
        /// and both peers answered response_too_large, which caps exactly the
        /// sustained physical sampling this probe exists to support. They are
        /// recorded once and read once, from <see cref="CaptureSessionStart"/>.
        /// </remarks>
        internal static JObject Capture()
        {
            JObject result = Counters.Capture();
            result["error"] = _error;
            result["regions"] = _regions.DeepClone();
            result["submittedClock"] = _submittedClock.DeepClone();
            result["currentClock"] = CaptureClock();
            return result;
        }

        /// <summary>
        /// The first eight native submissions and GameClock callbacks of this
        /// capture, which describe how the world started rather than where it
        /// is now, and so are read once beside the samples.
        /// </summary>
        internal static JObject CaptureSessionStart()
        {
            return new JObject
            {
                ["initialSubmissions"] = _initialSubmissions.DeepClone(),
                ["initialClockUpdates"] = _initialClockUpdates.DeepClone(),
            };
        }

        private static void NewFramePostfix(
            float elapsed_seconds, List<Game.SimActiveRegion> activeRegions)
        {
            if (!_enabled) return;
            try
            {
                Counters.Submitted(elapsed_seconds);
                _submittedClock = CaptureClock();
                _regions = new JArray(activeRegions.Select(region => new JObject
                {
                    ["minX"] = region.region.first.x, ["minY"] = region.region.first.y,
                    ["maxX"] = region.region.second.x, ["maxY"] = region.region.second.y,
                    ["sunlight"] = region.currentSunlightIntensity,
                    ["cosmicRadiation"] = region.currentCosmicRadiationIntensity,
                }));
                if (_initialSubmissions.Count < InitialSubmissionLimit)
                    _initialSubmissions.Add(new JObject
                    {
                        ["dt"] = elapsed_seconds,
                        ["clock"] = _submittedClock.DeepClone(),
                        ["regions"] = _regions.DeepClone(),
                    });
            }
            catch (Exception error) { _error = error.Message; }
        }

        private static void ReadbackPostfix(SimMessageHashes sim_msg_id, IntPtr __result)
        {
            if (!_enabled || sim_msg_id != SimMessageHashes.PrepareGameData
                || __result == IntPtr.Zero) return;
            try
            {
                // GameDataUpdate is sequential, Pack=4; its first member is
                // the native batch's numFramesProcessed (verified in U59).
                Counters.Processed(Marshal.ReadInt32(__result));
            }
            catch (Exception error) { _error = error.Message; }
        }

        private static void ClockUpdatePrefix(float dt)
        {
            if (!_enabled || _initialClockUpdates.Count >= InitialSubmissionLimit) return;
            try
            {
                _initialClockUpdates.Add(new JObject
                {
                    ["dt"] = dt, ["before"] = CaptureClock(),
                    ["nativeFrames"] = Counters.Capture(),
                });
            }
            catch (Exception error) { _error = error.Message; }
        }

        private static JObject CaptureClock()
            => GameClock.Instance == null ? new JObject() : new JObject
            {
                ["cycle"] = GameClock.Instance.GetCycle(),
                ["secondsInCycle"] = GameClock.Instance.GetTimeSinceStartOfCycle(),
                ["phase"] = GameClock.Instance.GetCurrentCycleAsPercentage(),
                ["scheduler"] = CaptureClockScheduler(),
            };

        private static JObject CaptureClockScheduler()
        {
            var manager = SimAndRenderScheduler.instance.sim33ms;
            if (!manager.updaterHandles.TryGetValue(GameClock.Instance, out var handle))
                return new JObject { ["registered"] = false };
            var bucket = (UpdateBucketWithUpdater<ISim33ms>)handle.bucket;
            var entry = bucket.entries.GetData(handle.handle);
            var group = StateMachineUpdater.Instance.bucketGroups[(int)UpdateRate.SIM_33ms];
            return new JObject
            {
                ["registered"] = true, ["bucketName"] = bucket.name,
                ["bucketFrame"] = bucket.frame,
                ["lastUpdateTime"] = entry.lastUpdateTime,
                ["nextUpdateIndex"] = group.nextUpdateIndex,
                ["frameTime"] = group.GetFrameTime(bucket.frame),
                ["accumulatedTime"] = group.accumulatedTime,
            };
        }
    }

    internal sealed class AgentNativeFrameCounters
    {
        private long _issued, _positiveIssued, _processed, _prepareCalls;
        private int _lastBatch;
        private float _lastDt;

        internal void Reset()
        {
            _issued = _positiveIssued = _processed = _prepareCalls = 0;
            _lastBatch = 0;
            _lastDt = 0;
        }

        internal void Submitted(float dt)
        {
            _issued++;
            if (dt > 0) _positiveIssued++;
            _lastDt = dt;
        }

        internal void Processed(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            _prepareCalls++;
            _processed += count;
            _lastBatch = count;
        }

        internal JObject Capture() => new JObject
        {
            ["issued"] = _issued, ["positiveIssued"] = _positiveIssued,
            ["processed"] = _processed, ["prepareCalls"] = _prepareCalls,
            ["lastBatch"] = _lastBatch, ["lastDt"] = _lastDt,
        };
    }
}
#endif
