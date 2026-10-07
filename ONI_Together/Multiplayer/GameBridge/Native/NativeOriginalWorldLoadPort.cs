using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Runtime;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeOriginalWorldLoadPort : IOriginalWorldLoadPort
    {
        public bool TryLoad(SaveArtifactIdentity artifact)
        {
            if (artifact == null || string.IsNullOrWhiteSpace(artifact.SourcePath))
                return false;
            try
            {
                SaveLoader.SetActiveSaveFilePath(artifact.SourcePath);
                SessionLoadingProgress.SetStage(SessionLoadingStage.LoadingWorld);
                LoadingOverlay.Load(LoadOriginalWorld);
                return true;
            }
            catch (Exception error)
            {
                SessionLoadingProgress.SetStage(SessionLoadingStage.Failed);
                ProductionLog.LogError(
                    "Original save load failed closed: "
                    + error.GetBaseException().Message);
                return false;
            }
        }

        private static void LoadOriginalWorld()
        {
            Time.timeScale = 0f;
            NativeWorldReloadWindow.Enter();
            SaveLoader.LoadScene();
        }
    }
}
