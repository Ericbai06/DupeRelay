using System;
using System.Threading;

namespace ONI_Together.Networking.Transport
{
    internal sealed class P13NativeConnectionGenerationAllocator
    {
        private long _lastIssued;
        private int _exhausted;

        internal long Next()
        {
            if (Volatile.Read(ref _exhausted) != 0)
            {
                throw new InvalidOperationException(
                    "P13 native connection-generation space was exhausted.");
            }
            long next = Interlocked.Increment(ref _lastIssued);
            if (next <= 0)
            {
                Interlocked.Exchange(ref _exhausted, 1);
                throw new InvalidOperationException(
                    "P13 native connection-generation space was exhausted.");
            }
            return next;
        }
    }
}
