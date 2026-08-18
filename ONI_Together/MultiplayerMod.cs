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
        public static Harmony Harmony;

        public override void OnLoad(Harmony harmony)
        {
            Harmony = harmony;
            PUtil.InitLibrary(false);
            Localization.RegisterForTranslation(typeof(STRINGS));
            LocString.CreateLocStringKeys(typeof(STRINGS), null);
            new PLocalization().Register(typeof(MultiplayerMod).Assembly);
            new POptions().RegisterOptions(this, typeof(Configuration));
            // Before anything materialises Configuration.Instance, so a config
            // written by an older build stops carrying keys this build has no
            // setting for.
            Configuration.PruneRetiredSettings();
            base.OnLoad(harmony);

            Diagnostics.DesyncReport.BindDirectory(Application.persistentDataPath);
            Diagnostics.ProcessExitTrace.Install();
            MultiplayerBootstrapConfiguration configuration =
                ProductionProcessTopology.CreateConfiguration(
                    harmony,
                    new MultiplayerDurableStorageRoot(
                        Application.persistentDataPath));
            MultiplayerRuntimeBootstrap.Configure(configuration);
            MultiplayerRuntimeBootstrap.Install();

#if DEBUG
            RuntimeDiagnosticsBootstrap.Initialize();
#endif
        }
    }
}
