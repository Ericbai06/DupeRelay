#if OS_MAC
using System;
using System.Runtime.InteropServices;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalNativeElementChunkInfoMac
    {
        private const string Library = "/usr/lib/libSystem.B.dylib";
        private static readonly object Gate = new();
        private static readonly CanonicalNativeElementChunkInfoPatch Patch = new();
        private static bool _logged;

        // Caller has checked SHA256, architecture and live LC_UUID, and has
        // not entered native Sim.Start / Thread.Start. The five-byte write is
        // deliberately not a runtime hot-patch. The RX wrapper lives as long as
        // SimDLL and is verified on every later world start.
        internal static void Install(IntPtr verifiedImage)
        {
            lock (Gate)
            {
                Patch.Install(verifiedImage.ToInt64(), new Memory());
                if (!_logged)
                {
                    _logged = true;
                    Diagnostics.ProductionLog.Log("[native-thermal-initialization] installed"
                        + " callsite=0x148f7 original=e8840e0000 append=0x15780"
                        + " growth-and-accumulation=verified new-delta=positive-zero arch=x86_64");
                }
            }
        }

        private sealed class Memory : ICanonicalNativeCodeMemory
        {
            private readonly uint _task = TaskSelf();
            private readonly int _page = PageSize();

            public byte[] Read(long address, int count)
                => CanonicalNativeSeedMac.ReadMemory(new IntPtr(address), count);

            public long AllocateNear(long callAddress)
            {
                if (_page <= 0 || (_page & (_page - 1)) != 0)
                    throw new InvalidOperationException("Native thermal patch page size is invalid.");
                long origin = callAddress & ~((long)_page - 1);
                // FIXED=0, never OVERWRITE: occupied pages are left untouched.
                // Probe both directions in 64 KiB steps, strictly within rel32.
                long stride = Math.Max(65536, _page);
                for (long distance = stride; distance < int.MaxValue - stride; distance += stride)
                foreach (int sign in new[] { 1, -1 })
                {
                    long candidate = checked(origin + sign * distance);
                    if (candidate <= 0) continue;
                    ulong address = (ulong)candidate;
                    int result = Allocate(_task, ref address, (ulong)_page, 0);
                    if (result == 3) continue; // KERN_NO_SPACE at this fixed page
                    Check(result, "allocate nearby wrapper");
                    if (address != (ulong)candidate)
                    {
                        Check(Free(_task, address, (ulong)_page), "release unexpected allocation");
                        throw new InvalidOperationException("Native thermal fixed allocation moved.");
                    }
                    return candidate;
                }
                throw new InvalidOperationException("Native thermal patch has no free page within rel32 reach.");
            }

            public void Write(long address, byte[] bytes)
            {
                if (address <= 0 || bytes == null || bytes.Length == 0 || bytes.Length > _page)
                    throw new InvalidOperationException("Native thermal code write is invalid.");
                GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    Check(WriteBytes(_task, (ulong)address,
                        unchecked((ulong)pin.AddrOfPinnedObject().ToInt64()), (uint)bytes.Length), "write code");
                }
                finally { pin.Free(); }
            }

            public void Protect(long address, int count, bool executable, bool copy)
            {
                if (address <= 0 || count <= 0)
                    throw new InvalidOperationException("Native thermal protection range is invalid.");
                long first = address & ~((long)_page - 1);
                long end = checked((checked(address + count) + _page - 1) & ~((long)_page - 1));
                // VM_PROT_READ | (EXECUTE or WRITE); COPY permits private COW
                // modification of the verified image's otherwise RX text page.
                int protection = 1 | (executable ? 4 : 2) | (copy ? 0x10 : 0);
                Check(ProtectPages(_task, (ulong)first, (ulong)(end - first), 0, protection), "protect code");
            }

            public void Deallocate(long address)
                => Check(Free(_task, (ulong)address, (ulong)_page), "release wrapper");

            public void FlushInstructions(long address, int count)
                => InvalidateInstructions(new IntPtr(address), (UIntPtr)(uint)count);
        }

        private static uint TaskSelf()
        {
            IntPtr slot = Symbol(new IntPtr(-2), "mach_task_self_");
            if (slot == IntPtr.Zero) throw new InvalidOperationException("Native thermal patch task port is missing.");
            return unchecked((uint)Marshal.ReadInt32(slot));
        }

        private static void Check(int result, string operation)
        {
            if (result != 0) throw new InvalidOperationException("Native thermal patch " + operation + " failed (" + result + ").");
        }

        [DllImport(Library, EntryPoint = "getpagesize")]
        private static extern int PageSize();
        [DllImport(Library, EntryPoint = "dlsym")]
        private static extern IntPtr Symbol(IntPtr handle, string name);
        [DllImport(Library, EntryPoint = "mach_vm_allocate")]
        private static extern int Allocate(uint task, ref ulong address, ulong size, int flags);
        [DllImport(Library, EntryPoint = "mach_vm_deallocate")]
        private static extern int Free(uint task, ulong address, ulong size);
        [DllImport(Library, EntryPoint = "mach_vm_protect")]
        private static extern int ProtectPages(uint task, ulong address, ulong size, int maximum, int protection);
        [DllImport(Library, EntryPoint = "mach_vm_write")]
        private static extern int WriteBytes(uint task, ulong address, ulong data, uint count);
        [DllImport(Library, EntryPoint = "sys_icache_invalidate")]
        private static extern void InvalidateInstructions(IntPtr address, UIntPtr count);
    }
}
#endif
