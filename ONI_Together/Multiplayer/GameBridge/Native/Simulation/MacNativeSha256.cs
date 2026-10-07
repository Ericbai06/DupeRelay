#if OS_MAC
using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Streams read-only native buffers into the system SHA-256 implementation.</summary>
    internal sealed unsafe class MacNativeSha256 : IDisposable
    {
        private const string Library = "/usr/lib/system/libcommonCrypto.dylib";

        // CommonCrypto/CommonDigest.h defines CC_LONG as uint32_t and
        // CC_SHA256_CTX as count[2], hash[8], wbuf[16], in that order.
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct Context
        {
            internal fixed uint Count[2];
            internal fixed uint Hash[8];
            internal fixed uint Work[16];
        }

        private Context _context;
        private bool _finished;

        static MacNativeSha256()
        {
            if (sizeof(Context) != 104 || Marshal.SizeOf(typeof(Context)) != 104
                || Marshal.OffsetOf(typeof(Context), nameof(Context.Count)).ToInt32() != 0
                || Marshal.OffsetOf(typeof(Context), nameof(Context.Hash)).ToInt32() != 8
                || Marshal.OffsetOf(typeof(Context), nameof(Context.Work)).ToInt32() != 40)
                throw new PlatformNotSupportedException("CommonCrypto SHA-256 context ABI is incompatible.");
        }

        internal MacNativeSha256()
        {
            fixed (Context* context = &_context)
                RequireSuccess(CC_SHA256_Init(context), "initialization");
        }

        internal void Append(IntPtr source, int bytes)
        {
            RequireOpen();
            if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
            if (source == IntPtr.Zero && bytes != 0)
                throw new InvalidOperationException("SHA-256 input buffer is unavailable.");
            fixed (Context* context = &_context)
                RequireSuccess(CC_SHA256_Update(context, (void*)source, (uint)bytes), "update");
        }

        internal byte[] Finish()
        {
            RequireOpen();
            _finished = true;
            byte[] digest = new byte[32];
            fixed (Context* context = &_context)
            fixed (byte* output = digest)
                RequireSuccess(CC_SHA256_Final(output, context), "finalization");
            return digest;
        }

        public void Dispose()
        {
            _context = default;
            _finished = true;
        }

        private void RequireOpen()
        {
            if (_finished) throw new InvalidOperationException("SHA-256 context is already closed.");
        }

        private static void RequireSuccess(int result, string operation)
        {
            if (result != 1)
                throw new CryptographicException("CommonCrypto SHA-256 " + operation + " failed: " + result + ".");
        }

        // Each instance owns its context. Missing symbols and failed native
        // calls deliberately propagate; a failed seal must never be accepted.
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int CC_SHA256_Init(Context* context);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int CC_SHA256_Update(Context* context, void* data, uint length);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int CC_SHA256_Final(byte* digest, Context* context);
    }
}
#endif
