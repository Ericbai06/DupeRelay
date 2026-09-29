using System.Reflection;
using ONI_Together.Multiplayer.Common.Control;
using System.Runtime.ExceptionServices;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class AuthorityEgressDisconnectedPeerTests
{
    internal static int RunCli()
    {
        try
        {
            DisconnectedFrozenPeerDoesNotTerminateOtherPeerHandoff();
            ReservationRejectionFromCurrentPeerRemainsTerminal();
            DispatchAfterCommitPreservesOtherPeers();
            SteamClosedIsNotAQueueOrPayloadFailure();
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

    private static void DispatchAfterCommitPreservesOtherPeers()
    {
        foreach (string scenario in new[] { "closed", "removed", "rebound", "rejected" })
        {
            var directory = new NetworkSessionTransportDirectory();
            var sender = new NativeSender();
            Invoke(directory, "BindPublisher", sender);
            AuthorityEgressLeaseClaim first = Register(directory, 41, 1);
            AuthorityEgressLeaseClaim other = Register(directory, 42, 1);
            var ports = new ProductionAuthorityRuntimePorts(directory, directory, new UnusedIssuer());
            object gate = CreateInternal("ONI_Together.Multiplayer.Host.AuthorityTransactionGate");
            object transaction = CreateInternal("ONI_Together.Multiplayer.Host.Transport.AuthorityEgressTransaction",
                gate, ports, new AuthorityTerminalFence());
            // The transport seam only interprets the canonical category magic;
            // it preserves these opaque authority bytes for the receiver codec.
            var request = new AuthorityEgressRequest(new ImmutablePayload(BitConverter.GetBytes(0x46494e4fu)),
                new[] { first, other });
            using IDisposable prepared = (IDisposable)Invoke(transaction, "Reserve", request)!;
            AuthorityDispatchHandoff handoff = CommitUnderGate(transaction, gate, prepared);
            if (scenario == "closed") sender.FirstResult = NativeTransportSendResult.CarrierClosed;
            if (scenario == "rejected") sender.FirstResult = NativeTransportSendResult.Rejected;
            if (scenario == "removed")
                Require(directory.TryRemoveCarrier(new TrustedTransportIdentity(41, false, 1, 1)), "remove failed");
            if (scenario == "rebound") Register(directory, 41, 2);

            bool failed = false;
            try { ports.Dispatch(handoff); }
            catch (InvalidOperationException error)
            {
                failed = true;
                Require(error.Message.Contains("SendRejected", StringComparison.Ordinal), "unexpected dispatch failure");
            }
            Require(failed == (scenario == "rejected"), "post-commit disconnect was confused with a real rejection: " + scenario);
            var receipts = ports.CaptureDeliveryReceipts();
            if (scenario == "rejected")
            {
                Require(receipts.Last().Status == AuthorityDeliveryStatus.SendRejected, "real rejection was relabeled");
                continue;
            }
            Require(sender.Delivered.SequenceEqual(new ulong[] { 42 }), "remaining peer did not receive exactly once");
            Require(receipts.Count == 2 && receipts[1].Status == AuthorityDeliveryStatus.Published,
                "other peer publication receipt is missing");
            Require(receipts[0].Status == (scenario == "closed" ? AuthorityDeliveryStatus.CarrierClosed : AuthorityDeliveryStatus.BindingStale),
                "departure evidence was lost");
            var committed = (System.Collections.IDictionary)typeof(ProductionAuthorityRuntimePorts)
                .GetField("_committed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ports)!;
            Require(committed.Count == 0, "closed connection retained committed send debt");
            bool duplicateRejected = false;
            try { ports.Dispatch(handoff); }
            catch (InvalidOperationException error) { duplicateRejected = error.Message.Contains("HandoffMissing", StringComparison.Ordinal); }
            Require(duplicateRejected && sender.Delivered.Count == 1, "discharged handoff was replayed");
        }
    }

    private static AuthorityEgressLeaseClaim Register(NetworkSessionTransportDirectory directory, ulong id, long generation)
    {
        var identity = new TrustedTransportIdentity(id, false, generation, 1);
        var carrier = new NativeTransportCarrier(identity, new object());
        Require(directory.TryRegisterCarrier(carrier), "carrier registration failed");
        var binding = (ConnectionBinding)typeof(NetworkSessionTransportDirectory).GetMethod("CreateBinding",
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { identity })!;
        Require((bool)Invoke(directory, "BindHostPeer", new AuthenticatedTransportConnection(identity, binding, carrier.Connection))!,
            "authenticated test connection registration failed");
        return new AuthorityEgressLeaseClaim(new LogicalPeerId(id.ToString()), binding, new PeerLeaseRevision(generation));
    }

    private static void SteamClosedIsNotAQueueOrPayloadFailure()
    {
        Type type = typeof(ProductionAuthorityRuntimePorts).Assembly.GetType(
            "ONI_Together.Multiplayer.Integration.Transport.Native.Steam.SteamworksNativeTransportLifecycle")!;
        MethodInfo classify = type.GetMethod("ClassifySendResult", BindingFlags.Static | BindingFlags.NonPublic)!;
        NativeTransportSendResult Read(Steamworks.EResult result, bool closed)
            => (NativeTransportSendResult)classify.Invoke(null, new object[] { result, closed })!;
        Require(Read(Steamworks.EResult.k_EResultOK, false) == NativeTransportSendResult.Published, "success changed");
        Require(Read(Steamworks.EResult.k_EResultNoConnection, false) == NativeTransportSendResult.CarrierClosed, "closed socket lost");
        Require(Read(Steamworks.EResult.k_EResultInvalidState, true) == NativeTransportSendResult.CarrierClosed, "proven closed state lost");
        Require(Read(Steamworks.EResult.k_EResultInvalidState, false) == NativeTransportSendResult.Rejected, "unproven state was discarded");
        foreach (var result in new[] { Steamworks.EResult.k_EResultLimitExceeded, Steamworks.EResult.k_EResultInvalidParam,
                     Steamworks.EResult.k_EResultIgnored, Steamworks.EResult.k_EResultFail })
            Require(Read(result, true) == NativeTransportSendResult.Rejected, "real send failure was discarded: " + result);
    }

    private sealed class NativeSender : INativeTransportSender
    {
        internal NativeTransportSendResult FirstResult = NativeTransportSendResult.Published;
        internal List<ulong> Delivered { get; } = new();
        public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload)
        {
            var result = carrier.Identity.AuthenticatedSenderId == 41 ? FirstResult : NativeTransportSendResult.Published;
            if (result == NativeTransportSendResult.Published) Delivered.Add(carrier.Identity.AuthenticatedSenderId);
            return result;
        }
    }

    private sealed class UnusedIssuer : IAuthorityAdmissionMaterialIssuer
    {
        public bool TryIssueInitial(InitialPeerAdmissionRequest request, out PeerAdmissionMaterial material) => throw new NotSupportedException();
        public ReadyCommitToken Issue(AdmissionReadyTokenRequest request) => throw new NotSupportedException();
        public ReadyCommitToken Issue(ReadyHandoffProof proof, ReadyHandoffRevision revision) => throw new NotSupportedException();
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
