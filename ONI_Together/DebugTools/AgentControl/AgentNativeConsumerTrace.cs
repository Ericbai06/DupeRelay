#if DEBUG && OS_MAC
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.DebugTools.AgentControl
{
    // TEMPORARY: source-backed native consumer investigation. Remove before freeze.
    internal static class AgentNativeConsumerTrace
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int InstallTrace(string library, string log);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void MarkWorld();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void MarkSubmission(long generation, long tick, int sub, double clock);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void MarkIdentity(int handle, int id, string prefabJson);
        private static MarkIdentity _identity;
        private static MarkWorld _world;
        private static MarkSubmission _submission;
        private static bool _installed;
        private static readonly FieldInfo Runtime = AccessTools.Field(typeof(NativeHarmonyBootstrap), "_runtime");

        internal static void Install(Harmony harmony)
        {
            if (_installed) return;
            string helper = Path.Combine(Path.GetDirectoryName(typeof(AgentNativeConsumerTrace).Assembly.Location), "ONINativeTrace.dylib");
            if (!File.Exists(helper)) return;
            LoadNativeImage();
            string native = null;
            for (uint i = 0; i < ImageCount(); i++)
            {
                string candidate = Marshal.PtrToStringAnsi(ImageName(i));
                if (candidate != null && Path.GetFileName(candidate) == "SimDLL")
                {
                    if (native != null) throw new InvalidOperationException("Multiple SimDLL images.");
                    native = candidate;
                }
            }
            if (native == null) throw new InvalidOperationException("SimDLL image unavailable.");
            using (var stream = File.OpenRead(native))
            using (var sha = SHA256.Create())
            {
                string digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (digest != CanonicalNativeSeedMac.BinarySha256)
                    throw new InvalidOperationException("Consumer trace refuses an unaudited native image.");
            }
            IntPtr handle = Open(helper, 2);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Consumer trace load failed: " + Marshal.PtrToStringAnsi(Error()));
            var install = Marshal.GetDelegateForFunctionPointer<InstallTrace>(Symbol(handle, "ONITraceInstall"));
            _identity = Marshal.GetDelegateForFunctionPointer<MarkIdentity>(Symbol(handle, "ONITraceIdentity"));
            _world = Marshal.GetDelegateForFunctionPointer<MarkWorld>(Symbol(handle, "ONITraceWorld"));
            _submission = Marshal.GetDelegateForFunctionPointer<MarkSubmission>(Symbol(handle, "ONITraceStamp"));
            string log = Path.Combine(Path.GetTempPath(), "oni-native-consumer-" + Process.GetCurrentProcess().Id + "-" + System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".jsonl");
            int result = install(native, log);
            if (result != 0) throw new InvalidOperationException("Consumer trace install failed " + result + "; " + log);
            // No spatial filter: the first differing cell changes across runs.
            // The helper bounds events per native frame and reports truncation.
            AgentWorkTransitionTrace.Install(harmony, log + ".work.jsonl");
            AgentThermalRegulatorTrace.Install(harmony);
            harmony.Patch(AccessTools.Method(typeof(Sim), nameof(Sim.Start)),
                prefix: new HarmonyMethod(typeof(AgentNativeConsumerTrace), nameof(StartPrefix)));
            harmony.Patch(AccessTools.Method(typeof(SimMessages), nameof(SimMessages.NewGameFrame)),
                prefix: new HarmonyMethod(typeof(AgentNativeConsumerTrace), nameof(SubmitPrefix)));
            harmony.Patch(AccessTools.Method(typeof(SimTemperatureTransfer), "OnSimRegistered", new[] { typeof(int) }),
                postfix: new HarmonyMethod(typeof(AgentNativeConsumerTrace), nameof(RegisteredPostfix)));
            _installed = true;
            UnityEngine.Debug.Log("[native-consumer-trace] " + log);
        }

        private static void RegisteredPostfix(SimTemperatureTransfer __instance, int handle)
        {
            if (__instance != null && __instance.SimHandle == handle && Sim.IsValidHandle(handle))
                RecordIdentity(__instance, handle);
        }

        internal static void RecordIdentity(SimTemperatureTransfer transfer, int handle)
        {
            if (!_installed || transfer == null) return;
            KPrefabID prefab = transfer.GetComponent<KPrefabID>();
            _identity(handle, prefab == null ? -1 : prefab.InstanceID,
                Newtonsoft.Json.JsonConvert.ToString(prefab == null ? "?" : prefab.PrefabTag.ToString()));
        }

        private static unsafe void LoadNativeImage()
        {
            // Main menu has not loaded SimDLL yet. Resolve it through the game
            // importer, using its read-only system-info API, before installing.
            Sim.SYSINFO_Acquire();
            Sim.SYSINFO_Release();
        }

        private static void StartPrefix() { _world(); }

        private static void SubmitPrefix()
        {
            object runtime = Runtime.GetValue(null);
            var simulation = runtime == null ? null : (NativeSimulationLoopAdapter)
                AccessTools.Property(runtime.GetType(), "Simulation").GetValue(runtime);
            var lease = simulation?.ActiveCanonicalLease;
            _submission(lease?.CanonicalGeneration.Value ?? 0, lease?.Tick ?? -1,
                simulation == null ? -1 : simulation.NativeState.CurrentSimSubTick,
                GameClock.Instance == null ? -1 : GameClock.Instance.GetTimeSinceStartOfCycle());

        }

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlopen")]
        private static extern IntPtr Open(string path, int flags);
        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlsym")]
        private static extern IntPtr Symbol(IntPtr handle, string name);
        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlerror")]
        private static extern IntPtr Error();
        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "_dyld_image_count")]
        private static extern uint ImageCount();
        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "_dyld_get_image_name")]
        private static extern IntPtr ImageName(uint index);
    }
}
#endif
