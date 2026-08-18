using System.Reflection;
using System.Runtime.ExceptionServices;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.HeadlessTests;

internal static class AuthorityEgressDisconnectedPeerTests
{
    internal static int RunCli()
    {
        try
        {
            DisconnectedFrozenPeerDoesNotTerminateOtherPeerHandoff();
            ReservationRejectionFromCurrentPeerRemainsTerminal();
            Console.WriteLine("PASS authority egress disconnected peer contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL authority egress disconnected peer contract: "
                + error.GetType().Name + ": " + error.Message);
            return 1;
        }
    }

    private static void DisconnectedFrozenPeerDoesNotTerminateOtherPeerHandoff()
    {
        AuthorityEgressLeaseClaim available = Claim("available", 1);
        AuthorityEgressLeaseClaim disconnected = Claim("disconnected", 2);
        var outbox = new RecordingOutbox();
        var registry = new SelectiveRegistry(available.Peer, outbox);
        var terminalFence = new AuthorityTerminalFence();
        object gate = CreateInternal("ONI_Together.Multiplayer.Host.AuthorityTransactionGate");
        object transaction = CreateInternal(
            "ONI_Together.Multiplayer.Host.Transport.AuthorityEgressTransaction",
            gate,
            registry,
            terminalFence);
        var request = new AuthorityEgressRequest(
            new ImmutablePayload(new byte[] { 0x41, 0x55, 0x54, 0x48 }),
            new[] { available, disconnected });

        using IDisposable prepared = (IDisposable)Invoke(
            transaction,
            "Reserve",
            request)!;
        AuthorityDispatchHandoff handoff = CommitUnderGate(
            transaction,
            gate,
            prepared);

        Require(!terminalFence.IsTripped,
            "one disconnected peer tripped the host terminal fence");
        Require(outbox.Reservation.CommitCount == 1,
            "the available peer reservation was not committed to handoff");
        IReadOnlyList<AuthorityEgressLeaseClaim> retained =
            handoff.Request.FrozenRemoteLiveLeases;
        Require(retained.Count == 1 && retained[0].Peer.Equals(available.Peer),
            "handoff did not retain exactly the still-available peer");
    }

    private static void ReservationRejectionFromCurrentPeerRemainsTerminal()
    {
        AuthorityEgressLeaseClaim current = Claim("reservation-rejected", 3);
        var registry = new SelectiveRegistry(current.Peer, new RejectingOutbox());
        var terminalFence = new AuthorityTerminalFence();
        object gate = CreateInternal("ONI_Together.Multiplayer.Host.AuthorityTransactionGate");
        object transaction = CreateInternal(
            "ONI_Together.Multiplayer.Host.Transport.AuthorityEgressTransaction",
            gate,
            registry,
            terminalFence);
        var request = new AuthorityEgressRequest(
            new ImmutablePayload(new byte[] { 0x51, 0x55, 0x45, 0x55, 0x45 }),
            new[] { current });

        try
        {
            using IDisposable ignored = (IDisposable)Invoke(
                transaction,
                "Reserve",
                request)!;
        }
        catch (HostAuthorityTerminalException)
        {
            return;
        }
        throw new InvalidOperationException(
            "a current peer's explicit reservation rejection was skipped as a disconnect");
    }

    private static AuthorityDispatchHandoff CommitUnderGate(
        object transaction,
        object gate,
        IDisposable prepared)
    {
        object syncRoot = Property(gate, "SyncRoot");
        lock (syncRoot)
        {
            return (AuthorityDispatchHandoff)Invoke(
                transaction,
                "CommitResponsibilityUnderGate",
                prepared)!;
        }
    }

    private static AuthorityEgressLeaseClaim Claim(string peer, long generation)
        => new(
            new LogicalPeerId("peer-" + peer),
            new ConnectionBinding(
                "connection-" + peer,
                "binding-" + peer,
                new ConnectionGeneration(generation),
                "sender-" + peer),
            new PeerLeaseRevision(generation));

    private static object CreateInternal(string typeName, params object[] arguments)
    {
        Type type = typeof(AuthorityEgressRequest).Assembly.GetType(typeName)
            ?? throw new InvalidOperationException("Missing production type " + typeName);
        return Activator.CreateInstance(
                type,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: arguments,
                culture: null)
            ?? throw new InvalidOperationException("Could not construct " + typeName);
    }

    private static object? Invoke(object target, string methodName, params object[] arguments)
    {
        MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing production method " + methodName);
        try
        {
            return method.Invoke(target, arguments);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static object Property(object target, string propertyName)
        => target.GetType().GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.GetValue(target)
            ?? throw new InvalidOperationException(
                "Missing production property " + propertyName);

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private sealed class SelectiveRegistry : IAuthenticatedAuthorityTransportRegistry
    {
        private readonly LogicalPeerId _available;
        private readonly IAuthorityTransportOutbox _outbox;

        internal SelectiveRegistry(
            LogicalPeerId available,
            IAuthorityTransportOutbox outbox)
        {
            _available = available;
            _outbox = outbox;
        }

        public bool TryResolve(
            AuthenticatedAuthorityTransportRequest request,
            out IAuthorityTransportOutbox outbox)
        {
            if (request.Peer.Equals(_available))
            {
                outbox = _outbox;
                return true;
            }
            outbox = null!;
            return false;
        }
    }

    private sealed class RecordingOutbox : IAuthorityTransportOutbox
    {
        internal RecordingReservation Reservation { get; } = new();

        public bool TryReserveNonReentrant(
            AuthenticatedAuthorityTransportRequest request,
            out IAuthorityOutboxReservation reservation)
        {
            reservation = Reservation;
            return true;
        }
    }

    private sealed class RejectingOutbox : IAuthorityTransportOutbox
    {
        public bool TryReserveNonReentrant(
            AuthenticatedAuthorityTransportRequest request,
            out IAuthorityOutboxReservation reservation)
        {
            reservation = null!;
            return false;
        }
    }

    private sealed class RecordingReservation : IAuthorityOutboxReservation
    {
        internal int CommitCount { get; private set; }

        public void CommitResponsibilityWithoutCallbacksOrFailure()
            => CommitCount++;

        public void Dispose()
        {
        }
    }
}
