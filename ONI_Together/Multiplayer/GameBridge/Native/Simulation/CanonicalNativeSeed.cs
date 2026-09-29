using System;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Sets the native cell simulation's initial random state before its thread starts.</summary>
    internal static class CanonicalNativeSeed
    {
        // AllocateCells seeds SimData+12 with time(NULL). SIMSAVE v15 omits
        // that state. Both peers reload the same join artifact, so both must
        // start its native stream from this same value, independent of the
        // local role, generation, frame counters or wall clock during loading.
        internal const uint Seed = 0x4f4e4954;

        internal static void BeforeStart()
        {
            if (!CanonicalSessionWindow.IsOpen) return;
#if OS_MAC
            CanonicalNativeSeedMac.Apply(Grid.WidthInCells, Grid.HeightInCells);
#else
            throw new InvalidOperationException(
                "Canonical native seed: this platform has no verified native ABI.");
#endif
        }

        // Kept independent of platform discovery so the exact validation and
        // four-byte write can be exercised against allocated fixture memory.
        internal static uint ApplyToMemory(IntPtr pointerSlot, int gridWidth, int gridHeight,
            Func<IntPtr, int, byte[]> read, Action<IntPtr, byte[]> write)
        {
            if (read == null || write == null) throw new ArgumentNullException();
            RequirePointer(pointerSlot);
            if (gridWidth <= 0 || gridHeight <= 0)
                throw new InvalidOperationException("Canonical native seed: grid dimensions are unavailable.");
            int width = checked(gridWidth + 2);
            int height = checked(gridHeight + 2);
            int cells = checked(gridWidth * gridHeight);
            byte[] slot = RequireRead(read(pointerSlot, 8), 8);
            IntPtr data = new IntPtr(BitConverter.ToInt64(slot, 0));
            RequirePointer(data);
            byte[] before = RequireRead(read(data, 16), 16);
            if (BitConverter.ToInt32(before, 0) != width
                || BitConverter.ToInt32(before, 4) != height
                || BitConverter.ToInt32(before, 8) != cells)
                throw new InvalidOperationException(
                    "Canonical native seed: SimData dimensions do not match the loaded grid.");
            uint previous = BitConverter.ToUInt32(before, 12);
            write(IntPtr.Add(data, 12), BitConverter.GetBytes(Seed));
            byte[] after = RequireRead(read(data, 16), 16);
            for (int i = 0; i < 12; i++)
                if (after[i] != before[i])
                    throw new InvalidOperationException(
                        "Canonical native seed: the native header changed during the seed write.");
            if (BitConverter.ToUInt32(after, 12) != Seed)
                throw new InvalidOperationException("Canonical native seed: seed readback failed.");
            return previous;
        }

        private static byte[] RequireRead(byte[] value, int count)
        {
            if (value == null || value.Length != count)
                throw new InvalidOperationException("Canonical native seed: incomplete native memory read.");
            return value;
        }

        private static void RequirePointer(IntPtr pointer)
        {
            long address = pointer.ToInt64();
            if (IntPtr.Size != 8 || address < 4096 || (address & 7) != 0)
                throw new InvalidOperationException("Canonical native seed: invalid native pointer.");
        }
    }
}
