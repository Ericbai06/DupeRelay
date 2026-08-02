using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class P13ClientSessionActivationRequest
    {
        public IP13NativeClientTransportConfiguration NativeConfiguration { get; }
        public P13ClientHello Hello { get; }
        public P13ClientReconnect Reconnect { get; }

        public P13ClientSessionActivationRequest(
            IP13NativeClientTransportConfiguration nativeConfiguration,
            P13ClientHello hello,
            P13ClientReconnect reconnect)
        {
            NativeConfiguration = nativeConfiguration
                ?? throw new ArgumentNullException(nameof(nativeConfiguration));
            if ((hello == null) == (reconnect == null))
                throw new ArgumentException(
                    "Exactly one external P13 Hello or Reconnect is required.");
            Hello = hello;
            Reconnect = reconnect;
        }
    }

    public enum P13ClientSessionActivationState
    {
        Unarmed = 1,
        HelloArmed = 2,
        ReconnectArmed = 3,
        Starting = 4,
        Started = 5,
        Terminal = 6
    }

    public enum P13ClientSessionActivationAdvanceResult
    {
        Unarmed = 1,
        AwaitingHostCarrier = 2,
        StartInFlight = 3,
        Started = 4,
        AlreadyStarted = 5,
        Terminal = 6
    }

    public sealed class P13ClientSessionActivationSlot
    {
        private readonly object _gate = new object();
        private readonly IP13NativeCarrierDirectory _carriers;
        private readonly IP13SessionControlIngress _control;
        private P13ClientHello _hello;
        private P13ClientReconnect _reconnect;
        private P13ClientSessionActivationState _state =
            P13ClientSessionActivationState.Unarmed;

        public P13ClientSessionActivationSlot(
            IP13NativeCarrierDirectory carriers,
            IP13SessionControlIngress control)
        {
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _control = control ?? throw new ArgumentNullException(nameof(control));
        }

        public P13ClientSessionActivationState State
        {
            get { lock (_gate) return _state; }
        }

        public bool TryArm(P13ClientSessionActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            return TryArm(request.Hello, request.Reconnect);
        }

        public P13ClientSessionActivationAdvanceResult Advance()
        {
            P13ClientHello hello;
            P13ClientReconnect reconnect;
            lock (_gate)
            {
                if (_state == P13ClientSessionActivationState.Unarmed)
                    return P13ClientSessionActivationAdvanceResult.Unarmed;
                if (_state == P13ClientSessionActivationState.Started)
                    return P13ClientSessionActivationAdvanceResult.AlreadyStarted;
                if (_state == P13ClientSessionActivationState.Starting)
                    return P13ClientSessionActivationAdvanceResult.StartInFlight;
                if (_state == P13ClientSessionActivationState.Terminal)
                    return P13ClientSessionActivationAdvanceResult.Terminal;
                hello = _hello;
                reconnect = _reconnect;
                _state = P13ClientSessionActivationState.Starting;
            }
            bool carrierAvailable;
            try
            {
                carrierAvailable = _carriers.TryResolveClientHostCarrier(out _);
            }
            catch (Exception)
            {
                Terminalize();
                return P13ClientSessionActivationAdvanceResult.Terminal;
            }
            if (!carrierAvailable)
            {
                lock (_gate)
                {
                    if (_state == P13ClientSessionActivationState.Starting)
                    {
                        _state = hello != null
                            ? P13ClientSessionActivationState.HelloArmed
                            : P13ClientSessionActivationState.ReconnectArmed;
                    }
                }
                return P13ClientSessionActivationAdvanceResult.AwaitingHostCarrier;
            }
            return Start(hello, reconnect);
        }

        public void Terminate()
        {
            Terminalize();
        }

        private bool TryArm(
            P13ClientHello hello,
            P13ClientReconnect reconnect)
        {
            bool terminal;
            lock (_gate)
            {
                terminal = _state != P13ClientSessionActivationState.Unarmed
                    || (hello == null && reconnect == null)
                    || (hello != null && reconnect != null);
                if (terminal)
                {
                    SetTerminalLocked();
                }
                else if (hello != null)
                {
                    _hello = hello;
                    _state = P13ClientSessionActivationState.HelloArmed;
                }
                else if (!terminal)
                {
                    _reconnect = reconnect;
                    _state = P13ClientSessionActivationState.ReconnectArmed;
                }
            }
            if (terminal) Terminalize();
            return !terminal;
        }

        private P13ClientSessionActivationAdvanceResult Start(
            P13ClientHello hello,
            P13ClientReconnect reconnect)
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
                return P13ClientSessionActivationAdvanceResult.Terminal;
            }
            lock (_gate)
            {
                if (started && _state == P13ClientSessionActivationState.Starting)
                {
                    _state = P13ClientSessionActivationState.Started;
                    return P13ClientSessionActivationAdvanceResult.Started;
                }
            }
            Terminalize();
            return P13ClientSessionActivationAdvanceResult.Terminal;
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
            _state = P13ClientSessionActivationState.Terminal;
        }
    }
}
