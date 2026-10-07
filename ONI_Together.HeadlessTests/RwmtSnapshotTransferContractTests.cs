using System;
using System.IO;

namespace ONI_Together.HeadlessTests;

internal static class RwmtSnapshotTransferContractTests
{
    internal static int RunCli()
    {
        try
        {
            SnapshotTransferHasOneAuthenticatedWirePath();
            Console.WriteLine("PASS RWMT snapshot transfer contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL RWMT snapshot transfer contract: " + error);
            return 1;
        }
    }

    private static void SnapshotTransferHasOneAuthenticatedWirePath()
    {
        string codec = Source(
            "Multiplayer/Common/Session/SnapshotTransferCodec.cs");
        Require(codec, "class SnapshotTransferCodec");
        Require(codec, "CanonicalSnapshotCodec");
        Require(codec, "MaximumTransferBytes");
        Require(codec, "SnapshotTransferEnvelope");

        string wireProtocol = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        Require(wireProtocol, "SnapshotTransfer = 5");

        string transport = Source(
            "Multiplayer/Integration/Transport/NetworkTransportPorts.cs");
        Require(transport, "NetworkHostSnapshotTransferTransportPort");
        Require(transport, "IHostSnapshotTransferTransportPort");

        string ingress = Source(
            "Multiplayer/Integration/Transport/NativeIngress.cs");
        Require(ingress, "SnapshotTransferMagic");
        Require(ingress, "WirePayloadCategory.SnapshotTransfer");

        // Every carrier gates sends on its own copy of this allow list. Missing
        // one silently refuses the category on exactly that transport.
        foreach (string carriers in new[]
                 {
                     "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.Carriers.cs",
                     "Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs",
                 })
        {
            string carrierSource = Source(carriers);
            Require(carrierSource,
                "private static bool IsWireCategory(WirePayloadCategory category)");
            Require(Method(carrierSource, "IsWireCategory", "private static bool "), "or WirePayloadCategory.SnapshotTransfer");
        }

        // The LAN carrier hands a multi-megabyte snapshot to LiteNetLib whole and
        // lets its reliable channel window it out. Hand-rolled framing and pacing
        // used to live here and were the bug: a fixed byte budget per pump ran the
        // sender past the transport's ack window, and the frames it dropped were
        // never retransmitted. Nothing may reintroduce that layer.
        string lan = Source(
            "Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs");
        Require(lan, "peer.Send(nativeWire, payload.Category == WirePayloadCategory.Presence");
        Require(lan, "? DeliveryMethod.Unreliable : DeliveryMethod.ReliableOrdered);");
        foreach (string banned in new[]
                 { "DrainOutbound", "_outbound", "FrameBytesPerPump", "TryCreateFrames" })
        {
            if (lan.Contains(banned, StringComparison.Ordinal))
                throw Failure(
                    "the LAN carrier reintroduced hand-rolled send pacing: " + banned);
        }

        string control = Source(
            "Multiplayer/Integration/Transport/SessionControlIngress.cs");
        Require(control, "IHostSnapshotTransferTransportPort SnapshotTransfer");
        Require(control, "IClientSnapshotTransferIngress ClientSnapshotTransfer");
        Require(control, "TryReceiveSnapshot");
        string publish = Method(control, "PublishAdmission");
        RequireOrdered(
            publish,
            "_hostTransport.TrySendAdmission(",
            "_promotions.TryPromoteAcceptedHostPeer(",
            "_hostSnapshotTransfer.TrySendSnapshot(");
        // One peer's failed transfer refuses that peer; it must not terminate
        // the ingress and take the whole live session down with it.
        RequireOrdered(
            publish,
            "_hostSnapshotTransfer.TrySendSnapshot(",
            "return SessionControlIngressStatus.Rejected;");
        // An admission that lands after its transfer has to release it.
        Require(control, "_clientSnapshotTransfer.TryFlushPending()");

        string receiver = Source(
            "Multiplayer/Integration/Transport/SnapshotTransferIngress.cs");
        Require(receiver, "AuthenticatedClientSessionProjectionSlot");
        Require(receiver, "transfer.Manifest.SnapshotGeneration");
        Require(receiver, "IsExactTransfer(");
        Require(receiver, "SealedArtifactTransferHandoff");
        Require(receiver, "PublishTransferred");
        Require(receiver, "source.SenderIsHost");
        // Reassembly is one shot, so a transfer that beats its admission has to
        // be retained rather than dropped.
        Require(receiver, "TryFlushPending()");
        Require(receiver, "private SnapshotTransferEnvelope _pending;");

        // An oversized world refuses the joiner; it must not throw out of the
        // inbound dispatch as an opaque native pump fault.
        Require(
            Method(transport, "TrySendSnapshot", "public bool "),
            "catch (ArgumentException error)");

        string lifecycle = Source(
            "Multiplayer/Integration/Runtime/SealedArtifactLifecycle.cs");
        Require(lifecycle, "CreateTransferHandoff");
        Require(lifecycle, "PublishFromTransferHandoff");

        string bootstrap = Source(
            "Multiplayer/Integration/Transport/AuthenticatedControlBootstrap.Contracts.cs");
        Require(bootstrap, "IHostGenerationAdmissionFactsSource HostGenerationFacts");
        Require(bootstrap, "ISnapshotTransferVerifier SnapshotTransfers");
        Require(bootstrap, "SealedArtifactTransferHandoff ClientSnapshotTarget");

        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs");
        RequireOrdered(
            composition,
            "admissionFacts",
            "CreateTransferHandoff()",
            "new AuthenticatedControlBootstrapInputs(");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Method(
        string source,
        string methodName,
        string signaturePrefix = "private SessionControlIngressStatus ")
    {
        string marker = signaturePrefix + methodName;
        int start = source.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
            throw Failure("method is missing: " + methodName);
        int next = source.IndexOf("\n        private ", start + marker.Length,
            StringComparison.Ordinal);
        return next < 0 ? source[start..] : source[start..next];
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0 || current <= previous)
                throw Failure("missing or out-of-order token: " + token);
            previous = current;
        }
    }

    private static void Require(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            return;
        throw Failure("missing required token: " + token);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new DirectoryInfo(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName,
                        "ONI_Together.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw Failure("repository root was not found");
    }

    private static InvalidOperationException Failure(string detail)
        => new InvalidOperationException(
            "RWMT snapshot transfer contract violation: " + detail);
}
