using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using KMod;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Presentation;
using PeterHan.PLib.Database;
using PeterHan.PLib.Core;
using PeterHan.PLib.Options;
using UnityEngine;

namespace ONI_Together
{
    public sealed class MultiplayerMod : UserMod2
    {
        public static readonly Dictionary<string, AssetBundle> LoadedBundles = new();

        public static System.Action OnPostSceneLoaded;
        public static Harmony Harmony;
        public static bool UseSteamOverlay = true;
        public static int MainThreadId { get; private set; }
        public static SynchronizationContext MainThread { get; private set; }

        public override void OnLoad(Harmony harmony)
        {
            Harmony = harmony;
            PUtil.InitLibrary(false);
            Localization.RegisterForTranslation(typeof(STRINGS));
            LocString.CreateLocStringKeys(typeof(STRINGS), null);
            new PLocalization().Register(typeof(MultiplayerMod).Assembly);
            new POptions().RegisterOptions(this, typeof(Configuration));
            base.OnLoad(harmony);

            Diagnostics.DesyncReport.BindDirectory(Application.persistentDataPath);
            MultiplayerBootstrapConfiguration configuration =
                ProductionProcessTopology.CreateConfiguration(
                    harmony,
                    new MultiplayerDurableStorageRoot(
                        Application.persistentDataPath));
            MultiplayerRuntimeBootstrap.Configure(configuration);
            MultiplayerRuntimeBootstrap.Install();

#if DEBUG
            Debug.Log("[U8-probe] MultiplayerMod.OnLoad before runtime diagnostics.");
            RuntimeDiagnosticsBootstrap.Initialize();
            Debug.Log("[U8-probe] MultiplayerMod.OnLoad after runtime diagnostics.");
#endif
        }

        public override void OnAllModsLoaded(
            Harmony harmony,
            IReadOnlyList<Mod> mods)
        {
            base.OnAllModsLoaded(harmony, mods);
            MainThreadId = Thread.CurrentThread.ManagedThreadId;
            MainThread = SynchronizationContext.Current;
        }
    }
}
