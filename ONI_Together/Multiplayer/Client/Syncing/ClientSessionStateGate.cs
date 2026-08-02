using System;
using System.Threading;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientSessionStateGate
    {
        private readonly object _gate = new object();

        public IDisposable EnterReceive() => Enter();
        public IDisposable EnterApply() => Enter();
        public IDisposable EnterRestore() => Enter();

        private IDisposable Enter()
        {
            Monitor.Enter(_gate);
            return new Lease(_gate);
        }

        private sealed class Lease : IDisposable
        {
            private object _gate;

            public Lease(object gate)
            {
                _gate = gate ?? throw new ArgumentNullException(nameof(gate));
            }

            public void Dispose()
            {
                object gate = Interlocked.Exchange(ref _gate, null);
                if (gate != null) Monitor.Exit(gate);
            }
        }
    }
}
