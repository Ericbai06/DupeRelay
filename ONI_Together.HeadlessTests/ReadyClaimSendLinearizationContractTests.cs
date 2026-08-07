using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ReadyClaimSendLinearizationContractTests
{
    internal static int RunCli()
    {
        try
        {
            ExactAdmissionClaimValidationAndSendOrdering();
            Console.WriteLine("PASS  Ready claim/send linearization contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL  Ready claim/send linearization contract: " + error);
            return 1;
        }
    }

    internal static void ExactAdmissionClaimValidationAndSendOrdering()
    {
        AdmissionConstructsOnePeerAndBindingLineage();
        ReconnectClaimValidationIsExactBeforeRotation();
        PersistedLeaseAttachRejectsMismatchedSender();
        AdmissionTransportValidatesPeerBindingBeforeSend();
        HostAdmissionSendsBeforePromotion();
        ClientHandshakeLinearizesPendingStateAroundSend();
        AuthenticatedHostPeerPublisherLinearizesValidationAndSend();
    }

    private static void AuthenticatedHostPeerPublisherLinearizesValidationAndSend()
    {
        string lifecycle = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        string statuses = Enum(lifecycle,
            "AuthenticatedHostPeerPublicationResult");
        string publisher = Type(lifecycle,
            "IAuthenticatedHostPeerPublisher");

        RequireOrdered(statuses,
            "Published = 1", "BindingStale = 2", "SendRejected = 3");
        Require(publisher,
            "AuthenticatedHostPeerPublicationResult TryPublishHostPeer(");
        RequireOrdered(publisher,
            "LogicalPeerId peer", "ConnectionBinding binding",
            "AuthenticatedTransportConnection expectedConnection",
            "WirePayload payload",
            "out AuthenticatedTransportConnection observedConnection");

        string directory = Source(
            "Multiplayer/Integration/Runtime/TransportDirectories.cs");
        string publish = Method(
            Type(directory, "NetworkSessionTransportDirectory"),
            "TryPublishHostPeer");
        RequireOrdered(publish,
            "lock (_gate)",
            "observedConnection = null",
            "TryResolveMatchingHostPeer(",
            "peer,",
            "binding,",
            "out AuthenticatedTransportConnection current)",
            "ReferenceEquals(current, expectedConnection)",
            "observedConnection = current",
            "TryGetMatchingPeerCarrier(",
            "current,",
            "out NativeTransportCarrier carrier)",
            "_publisher.TrySend(carrier, payload)");
        Require(publish, "AuthenticatedHostPeerPublicationResult.BindingStale");
        Require(publish, "AuthenticatedHostPeerPublicationResult.SendRejected");
        Require(publish, "AuthenticatedHostPeerPublicationResult.Published");

        string slot = Source(
            "Multiplayer/Integration/Runtime/ProductionProcessTransportBindingSlot.cs");
        string slotPublish = Method(
            Type(slot, "ProductionProcessTransportBindingSlot"),
            "TryPublishHostPeer");
        RequireOrdered(slotPublish,
            "ProductionSessionControl active = Capture()",
            "active == null",
            "active.Connections.TryPublishHostPeer(",
            "out observedConnection");

        string factory = Source(
            "Multiplayer/Integration/Transport/ProductionSessionFactory.cs");
        string prepare = Method(
            Type(factory, "ProductionSessionControlFactory"), "PrepareBootstrap");
        RequireOrdered(prepare,
            "AuthenticatedControlBootstrapInputs inputs",
            "new AuthenticatedControlBootstrap(",
            "inputs ?? throw new ArgumentNullException(nameof(inputs))");
        string bootstrap = Source(
            "Multiplayer/Integration/Transport/AuthenticatedControlBootstrap.cs");
        RequireOrdered(bootstrap,
            "internal AuthenticatedControlBootstrap(",
            "Connections = new NetworkSessionTransportDirectory()",
            "TransportLifecycle = new SessionTransportLifecycle(Connections)",
            "Connections.BindPublisher(TransportLifecycle)");

        string runtime = Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.Reservations.cs");
        string commit = Method(
            Type(runtime, "ProductionAuthorityRuntimePorts"),
            "PublishCommittedLocked");
        RequireOrdered(commit,
            "WirePayload.TryCreate(",
            "_publisher.TryPublishHostPeer(");
        RequireOrdered(commit,
            "AuthenticatedHostPeerPublicationResult.BindingStale",
            "AuthorityDeliveryStatus.BindingStale");
        RequireOrdered(commit,
            "AuthenticatedHostPeerPublicationResult.SendRejected",
            "AuthorityDeliveryStatus.SendRejected");
        RequireOrdered(commit,
            "AuthenticatedHostPeerPublicationResult.Published",
            "AuthorityDeliveryStatus.Published");
        Require(commit, "reservation.Input.Connection");
        Require(commit, "request.Peer");
        Require(commit, "request.Binding");
        Require(commit, "out AuthenticatedTransportConnection observed");
        Require(commit, "ObservedGenerationOf(observed)");
        RequireAbsent(commit, "_connections.TryResolveHostPeer(");
        RequireAbsent(commit, "AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(");
        RequireAbsent(commit, "_sender.TrySend(");

        string runtimeRoot = Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.cs");
        Require(runtimeRoot,
            "private readonly IAuthenticatedHostPeerPublisher _publisher;");
        Require(runtimeRoot,
            "IAuthenticatedHostPeerPublisher publisher");
    }

    private static void AdmissionConstructsOnePeerAndBindingLineage()
    {
        string source = Source(
            "Multiplayer/Host/Joining/SessionAdmissionService.cs");
        string resolve = Method(
            Type(source, "SessionAdmissionService"), "ResolveClientBinding");
        string create = Method(
            Type(source, "SessionAdmissionService"), "CreateAdmission");

        RequireOrdered(resolve,
            "if (transport == null || transport.SenderIsHost)",
            "_ports.TrustedBindings.TryResolve(transport, out ConnectionBinding binding)",
            "binding == null",
            "binding.ConnectionGeneration.Value != transport.ConnectionGeneration");
        RequireOrdered(create,
            "mode == AdmissionMode.Reconnect",
            "new ClientRestoreDescriptor(",
            "mode == AdmissionMode.Fresh",
            "new ClientAdmission(",
            "material.Peer,",
            "LeaseBinding.FromTrustedConnection(binding)");
    }

    private static void ReconnectClaimValidationIsExactBeforeRotation()
    {
        string service = Source(
            "Multiplayer/Host/Joining/SessionAdmissionService.cs");
        string validate = Method(
            Type(service, "SessionAdmissionService"),
            "ValidateReconnectRequest");
        RequireOrdered(validate,
            "reconnect.Peer.Value",
            "replacementBinding.AuthenticatedSenderId",
            "current.Peer.Value",
            "replacementBinding.AuthenticatedSenderId",
            "reconnect.PreviousLeaseBinding.Equals(",
            "LeaseBinding.FromTrustedConnection(current.Binding)",
            "reconnect.CredentialLineage.Equals(current.CredentialLineage)");

        string ledger = Source(
            "Multiplayer/Host/Joining/HostPeerAuthorityLeaseLedger.cs");
        string reserve = Method(
            Type(ledger, "HostPeerAuthorityLeaseLedger"), "ReserveReconnect");
        RequireOrdered(reserve,
            "HostPeerAuthorityLease current = Read(claim.Peer)",
            "current.Peer.Value",
            "current.Binding.AuthenticatedSenderId",
            "claim.Peer.Value",
            "claim.ReplacementBinding.AuthenticatedSenderId",
            "current.Binding.Equals(claim.PreviousBinding)",
            "current.CredentialLineage.Equals(claim.CredentialLineage)",
            "current.Stage == HostPeerLeaseStage.Terminal",
            "PeerLeaseRevision nextRevision",
            "credentials.TryReserveRotation(");
    }

    private static void AdmissionTransportValidatesPeerBindingBeforeSend()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/NetworkTransportPorts.cs");
        string transport = Method(
            Type(source, "NetworkHostSessionControlTransportPort"),
            "TrySendAdmission");

        RequireOrdered(transport,
            "peer == null || canonicalAdmissionBytes == null",
            "_admissionCodec.TryDecode(",
            "admission.Peer.Value",
            "peer.Source.AuthenticatedSenderId.ToString(",
            "admission.LeaseBinding.Equals(peer.LeaseBinding)",
            "peer.LeaseBinding)",
            "_carriers.TryResolveHostPeerCarrier(",
            "WirePayloadCategory.SessionControl",
            "return _sender.TrySend(carrier, payload);");
    }

    private static void PersistedLeaseAttachRejectsMismatchedSender()
    {
        string source = Source(
            "Multiplayer/Host/Joining/HostPeerAuthorityLeaseLedger.cs");
        string attach = Method(
            Type(source, "HostPeerAuthorityLeaseLedger"),
            "AttachAuthenticatedPeer");
        string exact = Method(
            Type(source, "HostPeerAuthorityLeaseLedger"),
            "HasExactBinding");

        RequireOrdered(attach,
            "lease.Binding == null",
            "lease.Peer.Value",
            "lease.Binding.AuthenticatedSenderId",
            "HostAuthorityFailureCode.BindingConflict",
            "_leases.ContainsKey(lease.Peer)");
        RequireOrdered(exact,
            "peer.Value",
            "binding.AuthenticatedSenderId",
            "lease.Binding.Equals(binding)",
            "lease.Peer.Value",
            "lease.Binding.AuthenticatedSenderId");
    }

    private static void HostAdmissionSendsBeforePromotion()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionControlIngress.cs");
        string publish = Method(
            Type(source, "SessionControlIngress"), "PublishAdmission");

        RequireOrdered(publish,
            "result.Disposition != SessionAdmissionDisposition.Accepted",
            "result.Admission == null",
            "result.Admission.Peer.Value",
            "peer.Source.AuthenticatedSenderId.ToString(",
            "result.Admission.LeaseBinding.Equals(",
            "ImmutablePayload encoded = _admissionCodec.Encode(result.Admission)",
            "_hostTransport.TrySendAdmission(peer, encoded)",
            "_promotions.TryPromoteAcceptedHostPeer(",
            "return SessionControlIngressStatus.Applied;");
    }

    private static void ClientHandshakeLinearizesPendingStateAroundSend()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/ClientHandshakeDriver.cs");
        string hello = Method(
            Type(source, "ClientHandshakeDriver"), "TryStartHello");
        string reconnect = Method(
            Type(source, "ClientHandshakeDriver"), "TryStartReconnect");
        string accept = Method(
            Type(source, "ClientHandshakeDriver"), "TryAcceptAdmissionLocked");
        string install = Method(
            Type(source, "ClientHandshakeDriver"), "TryInstallProjectionLocked");

        RequireOrdered(hello,
            "if (_state != ClientHandshakeState.Unbound)",
            "_state = ClientHandshakeState.HelloPending",
            "_transport.TrySendHello(encoded)",
            "_state = ClientHandshakeState.Unbound");
        RequireOrdered(reconnect,
            "if (_state != ClientHandshakeState.Unbound)",
            "_state = ClientHandshakeState.ReconnectPending",
            "_transport.TrySendReconnect(encoded)",
            "_state = ClientHandshakeState.Unbound");
        RequireOrdered(accept,
            "admission.Mode != pendingMode",
            "admission.RestoreDescriptor.Mode != pendingMode",
            "!source.SenderIsHost",
            "_bindings.TryResolveClientHost(source, out TrustedTransportBinding host)",
            "_adoptedLeaseBinding.Equals(admission.L",
            "easeBinding))",
            "_adoptedLeaseBinding = admission.LeaseBinding",
            "new TrustedTransportBinding(",
            "_adoptedLeaseBinding)",
            "TryInstallProjectionLocked(admission, adoptedHost)");
        RequireOrdered(install,
            "_materializer.TryMaterialize(admission, host,",
            "_projections.TryBind(admission, host, projection)",
            "_promotions.TryPromoteAcceptedClientHost(host, admission)",
            "_state = ClientHandshakeState.AdmissionInstalled");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "Ready claim/send source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();

    private static string Enum(string source, string enumName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<EnumDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == enumName).ToFullString();

    private static string Method(string type, string methodName)
        => CSharpSyntaxTree.ParseText(type).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();

    private static void RequireOrdered(string source, params string[] fragments)
    {
        int cursor = -1;
        foreach (string fragment in fragments)
        {
            int next = source.IndexOf(fragment, cursor + 1, StringComparison.Ordinal);
            if (next < 0)
                throw new InvalidOperationException(
                    "Missing or reordered  Ready claim/send contract: " + fragment);
            cursor = next;
        }
    }

    private static void Require(string source, string expected)
    {
        if (!source.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Missing  Ready claim/send contract: " + expected);
    }

    private static void RequireAbsent(string source, string forbidden)
    {
        if (source.Contains(forbidden, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Unexpected split  Ready claim/send boundary: " + forbidden);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }
}
