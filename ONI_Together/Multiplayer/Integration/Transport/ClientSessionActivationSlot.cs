using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class ClientSessionActivationRequest
    {
        public INativeClientTransportConfiguration NativeConfiguration { get; }
        public ClientHello Hello { get; }

        public ClientSessionActivationRequest(
            INativeClientTransportConfiguration nativeConfiguration,
            ClientHello hello)
        {
            NativeConfiguration = nativeConfiguration
                ?? throw new ArgumentNullException(nameof(nativeConfiguration));
            Hello = hello ?? throw new ArgumentNullException(nameof(hello));
        }
    }

    public enum ClientSessionActivationState
    {
        Unarmed = 1,
        HelloArmed = 2,
        Starting = 4,
        Started = 5,
        Terminal = 6
    }

    public enum ClientSessionActivationAdvanceResult
    {
        Unarmed = 1,
        AwaitingHostCarrier = 2,
        StartInFlight = 3,
        Started = 4,
        AlreadyStarted = 5,
        Terminal = 6
    }

    public sealed class ClientSessionActivationSlot
    {
        private readonly object _gate = new object();
        private readonly INativeCarrierDirectory _carriers;
        private readonly ISessionControlIngress _control;
        private ClientHello _hello;
        private ClientSessionActivationState _state =
            ClientSessionActivationState.Unarmed;

        public ClientSessionActivationSlot(
            INativeCarrierDirectory carriers,
            ISessionControlIngress control)
        {
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _control = control ?? throw new ArgumentNullException(nameof(control));
        }

        public ClientSessionActivationState State
        {
            get { lock (_gate) return _state; }
        }

        public bool TryArm(ClientSessionActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            return TryArm(request.Hello);
        }

        public ClientSessionActivationAdvanceResult Advance()
        {
            ClientHello hello;
            lock (_gate)
            {
                if (_state == ClientSessionActivationState.Unarmed)
                    return ClientSessionActivationAdvanceResult.Unarmed;
                if (_state == ClientSessionActivationState.Started)
                    return ClientSessionActivationAdvanceResult.AlreadyStarted;
                if (_state == ClientSessionActivationState.Starting)
                    return ClientSessionActivationAdvanceResult.StartInFlight;
                if (_state == ClientSessionActivationState.Terminal)
                    return ClientSessionActivationAdvanceResult.Terminal;
                hello = _hello;
                _state = ClientSessionActivationState.Starting;
            }
            bool carrierAvailable;
            try
            {
                carrierAvailable = _carriers.TryResolveClientHostCarrier(out _);
            }
            catch (Exception)
            {
                Terminalize();
                return ClientSessionActivationAdvanceResult.Terminal;
            }
            if (!carrierAvailable)
            {
                lock (_gate)
                {
                    if (_state == ClientSessionActivationState.Starting)
                    {
                        _state = ClientSessionActivationState.HelloArmed;
                    }
                }
                return ClientSessionActivationAdvanceResult.AwaitingHostCarrier;
            }
            return Start(hello);
        }

        public void Terminate()
        {
            Terminalize();
        }

        private bool TryArm(ClientHello hello)
        {
            bool terminal;
            lock (_gate)
            {
                terminal = _state != ClientSessionActivationState.Unarmed
                    || hello == null;
                if (terminal)
                {
                    SetTerminalLocked();
                }
                else
                {
                    _hello = hello;
                    _state = ClientSessionActivationState.HelloArmed;
                }
            }
            if (terminal) Terminalize();
            return !terminal;
        }

        private ClientSessionActivationAdvanceResult Start(ClientHello hello)
        {
            bool started;
            try
            {
                started = hello != null && _control.TryStartHello(hello);
            }
            catch (Exception)
            {
                Terminalize();
                return ClientSessionActivationAdvanceResult.Terminal;
            }
            lock (_gate)
            {
                if (started && _state == ClientSessionActivationState.Starting)
                {
                    _state = ClientSessionActivationState.Started;
                    return ClientSessionActivationAdvanceResult.Started;
                }
            }
            Terminalize();
            return ClientSessionActivationAdvanceResult.Terminal;
        }

        private void Terminalize()
        {
            lock (_gate) SetTerminalLocked();
            try { _control.TerminateClient(); }
            catch (Exception) { }
        }

        private void SetTerminalLocked()
        {
            _hello = null;
            _state = ClientSessionActivationState.Terminal;
        }
    }
}
