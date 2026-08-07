using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class ClientSessionActivationRequest
    {
        public INativeClientTransportConfiguration NativeConfiguration { get; }
        public ClientHello Hello { get; }
        public ClientReconnect Reconnect { get; }

        public ClientSessionActivationRequest(
            INativeClientTransportConfiguration nativeConfiguration,
            ClientHello hello,
            ClientReconnect reconnect)
        {
            NativeConfiguration = nativeConfiguration
                ?? throw new ArgumentNullException(nameof(nativeConfiguration));
            if ((hello == null) == (reconnect == null))
                throw new ArgumentException(
                    "Exactly one external  Hello or Reconnect is required.");
            Hello = hello;
            Reconnect = reconnect;
        }
    }

    public enum ClientSessionActivationState
    {
        Unarmed = 1,
        HelloArmed = 2,
        ReconnectArmed = 3,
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
        private ClientReconnect _reconnect;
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
            return TryArm(request.Hello, request.Reconnect);
        }

        public ClientSessionActivationAdvanceResult Advance()
        {
            ClientHello hello;
            ClientReconnect reconnect;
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
                reconnect = _reconnect;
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
                        _state = hello != null
                            ? ClientSessionActivationState.HelloArmed
                            : ClientSessionActivationState.ReconnectArmed;
                    }
                }
                return ClientSessionActivationAdvanceResult.AwaitingHostCarrier;
            }
            return Start(hello, reconnect);
        }

        public void Terminate()
        {
            Terminalize();
        }

        private bool TryArm(
            ClientHello hello,
            ClientReconnect reconnect)
        {
            bool terminal;
            lock (_gate)
            {
                terminal = _state != ClientSessionActivationState.Unarmed
                    || (hello == null && reconnect == null)
                    || (hello != null && reconnect != null);
                if (terminal)
                {
                    SetTerminalLocked();
                }
                else if (hello != null)
                {
                    _hello = hello;
                    _state = ClientSessionActivationState.HelloArmed;
                }
                else if (!terminal)
                {
                    _reconnect = reconnect;
                    _state = ClientSessionActivationState.ReconnectArmed;
                }
            }
            if (terminal) Terminalize();
            return !terminal;
        }

        private ClientSessionActivationAdvanceResult Start(
            ClientHello hello,
            ClientReconnect reconnect)
        {
            bool started;
            try
            {
                started = hello != null
                    ? _control.TryStartHello(hello)
                    : reconnect != null && _control.TryStartReconnect(reconnect);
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
            _reconnect = null;
            _state = ClientSessionActivationState.Terminal;
        }
    }
}
