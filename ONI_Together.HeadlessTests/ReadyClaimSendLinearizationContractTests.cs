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
            Console.WriteLine("PASS P13 Ready claim/send linearization contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL P13 Ready claim/send linearization contract: " + error);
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
            "Multiplayer/Integration/Transport/P13SessionTransportLifecycleContracts.cs");
        string statuses = Enum(lifecycle,
            "P13AuthenticatedHostPeerPublicationResult");
        string publisher = Type(lifecycle,
            "IP13AuthenticatedHostPeerPublisher");

        RequireOrdered(statuses,
            "Published = 1", "BindingStale = 2", "SendRejected = 3");
        Require(publisher,
            "P13AuthenticatedHostPeerPublicationResult TryPublishHostPeer(");
        RequireOrdered(publisher,
            "LogicalPeerId peer", "ConnectionBinding binding",
            "P13AuthenticatedTransportConnection expectedConnection",
            "P13WirePayload payload",
            "out P13AuthenticatedTransportConnection observedConnection");

        string directory = Source(
            "Multiplayer/Integration/Runtime/P13TransportDirectories.cs");
        string publish = Method(
            Type(directory, "NetworkP13SessionTransportDirectory"),
            "TryPublishHostPeer");
        RequireOrdered(publish,
            "lock (_gate)",
            "observedConnection = null",
            "TryResolveMatchingHostPeer(",
            "peer,",
            "binding,",
            "out P13AuthenticatedTransportConnection current)",
            "ReferenceEquals(current, expectedConnection)",
            "observedConnection = current",
            "TryGetMatchingPeerCarrier(",
            "current,",
            "out P13NativeTransportCarrier carrier)",
            "_publisher.TrySend(carrier, payload)");
        Require(publish, "P13AuthenticatedHostPeerPublicationResult.BindingStale");
        Require(publish, "P13AuthenticatedHostPeerPublicationResult.SendRejected");
        Require(publish, "P13AuthenticatedHostPeerPublicationResult.Published");

        string slot = Source(
            "Multiplayer/Integration/Runtime/ProductionProcessTransportBindingSlot.cs");
        string slotPublish = Method(
            Type(slot, "ProductionProcessTransportBindingSlot"),
            "TryPublishHostPeer");
        RequireOrdered(slotPublish,
            "ProductionP13SessionControl active = Capture()",
            "active == null",
            "active.Connections.TryPublishHostPeer(",
            "out observedConnection");

        string factory = Source(
            "Multiplayer/Integration/Transport/ProductionP13SessionFactory.cs");
        string prepare = Method(
            Type(factory, "ProductionP13SessionControlFactory"), "PrepareBootstrap");
        RequireOrdered(prepare,
            "P13AuthenticatedControlBootstrapInputs inputs",
            "new P13AuthenticatedControlBootstrap(",
            "inputs ?? throw new ArgumentNullException(nameof(inputs))");
        string bootstrap = Source(
            "Multiplayer/Integration/Transport/P13AuthenticatedControlBootstrap.cs");
        RequireOrdered(bootstrap,
            "internal P13AuthenticatedControlBootstrap(",
            "Connections = new NetworkP13SessionTransportDirectory()",
            "TransportLifecycle = new P13SessionTransportLifecycle(Connections)",
            "Connections.BindPublisher(TransportLifecycle)");

        string runtime = Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.Reservations.cs");
        string commit = Method(
            Type(runtime, "ProductionAuthorityRuntimePorts"),
            "PublishCommittedLocked");
        RequireOrdered(commit,
            "P13WirePayload.TryCreate(",
            "_publisher.TryPublishHostPeer(");
        RequireOrdered(commit,
            "P13AuthenticatedHostPeerPublicationResult.BindingStale",
            "AuthorityDeliveryStatus.BindingStale");
        RequireOrdered(commit,
            "P13AuthenticatedHostPeerPublicationResult.SendRejected",
            "AuthorityDeliveryStatus.SendRejected");
        RequireOrdered(commit,
            "P13AuthenticatedHostPeerPublicationResult.Published",
            "AuthorityDeliveryStatus.Published");
        Require(commit, "reservation.Input.Connection");
        Require(commit, "request.Peer");
        Require(commit, "request.Binding");
        Require(commit, "out P13AuthenticatedTransportConnection observed");
        Require(commit, "ObservedGenerationOf(observed)");
        RequireAbsent(commit, "_connections.TryResolveHostPeer(");
        RequireAbsent(commit, "P13AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(");
        RequireAbsent(commit, "_sender.TrySend(");

        string runtimeRoot = Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.cs");
        Require(runtimeRoot,
            "private readonly IP13AuthenticatedHostPeerPublisher _publisher;");
        Require(runtimeRoot,
            "IP13AuthenticatedHostPeerPublisher publisher");
    }

    private static void AdmissionConstructsOnePeerAndBindingLineage()
    {
        string source = Source(
            "Multiplayer/Host/Joining/P13SessionAdmissionService.cs");
        string resolve = Method(
            Type(source, "P13SessionAdmissionService"), "ResolveClientBinding");
        string create = Method(
            Type(source, "P13SessionAdmissionService"), "CreateAdmission");

        RequireOrdered(resolve,
            "if (transport == null || transport.SenderIsHost)",
            "_ports.TrustedBindings.TryResolve(transport, out ConnectionBinding binding)",
            "binding == null",
            "binding.ConnectionGeneration.Value != transport.ConnectionGeneration");
        RequireOrdered(create,
            "mode == P13AdmissionMode.Reconnect",
            "new P13ClientRestoreDescriptor(",
            "mode == P13AdmissionMode.Fresh",
            "new P13ClientAdmission(",
            "material.Peer,",
            "P13LeaseBinding.FromTrustedConnection(binding)");
    }

    private static void ReconnectClaimValidationIsExactBeforeRotation()
    {
        string service = Source(
            "Multiplayer/Host/Joining/P13SessionAdmissionService.cs");
        string validate = Method(
            Type(service, "P13SessionAdmissionService"),
            "ValidateReconnectRequest");
        RequireOrdered(validate,
            "reconnect.Peer.Value",
            "replacementBinding.AuthenticatedSenderId",
            "current.Peer.Value",
            "replacementBinding.AuthenticatedSenderId",
            "reconnect.PreviousLeaseBinding.Equals(",
            "P13LeaseBinding.FromTrustedConnection(current.Binding)",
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
            Type(source, "NetworkP13HostSessionControlTransportPort"),
            "TrySendAdmission");

        RequireOrdered(transport,
            "peer == null || canonicalAdmissionBytes == null",
            "_admissionCodec.TryDecode(",
            "admission.Peer.Value",
            "peer.Source.AuthenticatedSenderId.ToString(",
            "admission.LeaseBinding.Equals(",
            "P13LeaseBinding.FromTrustedConnection(peer.Connection)",
            "_carriers.TryResolveHostPeerCarrier(",
            "P13WirePayloadCategory.SessionControl",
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
            "Multiplayer/Integration/Transport/P13SessionControlIngress.cs");
        string publish = Method(
            Type(source, "P13SessionControlIngress"), "PublishAdmission");

        RequireOrdered(publish,
            "result.Disposition != P13SessionAdmissionDisposition.Accepted",
            "result.Admission == null",
            "result.Admission.Peer.Value",
            "peer.Source.AuthenticatedSenderId.ToString(",
            "result.Admission.LeaseBinding.Equals(",
            "ImmutablePayload encoded = _admissionCodec.Encode(result.Admission)",
            "_hostTransport.TrySendAdmission(peer, encoded)",
            "_promotions.TryPromoteAcceptedHostPeer(",
            "return P13SessionControlIngressStatus.Applied;");
    }

    private static void ClientHandshakeLinearizesPendingStateAroundSend()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/P13ClientHandshakeDriver.cs");
        string hello = Method(
            Type(source, "P13ClientHandshakeDriver"), "TryStartHello");
        string reconnect = Method(
            Type(source, "P13ClientHandshakeDriver"), "TryStartReconnect");
        string accept = Method(
            Type(source, "P13ClientHandshakeDriver"), "TryAcceptAdmissionLocked");
        string install = Method(
            Type(source, "P13ClientHandshakeDriver"), "TryInstallProjectionLocked");

        RequireOrdered(hello,
            "if (_state != P13ClientHandshakeState.Unbound)",
            "_state = P13ClientHandshakeState.HelloPending",
            "_transport.TrySendHello(encoded)",
            "_state = P13ClientHandshakeState.Unbound");
        RequireOrdered(reconnect,
            "if (_state != P13ClientHandshakeState.Unbound)",
            "_state = P13ClientHandshakeState.ReconnectPending",
            "_transport.TrySendReconnect(encoded)",
            "_state = P13ClientHandshakeState.Unbound");
        RequireOrdered(accept,
            "admission.Mode != pendingMode",
            "admission.RestoreDescriptor.Mode != pendingMode",
            "!source.SenderIsHost",
            "_bindings.TryResolveClientHost(source, out P13TrustedTransportBinding host)",
            "admission.LeaseBinding.Equals(",
            "P13LeaseBinding.FromTrustedConnection(host.Connection)",
            "TryInstallProjectionLocked(admission, host)");
        RequireOrdered(install,
            "_materializer.TryMaterialize(admission, host,",
            "_projections.TryBind(admission, host, projection)",
            "_promotions.TryPromoteAcceptedClientHost(host, admission)",
            "_state = P13ClientHandshakeState.AdmissionInstalled");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "P13 Ready claim/send source is missing: " + path);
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
                    "Missing or reordered P13 Ready claim/send contract: " + fragment);
            cursor = next;
        }
    }

    private static void Require(string source, string expected)
    {
        if (!source.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Missing P13 Ready claim/send contract: " + expected);
    }

    private static void RequireAbsent(string source, string forbidden)
    {
        if (source.Contains(forbidden, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Unexpected split P13 Ready claim/send boundary: " + forbidden);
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
