using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeSimulationLoopAdapter
    {
        private readonly object _sync = new();
        private readonly ISimulationLoopSink _sink;
        private readonly ICanonicalNativeSimulationStatePort _nativeState;
        private ISimulationLoopSink _activeSink;
        private SimulationTickLease _activeLease;

        public NativeSimulationLoopAdapter(
            ISimulationLoopSink sink,
            ICanonicalNativeSimulationStatePort nativeState)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _nativeState = nativeState
                ?? throw new ArgumentNullException(nameof(nativeState));
        }

        internal NativeCanonicalSimulationStatePort NativeState
            => _nativeState as NativeCanonicalSimulationStatePort
                ?? throw new InvalidOperationException(
                    "Native SimEveryTick diagnostics require the canonical Native state port.");

        internal bool IsExecutingCanonicalTick
        {
            get { lock (_sync) return _activeLease != null; }
        }

        /// <summary>
        /// The lease of the canonical tick currently executing, or null.
        /// </summary>
        /// <remarks>
        /// Exposed so a patch inside the tick can name the simulation point it
        /// is running at. Its generation and tick are the only coordinates
        /// both peers are guaranteed to agree on, which is what a canonical
        /// seed has to be derived from.
        /// </remarks>
        internal SimulationTickLease ActiveCanonicalLease
        {
            get { lock (_sync) return _activeLease; }
        }

        public SimulationTickStart BeginSimEveryTick(ref float deltaTime)
        {
            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime)
                || deltaTime < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            lock (_sync)
            {
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "Simulation loop already has an active lease.");
                ISimulationLoopSink sink = _sink;
                NativeSimulationInvocation invocation =
                    _nativeState.CreateInvocation();
                SimulationTickStart start = sink.Begin(invocation)
                    ?? throw new InvalidOperationException(
                        "Simulation loop sink returned no start decision.");
                if (start is SimulationTickStart.Execute execute)
                {
                    try
                    {
                        _nativeState.BeginExecution(execute.Lease, ref deltaTime);
                        _activeSink = sink;
                        _activeLease = execute.Lease;
                    }
                    catch (Exception error)
                    {
                        sink.Abort(execute.Lease, error);
                        throw;
                    }
                }
                else if (invocation is NativeSimulationInvocation.ArmedCanonicalPlan
                    && start is SimulationTickStart.PassThrough)
                    throw new InvalidOperationException(
                        "An armed canonical native plan cannot pass through locally.");
                return start;
            }
        }

        // ClearActive runs in a finally on both paths. Without it, a sink that
        // throws on the way out strands _activeLease forever, and every later
        // BeginSimEveryTick fails the "already has an active lease" check. That
        // is not a contained failure: the throw escapes Game.Update, so the
        // Update postfix -- which is what polls the transport -- stops running
        // and the socket goes dead. Measured on a joiner that desynced at tick
        // 6294: one ClientSimulationTerminalException, then the same
        // InvalidOperationException 15452 times and no packet ever read again.
        // A desync has to stay a reportable failure, not become a silent stall.
        public void CompleteSimEveryTick(SimulationTickLease lease)
        {
            ISimulationLoopSink sink = RequireActive(lease);
            bool nativeClosed = false;
            try
            {
                sink.Complete(lease);
                _nativeState.CompleteExecution(lease);
                nativeClosed = true;
                if (sink is INativeExecutionCompletionPort completion)
                    completion.CompleteNativeExecution(lease);
            }
            catch
            {
                if (!nativeClosed)
                    TryAbortNativeExecution(lease);
                throw;
            }
            finally
            {
                ClearActive(lease);
            }
        }

        public void AbortSimEveryTick(
            SimulationTickLease lease,
            Exception error)
        {
            if (error == null) throw new ArgumentNullException(nameof(error));
            ISimulationLoopSink sink = RequireActive(lease);
            try
            {
                try
                {
                    sink.Abort(lease, error);
                }
                catch
                {
                    // A terminal teardown may already have detached the sink.
                    // Its rejection must not strand this exact native lease or
                    // be replaced by a secondary native cleanup exception.
                    TryAbortNativeExecution(lease);
                    throw;
                }
                _nativeState.AbortExecution(lease);
            }
            finally
            {
                ClearActive(lease);
            }
        }

        private void TryAbortNativeExecution(SimulationTickLease lease)
        {
            try
            {
                _nativeState.AbortExecution(lease);
            }
            catch
            {
                // Completion's original failure is the actionable cause. If
                // cleanup also fails, replacing it would hide that cause.
            }
        }

        public void ExecuteArmedCanonicalInvocation(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan)
        {
            if (generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            NativeSimulationInvocation invocation = _nativeState.CreateInvocation();
            var armed = invocation as NativeSimulationInvocation.ArmedCanonicalPlan
                ?? throw new InvalidOperationException(
                    "Catch-up native execution requires an already armed canonical plan.");
            if (!ReferenceEquals(armed.Plan, plan))
                throw new InvalidOperationException(
                    "Canonical native execution plan does not match the armed plan.");
            float deltaTime = armed.Plan.DeltaTime;
            SimulationTickStart start = BeginSimEveryTick(ref deltaTime);
            if (start is SimulationTickStart.Skip)
                return;
            var execute = start as SimulationTickStart.Execute
                ?? throw new InvalidOperationException(
                    "Armed catch-up native execution did not produce a lease.");
            if (execute.Lease.CanonicalGeneration != generation
                || !ReferenceEquals(execute.Lease.NativeStepPlan, plan))
            {
                var mismatch = new InvalidOperationException(
                    "Canonical native execution lease identity does not match the request.");
                AbortSimEveryTick(execute.Lease, mismatch);
                throw mismatch;
            }
            try
            {
                Harmony.NativeHarmonyBootstrap.InvokeOriginalSimEveryTick(deltaTime);
            }
            catch (Exception error)
            {
                AbortSimEveryTick(execute.Lease, error);
                throw;
            }
            CompleteSimEveryTick(execute.Lease);
        }

        private ISimulationLoopSink RequireActive(SimulationTickLease lease)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            lock (_sync)
            {
                if (!ReferenceEquals(_activeLease, lease) || _activeSink == null)
                    throw new InvalidOperationException(
                        "Simulation tick lease is not active on this adapter.");
                return _activeSink;
            }
        }

        private void ClearActive(SimulationTickLease lease)
        {
            lock (_sync)
            {
                if (!ReferenceEquals(_activeLease, lease))
                    throw new InvalidOperationException(
                        "Simulation tick lease changed during completion.");
                _activeLease = null;
                _activeSink = null;
            }
        }
    }
}
