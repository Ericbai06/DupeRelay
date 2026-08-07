using System;
using System.Threading;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    internal sealed class NativeConnectionGenerationAllocator
    {
        private long _lastIssued;
        private int _exhausted;

        internal long Next()
        {
            if (Volatile.Read(ref _exhausted) != 0)
            {
                throw new InvalidOperationException(
                    "native connection-generation space was exhausted.");
            }
            long next = Interlocked.Increment(ref _lastIssued);
            if (next <= 0)
            {
                Interlocked.Exchange(ref _exhausted, 1);
                throw new InvalidOperationException(
                    "native connection-generation space was exhausted.");
            }
            return next;
        }
    }
}
