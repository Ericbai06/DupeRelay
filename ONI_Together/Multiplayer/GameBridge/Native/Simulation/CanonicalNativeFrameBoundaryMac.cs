#if OS_MAC
using System;
using System.Runtime.InteropServices;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalNativeFrameBoundaryMac
    {
        // Audited x86_64 SimDLL: GameSync's RIP-relative reference at 0x4df8
        // resolves gFrameSync to 0x9e480. Bind only after the existing image
        // SHA256, UUID and architecture checks have succeeded.
        private const int FrameSyncOffset = 0x9e480;
        private static IntPtr _frameSync;

        internal static void BindVerifiedImage(IntPtr image)
        {
            if (image == IntPtr.Zero) throw new ArgumentException("Missing native image.");
            _frameSync = IntPtr.Add(image, FrameSyncOffset);
            CanonicalNativeSeedMac.ReadMemory(_frameSync, 0xf8);
        }

        internal static void WaitBeforeSubmission()
            => ExecuteAtReadyBoundary(null);

        /// <summary>
        /// Runs synchronous native-buffer work while the worker is parked at
        /// its ready boundary. The callback must not call GameSync, submit a
        /// frame, wait for networking, or change the ready predicate. This
        /// lock does not establish which canonical tick the worker represents;
        /// callers must establish that separately before applying a repair.
        /// </summary>
        internal static void ExecuteAtReadyBoundary(System.Action operation)
        {
            if (_frameSync == IntPtr.Zero)
                throw new InvalidOperationException("Native frame boundary has no verified image.");
            ExecuteWhenReady(_frameSync, operation);
        }

        internal static void WaitForReady(IntPtr frameSync)
            => ExecuteWhenReady(frameSync, null);

        internal static void ExecuteWhenReady(IntPtr frameSync, System.Action operation)
        {
            if (frameSync == IntPtr.Zero)
                throw new ArgumentException("Missing native frame synchronization memory.", nameof(frameSync));
            IntPtr mutex = IntPtr.Add(frameSync, 0x18);
            IntPtr condition = IntPtr.Add(frameSync, 0x58);
            Check(MutexLock(mutex), "lock");
            try
            {
                if (Marshal.ReadByte(frameSync, 0x11) != 1)
                    throw new InvalidOperationException("Native frame buffers are not initialized.");
                // The original GameSync waits on this same predicate *after*
                // NewGameFrame has replaced the shared region vector. Waiting
                // first prevents that overwrite. Do not exchange buffers, reset
                // ready, or notify the simulation: GameSync still owns those
                // operations and retains the game's one-frame readback latency.
                while (Marshal.ReadByte(frameSync, 0x10) == 0)
                    Check(ConditionWait(condition, mutex), "wait");
                operation?.Invoke();
            }
            finally { Check(MutexUnlock(mutex), "unlock"); }
        }

        private static void Check(int error, string operation)
        {
            if (error != 0)
                throw new InvalidOperationException("Native frame " + operation + " failed: " + error + ".");
        }

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "pthread_mutex_lock")]
        private static extern int MutexLock(IntPtr mutex);
        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "pthread_mutex_unlock")]
        private static extern int MutexUnlock(IntPtr mutex);
        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "pthread_cond_wait")]
        private static extern int ConditionWait(IntPtr condition, IntPtr mutex);
    }
}
#endif
