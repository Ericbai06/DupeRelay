using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>One audited native call site; no managed delegate runs on the worker.</summary>
    internal static class CanonicalNativeElementChunkInfoCode
    {
        internal const int CallOffset = 0x148f7;
        internal const int AppendOffset = 0x15780;
        internal const int ContextOffset = 0x148e2;
        internal static readonly byte[] OriginalCall = { 0xe8, 0x84, 0x0e, 0, 0 };
        internal static readonly byte[] GrowthContext = {
            0x48,0x89,0xc6, 0x48,0x29,0xd6, 0x48,0x89,0x7c,0x24,0x10,
            0x4c,0x89,0x54,0x24,0x08, 0x76,0x14, 0x4c,0x89,0xd7 };
        internal static readonly byte[] AppendEntry = {
            0x55,0x41,0x57,0x41,0x56,0x41,0x55,0x41,0x54,0x53,0x50,
            0x49,0x89,0xf7,0x49,0x89,0xfe };
        internal static readonly byte[] Accumulation = {
            0xf3,0x0f,0x58,0x6c,0xc1,0x04, 0xf3,0x0f,0x11,0x6c,0xc1,0x04 };

        internal static byte[] Call(long address, long target)
        {
            long displacement = checked(target - checked(address + 5));
            if (displacement < int.MinValue || displacement > int.MaxValue)
                throw new InvalidOperationException("Native thermal wrapper is outside rel32 reach.");
            var bytes = new byte[5];
            bytes[0] = 0xe8;
            Buffer.BlockCopy(BitConverter.GetBytes((int)displacement), 0, bytes, 1, 4);
            return bytes;
        }

        internal static byte[] Wrapper(long append)
        {
            if (append <= 0 || !BitConverter.IsLittleEndian)
                throw new InvalidOperationException("Native thermal wrapper needs a little-endian x86_64 address.");
            var code = new List<byte> {
                // Standard frame and all used callee-saved registers. Entry
                // rsp%16=8; five pushes leave rsp%16=0 before the original call.
                0x55,0x48,0x89,0xe5,0x53,0x41,0x54,0x41,0x55,0x41,0x56,
                0x49,0x89,0xfc,                    // r12 = vector
                0x48,0x8b,0x5f,0x08,              // rbx = old end
                0x48,0x2b,0x1f,                    // rbx -= old begin
                0x48,0xc1,0xeb,0x03,              // old count (8-byte rows)
                0x49,0xbe                          // r14 = original append
            };
            code.AddRange(BitConverter.GetBytes(append));
            code.AddRange(new byte[] {
                0x41,0xff,0xd6,                    // call r14; original rdi/rsi
                0x49,0x89,0xc5,                    // preserve original return rax
                0x49,0x8b,0x04,0x24,              // rax = NEW begin after realloc
                0x48,0x8d,0x04,0xd8,              // rax += old count * 8
                0x49,0x8b,0x54,0x24,0x08,         // rdx = new end
                0x48,0x39,0xd0,0x73,0x10,         // no growth: skip loop
                0xc7,0x40,0x04,0,0,0,0,           // only new row.deltaKJ = +0
                0x48,0x83,0xc0,0x08,
                0x48,0x39,0xd0,0x72,0xf0,
                0x4c,0x89,0xe8,                    // return rax unchanged
                0x41,0x5e,0x41,0x5d,0x41,0x5c,0x5b,0x5d,0xc3
            });
            return code.ToArray();
        }

        internal static void RequireBytes(byte[] actual, byte[] expected, string boundary)
        {
            if (actual == null || actual.Length != expected.Length)
                throw new InvalidOperationException("Native thermal patch read length differs: " + boundary);
            for (int index = 0; index < expected.Length; index++)
                if (actual[index] != expected[index])
                    throw new InvalidOperationException("Native thermal patch bytes differ: " + boundary);
        }
    }

    internal interface ICanonicalNativeCodeMemory
    {
        byte[] Read(long address, int count);
        long AllocateNear(long callAddress);
        void Write(long address, byte[] bytes);
        void FlushInstructions(long address, int count);
        void Protect(long address, int count, bool executable, bool copy);
        void Deallocate(long address);
    }

    /// <summary>Install before Sim.Start starts its worker; retained for process lifetime.</summary>
    internal sealed class CanonicalNativeElementChunkInfoPatch
    {
        private long _image, _wrapper;
        private byte[] _call, _code;
        private Exception _unsafeFailure;

        internal void Install(long image, ICanonicalNativeCodeMemory memory)
        {
            if (image <= 0 || memory == null) throw new ArgumentException("Verified native image and memory port required.");
            if (_unsafeFailure != null)
                throw new InvalidOperationException("Native thermal patch previously failed to restore code safely.", _unsafeFailure);
            long site = checked(image + CanonicalNativeElementChunkInfoCode.CallOffset);
            CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(
                checked(image + CanonicalNativeElementChunkInfoCode.ContextOffset),
                CanonicalNativeElementChunkInfoCode.GrowthContext.Length),
                CanonicalNativeElementChunkInfoCode.GrowthContext, "worker growth arguments");
            CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(
                checked(image + CanonicalNativeElementChunkInfoCode.AppendOffset),
                CanonicalNativeElementChunkInfoCode.AppendEntry.Length),
                CanonicalNativeElementChunkInfoCode.AppendEntry, "original append entry");
            CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(checked(image + 0x149de),
                CanonicalNativeElementChunkInfoCode.Accumulation.Length),
                CanonicalNativeElementChunkInfoCode.Accumulation, "worker delta accumulation");
            if (_image != 0)
            {
                if (_image != image) throw new InvalidOperationException("Native thermal patch image changed.");
                CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(site, 5), _call, "installed call");
                CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(_wrapper, _code.Length), _code, "installed wrapper");
                return;
            }
            CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(site, 5),
                CanonicalNativeElementChunkInfoCode.OriginalCall, "original call");
            long wrapper = 0;
            bool writable = false, attempted = false;
            try
            {
                wrapper = memory.AllocateNear(site);
                if (wrapper <= 0) throw new InvalidOperationException("Native thermal wrapper allocation is missing.");
                byte[] code = CanonicalNativeElementChunkInfoCode.Wrapper(
                    checked(image + CanonicalNativeElementChunkInfoCode.AppendOffset));
                byte[] call = CanonicalNativeElementChunkInfoCode.Call(site, wrapper);
                memory.Write(wrapper, code);
                CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(wrapper, code.Length), code, "written wrapper");
                memory.FlushInstructions(wrapper, code.Length);
                memory.Protect(wrapper, code.Length, true, false);
                memory.Protect(site, 5, false, true);
                writable = true;
                attempted = true; // mach_vm_write failures can follow a partial write.
                memory.Write(site, call);
                CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(site, 5), call, "written call");
                memory.FlushInstructions(site, 5);
                memory.Protect(site, 5, true, false);
                writable = false;
                _image = image; _wrapper = wrapper; _call = call; _code = code;
            }
            catch (Exception failure)
            {
                var failures = new List<Exception> { failure };
                bool restored = !attempted;
                if (attempted)
                {
                    try
                    {
                        if (!writable) memory.Protect(site, 5, false, true);
                        memory.Write(site, CanonicalNativeElementChunkInfoCode.OriginalCall);
                        CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(site, 5),
                            CanonicalNativeElementChunkInfoCode.OriginalCall, "restored call");
                        memory.FlushInstructions(site, 5);
                        restored = true;
                    }
                    catch (Exception error) { failures.Add(error); }
                }
                bool executable = !writable && !attempted;
                if (writable || attempted)
                {
                    try { memory.Protect(site, 5, true, false); executable = true; }
                    catch (Exception error) { failures.Add(error); }
                }
                // Never release an executable wrapper which a failed or partial
                // call-site rollback may still reference. Stop future starts too.
                if (!restored || !executable)
                    _unsafeFailure = new AggregateException(failures);
                else if (wrapper != 0)
                    try { memory.Deallocate(wrapper); }
                    catch (Exception error) { failures.Add(error); }
                throw new AggregateException("Native thermal initialization patch installation failed.", failures);
            }
        }
    }
}
