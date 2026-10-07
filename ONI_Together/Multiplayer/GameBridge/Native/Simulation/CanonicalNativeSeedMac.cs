#if OS_MAC
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>The one audited macOS SimDLL ABI; unsupported images stop the load.</summary>
    internal static class CanonicalNativeSeedMac
    {
        internal const string BinarySha256 =
            "d332d15417d4c6c32786682aa9b020dd43fde1839b19b5bcc985160a4fea5145";
        internal const string BinaryUuid = "d3dee56eadca35a1bd11fd729d8bd7af";
        private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
        private const uint MachO64 = 0xfeedfacf;
        private const int CpuX64 = 0x01000007;
        private const int MaxLoadCommandBytes = 1024 * 1024;

        internal static void Apply(int width, int height)
        {
            if (IntPtr.Size != 8 || !BitConverter.IsLittleEndian)
                throw new InvalidOperationException("Canonical native seed: unsupported process architecture.");
            string path = null;
            IntPtr header = IntPtr.Zero;
            uint count = ImageCount();
            for (uint i = 0; i < count; i++)
            {
                string candidate = Marshal.PtrToStringAnsi(ImageName(i));
                if (candidate == null || Path.GetFileName(candidate) != "SimDLL") continue;
                if (path != null)
                    throw new InvalidOperationException("Canonical native seed: multiple SimDLL images are loaded.");
                path = candidate;
                header = ImageHeader(i);
            }
            if (path == null || header == IntPtr.Zero)
                throw new InvalidOperationException("Canonical native seed: loaded SimDLL image is unavailable.");

            byte[] liveHeader = ReadMemory(header, 32);
            int commandBytes = LoadCommandByteCount(liveHeader);
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                byte[] fileHeader = new byte[8];
                if (stream.Read(fileHeader, 0, fileHeader.Length) != fileHeader.Length
                    || BitConverter.ToUInt32(fileHeader, 0) != MachO64
                    || BitConverter.ToInt32(fileHeader, 4) != CpuX64)
                    throw new InvalidOperationException("Canonical native seed: loaded image and file architecture differ.");
                stream.Position = 0;
                string digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (!string.Equals(digest, BinarySha256, StringComparison.Ordinal))
                    throw new InvalidOperationException("Canonical native seed: unverified SimDLL SHA256 " + digest + ".");
            }
            // A file replaced after loading could have the expected SHA while
            // the process still holds an older image. LC_UUID is immutable
            // loader metadata and binds that image to the audited file version.
            byte[] liveImage = new byte[32 + commandBytes];
            Buffer.BlockCopy(liveHeader, 0, liveImage, 0, 32);
            if (commandBytes > 0)
                Buffer.BlockCopy(ReadMemory(IntPtr.Add(header, 32), commandBytes),
                    0, liveImage, 32, commandBytes);
            ValidateImageUuid(liveImage);
            CanonicalNativeElementChunkInfoMac.Install(header);

            // RTLD_NOW | RTLD_NOLOAD: resolve the existing image, never load a
            // second simulation library. dladdr binds the data symbol to the
            // same image header whose architecture and file were checked above.
            IntPtr handle = Open(path, 0x12);
            if (handle == IntPtr.Zero)
                throw new InvalidOperationException("Canonical native seed: loaded image handle is unavailable.");
            try
            {
                IntPtr slot = Symbol(handle, "gSimData");
                if (slot == IntPtr.Zero || AddressInfo(slot, out DlInfo info) == 0
                    || info.ImageBase != header)
                    throw new InvalidOperationException("Canonical native seed: gSimData is not in the verified image.");
                uint previous = CanonicalNativeSeed.ApplyToMemory(slot, width, height, ReadMemory, WriteMemory);
                CanonicalNativeFrameBoundaryMac.BindVerifiedImage(header);
                Diagnostics.ProductionLog.Log("[native-seed] before-start old=" + previous
                    + " canonical=" + CanonicalNativeSeed.Seed + " grid=" + width + "x" + height
                    + " native=" + (width + 2) + "x" + (height + 2)
                    + " sha256=" + BinarySha256 + " uuid=" + BinaryUuid + " arch=x86_64 readback=ok");
            }
            finally { Close(handle); }
        }

        private static int LoadCommandByteCount(byte[] image)
        {
            if (image == null || image.Length < 32
                || BitConverter.ToUInt32(image, 0) != MachO64
                || BitConverter.ToInt32(image, 4) != CpuX64)
                throw new InvalidOperationException("Canonical native seed: invalid x86_64 Mach-O header.");
            uint bytes = BitConverter.ToUInt32(image, 20);
            if (bytes > MaxLoadCommandBytes || BitConverter.ToUInt32(image, 16) > bytes / 8)
                throw new InvalidOperationException("Canonical native seed: invalid Mach-O load-command bounds.");
            return (int)bytes;
        }

        internal static void ValidateImageUuid(byte[] image)
        {
            int end = 32 + LoadCommandByteCount(image);
            if (image.Length != end)
                throw new InvalidOperationException("Canonical native seed: truncated Mach-O load commands.");
            int offset = 32;
            string uuid = null;
            uint commands = BitConverter.ToUInt32(image, 16);
            for (uint i = 0; i < commands; i++)
            {
                if (offset > end - 8)
                    throw new InvalidOperationException("Canonical native seed: missing Mach-O command header.");
                uint size = BitConverter.ToUInt32(image, offset + 4);
                if (size < 8 || size > end - offset || (size & 7) != 0)
                    throw new InvalidOperationException("Canonical native seed: invalid Mach-O command size.");
                if (BitConverter.ToUInt32(image, offset) == 0x1b) // LC_UUID
                {
                    if (size != 24 || uuid != null)
                        throw new InvalidOperationException("Canonical native seed: invalid or duplicate LC_UUID.");
                    uuid = BitConverter.ToString(image, offset + 8, 16).Replace("-", "").ToLowerInvariant();
                }
                offset += (int)size;
            }
            if (offset != end || uuid != BinaryUuid)
                throw new InvalidOperationException("Canonical native seed: loaded image LC_UUID is not the audited version.");
        }

        // Kernel-checked copies fail with a return code for unmapped or
        // protected pointers, instead of dereferencing a bad pointer in Mono.
        internal static byte[] ReadMemory(IntPtr address, int count)
        {
            if (address == IntPtr.Zero || count <= 0)
                throw new InvalidOperationException("Canonical native seed: invalid memory read.");
            byte[] bytes = new byte[count];
            GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                int error = Read(TaskSelf(), unchecked((ulong)address.ToInt64()), (ulong)count,
                    unchecked((ulong)pin.AddrOfPinnedObject().ToInt64()), out ulong copied);
                if (error != 0 || copied != (ulong)count)
                    throw new InvalidOperationException("Canonical native seed: native memory read failed (" + error + ").");
                return bytes;
            }
            finally { pin.Free(); }
        }

        internal static void WriteMemory(IntPtr address, byte[] bytes)
        {
            if (address == IntPtr.Zero || bytes == null || bytes.Length != 4)
                throw new InvalidOperationException("Canonical native seed: only one seed word may be written.");
            GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                int error = Write(TaskSelf(), unchecked((ulong)address.ToInt64()),
                    unchecked((ulong)pin.AddrOfPinnedObject().ToInt64()), 4);
                if (error != 0)
                    throw new InvalidOperationException("Canonical native seed: native memory write failed (" + error + ").");
            }
            finally { pin.Free(); }
        }

        private static uint TaskSelf()
        {
            // mach_task_self() is a C macro for this libSystem exported port.
            IntPtr port = Symbol(new IntPtr(-2), "mach_task_self_"); // RTLD_DEFAULT
            if (port == IntPtr.Zero)
                throw new InvalidOperationException("Canonical native seed: current task port is unavailable.");
            return unchecked((uint)Marshal.ReadInt32(port));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DlInfo
        {
            public IntPtr FileName;
            public IntPtr ImageBase;
            public IntPtr SymbolName;
            public IntPtr SymbolAddress;
        }

        [DllImport(SystemLibrary, EntryPoint = "_dyld_image_count")]
        private static extern uint ImageCount();
        [DllImport(SystemLibrary, EntryPoint = "_dyld_get_image_name")]
        private static extern IntPtr ImageName(uint index);
        [DllImport(SystemLibrary, EntryPoint = "_dyld_get_image_header")]
        private static extern IntPtr ImageHeader(uint index);
        [DllImport(SystemLibrary, EntryPoint = "dlopen")]
        private static extern IntPtr Open(string path, int mode);
        [DllImport(SystemLibrary, EntryPoint = "dlsym")]
        private static extern IntPtr Symbol(IntPtr handle, string name);
        [DllImport(SystemLibrary, EntryPoint = "dlclose")]
        private static extern int Close(IntPtr handle);
        [DllImport(SystemLibrary, EntryPoint = "dladdr")]
        private static extern int AddressInfo(IntPtr address, out DlInfo info);
        [DllImport(SystemLibrary, EntryPoint = "mach_vm_read_overwrite")]
        private static extern int Read(uint task, ulong address, ulong size, ulong target, out ulong copied);
        [DllImport(SystemLibrary, EntryPoint = "mach_vm_write")]
        private static extern int Write(uint task, ulong address, ulong data, uint count);
    }
}
#endif
