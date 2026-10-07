using System;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    internal sealed class PersistentSimulationLoop : ISimulationLoopSink
    {
        private readonly object _gate = new object();
        private readonly object _pumpGate = new object();
        private readonly ISimulationLoopSink _host;
        private readonly ISimulationLoopSink _client;
        private readonly HostSimulationLoop _hostLifecycle;
        private readonly WorldLoadDispatchGate _dispatch;
        private readonly RuntimeRoleSlot _roles;
        private readonly IProcessSessionControl _sessionControl;
        private readonly System.Action<TransportPumpOutcome> _onTransportFault;
        private ISimulationLoopSink _active;
        private bool _transportFaulted;

        internal PersistentSimulationLoop(
            HostAuthoritySessionSlot host,
            ISimulationLoopSink client,
            WorldLoadDispatchGate dispatch,
            RuntimeRoleSlot roles,
            IProcessSessionControl sessionControl,
            System.Action<TransportPumpOutcome> onTransportFault)
        {
            _hostLifecycle = new HostSimulationLoop(
                host ?? throw new ArgumentNullException(nameof(host)),
                host);
            _host = _hostLifecycle;
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
            _roles = roles ?? throw new ArgumentNullException(nameof(roles));
            _sessionControl = sessionControl
                ?? throw new ArgumentNullException(nameof(sessionControl));
            if (onTransportFault == null)
                throw new ArgumentNullException(nameof(onTransportFault));
            _onTransportFault = onTransportFault;
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            if (invocation == null)
                throw new ArgumentNullException(nameof(invocation));
            if (!PumpTransport())
                return new SimulationTickStart.Skip();
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "A routed simulation tick is already active.");
                if (!_roles.TryGet(out MultiplayerRuntimeRole role))
                    return new SimulationTickStart.Skip();
                bool hostBootstrap = role == MultiplayerRuntimeRole.Host;
                if (hostBootstrap)
                    hostBootstrap = _dispatch.CanRouteHostCanonicalBootstrapTick();
                if (_dispatch.Phase != WorldLoadDispatchPhase.Live && !hostBootstrap)
                    return new SimulationTickStart.Skip();
                ISimulationLoopSink selected = role == MultiplayerRuntimeRole.Host
                    ? _host
                    : _client;
                try
                {
                    SimulationTickStart start = selected.Begin(invocation)
                        ?? throw new InvalidOperationException(
                            "Role simulation loop returned no start decision.");
                    if (start is SimulationTickStart.Execute)
                        _active = selected;
                    return start;
                }
                catch
                {
                    _dispatch.FailClosed();
                    throw;
                }
            }
        }

        public void Complete(SimulationTickLease lease)
        {
            lock (_gate)
                Finish(lease, null);
        }

        public void Abort(SimulationTickLease lease, Exception error)
        {
            if (error == null)
                throw new ArgumentNullException(nameof(error));
            lock (_gate)
                Finish(lease, error);
        }

        internal void SuspendHostPacing()
        {
            lock (_gate)
                _hostLifecycle.SuspendPacing();
        }

        internal void ResetSession()
        {
            lock (_gate)
                _hostLifecycle.ResetSession();
            lock (_pumpGate)
                _transportFaulted = false;
        }

        /// <summary>
        /// Polls the session transport outside a simulation tick.
        /// </summary>
        /// <remarks>
        /// A joiner's world stays paused from its spawn until the Ready handoff
        /// completes, so the tick that normally polls never runs and the socket
        /// goes silent at exactly the point the host sends ReadyCommitted.
        /// </remarks>
        internal bool PumpTransportFromUpdate() => PumpTransport();

        private bool PumpTransport()
        {
            TransportPumpOutcome fault;
            lock (_pumpGate)
            {
                if (_transportFaulted)
                    return false;
                TransportPumpOutcome outcome = _sessionControl.TryPump();
                if (outcome.Result is TransportPumpResult.Unbound
                    or TransportPumpResult.Pumped)
                {
                    return true;
                }
                _transportFaulted = true;
                fault = outcome;
            }
            _dispatch.FailClosed();
            _onTransportFault(fault);
            return false;
        }

        private void Finish(SimulationTickLease lease, Exception error)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            ISimulationLoopSink active = _active
                ?? throw new InvalidOperationException(
                    "No routed simulation tick is active.");
            try
            {
                if (error == null)
                    active.Complete(lease);
                else
                    active.Abort(lease, error);
            }
            catch
            {
                _dispatch.FailClosed();
                throw;
            }
            finally
            {
                _active = null;
            }
        }
    }
}
