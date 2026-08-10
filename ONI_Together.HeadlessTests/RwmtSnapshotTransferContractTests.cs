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

        string steamCarriers = Source(
            "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.Carriers.cs");
        Require(steamCarriers, "private static bool IsWireCategory(WirePayloadCategory category)");
        Require(steamCarriers, "or WirePayloadCategory.SnapshotTransfer;");

        string control = Source(
            "Multiplayer/Integration/Transport/SessionControlIngress.cs");
        Require(control, "IHostSnapshotTransferTransportPort SnapshotTransfer");
        Require(control, "IClientSnapshotTransferIngress ClientSnapshotTransfer");
        Require(control, "TryReceiveSnapshot");
        RequireOrdered(
            Method(control, "PublishAdmission"),
            "_hostTransport.TrySendAdmission(",
            "_promotions.TryPromoteAcceptedHostPeer(",
            "_hostSnapshotTransfer.TrySendSnapshot(");

        string receiver = Source(
            "Multiplayer/Integration/Transport/SnapshotTransferIngress.cs");
        Require(receiver, "AuthenticatedClientSessionProjectionSlot");
        Require(receiver, "SnapshotTransfer.Manifest");
        Require(receiver, "IsExactTransfer(");
        Require(receiver, "SealedArtifactTransferHandoff");
        Require(receiver, "PublishTransferred");
        Require(receiver, "source.SenderIsHost");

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

    private static string Method(string source, string methodName)
    {
        string marker = "private SessionControlIngressStatus " + methodName;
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
