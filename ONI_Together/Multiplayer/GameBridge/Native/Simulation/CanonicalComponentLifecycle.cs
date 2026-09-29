using System;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalComponentLifecycle
    {
        private static KComponents _components;

        internal static bool AllowOriginalLifecycle() => !CanonicalSessionWindow.IsOpen;

        internal static bool SpawnUpdatePrefix(KComponentSpawn __instance)
        {
            if (!CanonicalSessionWindow.IsOpen) return true;
            // The original Update has only the two lifecycle calls and this
            // render call. Presentation keeps running on Unity's frame clock.
            __instance.comps.RenderEveryTick(Time.deltaTime);
            return false;
        }

        internal static void Begin()
        {
            if (_components != null) throw new InvalidOperationException("Component lifecycle tick is already open.");
            _components = KComponentSpawn.instance?.comps
                ?? throw new InvalidOperationException("Canonical component manager is unavailable.");
            CanonicalSubStepWindow.Open();
            try
            {
                KComponentCleanUp.SetInCleanUpPhase(true);
                _components.CleanUp();
                KComponentCleanUp.SetInCleanUpPhase(false);
                _components.Spawn();
            }
            catch { Abort(); throw; }
            finally { CanonicalSubStepWindow.Close(); }
        }

        internal static void End()
        {
            KComponents components = _components
                ?? throw new InvalidOperationException("Component lifecycle tick is not open.");
            CanonicalSubStepWindow.Open();
            try
            {
                KComponentCleanUp.SetInCleanUpPhase(true);
                components.CleanUp();
                // Unity destroys objects at the end of the rendered frame.
                // Their OnCleanUp callbacks must remove component payloads
                // while those objects still exist, as the native cleanup pump
                // does. Begin switches back to deferred removal for simulation.
                _components = null;
            }
            catch { Abort(); throw; }
            finally { CanonicalSubStepWindow.Close(); }
        }

        internal static void Abort()
        {
            _components = null;
            KComponentCleanUp.SetInCleanUpPhase(false);
        }

        internal static void ResetWorld() => Abort();
    }
}
