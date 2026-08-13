#if DEBUG
using System.Collections;
using UnityEngine;

namespace ONI_Together.Diagnostics
{
    /// <summary>
    /// Stamps the frame's phase boundaries so the time outside Game.Update can
    /// be attributed.
    /// </summary>
    /// <remarks>
    /// Measurement said 118.6ms of a 122.2ms frame runs outside Game.Update,
    /// on a main thread that `sample` shows is 99% CPU-busy (0.8% in mach_msg,
    /// nothing in GPU or IO waits). So it is real work, in a part of the frame
    /// the mod's own timers never covered. Unity gives three more boundaries
    /// for free -- LateUpdate, end of frame, and the next Update -- and those
    /// split the remainder into other components' LateUpdate, rendering, and
    /// everything Unity does between frames.
    ///
    /// Script execution order is not pinned, so "LateUpdate" here means this
    /// component's LateUpdate, somewhere in that phase. Coarse is enough: the
    /// question is which third of the frame holds 118ms, not which millisecond.
    /// </remarks>
    internal sealed class FrameProbe : MonoBehaviour
    {
        private static FrameProbe _instance;

        /// <summary>
        /// Debug builds only. A release build carries no probe GameObject and
        /// no per-frame coroutine, and the call site compiles away with it.
        /// </summary>
        [System.Diagnostics.Conditional("DEBUG")]
        internal static void EnsureInstalled()
        {
            if (_instance != null) return;
            var host = new GameObject("ONI_Together_FrameProbe");
            DontDestroyOnLoad(host);
            _instance = host.AddComponent<FrameProbe>();
        }

        private void OnEnable() => StartCoroutine(StampEndOfFrame());

        private void LateUpdate() => RuntimeTelemetry.RecordLateUpdate();

        private IEnumerator StampEndOfFrame()
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (true)
            {
                yield return endOfFrame;
                RuntimeTelemetry.RecordEndOfFrame();
            }
        }
    }
}
#endif
