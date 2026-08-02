using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class AuthorityDeliveryReceiptContractTests
{
    internal static int RunCli()
    {
        try
        {
            DeliveryReceiptsBindAttemptOutcomeAndTransportIdentity();
            Console.WriteLine("PASS authority delivery receipt contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL authority delivery receipt contract: " + error);
            return 1;
        }
    }

    internal static void DeliveryReceiptsBindAttemptOutcomeAndTransportIdentity()
    {
        PublicReceiptContractBindsCorrelationFields();
        ReceiptLedgerPreservesAttemptIdentity();
        PublishedAndSendRejectedAreExactOutcomes();
        BindingStaleRetainsObservedGenerationWhenAvailable();
        TerminalInvalidationReceiptsPrecedeCommittedStateRemoval();
    }

    private static void PublicReceiptContractBindsCorrelationFields()
    {
        string source = Source(
            "Multiplayer/Host/Transport/AuthorityOutboxContracts.cs");
        string statuses = Enum(source, "AuthorityDeliveryStatus");
        string correlation = Type(source, "AuthorityDeliveryCorrelation");
        string receipt = Type(source, "AuthorityDeliveryReceipt");
        string receiptSource = Type(source, "IAuthorityDeliveryReceiptSource");

        foreach (string status in new[]
                 { "Published", "BindingStale", "SendRejected", "TerminalInvalidated" })
            Require(statuses, status);
        Require(receiptSource,
            "IReadOnlyList<AuthorityDeliveryReceipt> CaptureDeliveryReceipts()");
        RequireOrdered(correlation,
            "Peer = peer", "Binding = binding", "LeaseRevision = leaseRevision",
            "PayloadDigest = payloadDigest", "Value = peer.Value");
        Require(receipt,
            "ExpectedConnectionGeneration\n            => Correlation.Binding.ConnectionGeneration");
        RequireOrdered(receipt,
            "AttemptOrdinal = attemptOrdinal", "Correlation = correlation",
            "ObservedConnectionGeneration = observedConnectionGeneration",
            "Status = status", "Detail = detail ?? string.Empty");
    }

    private static void ReceiptLedgerPreservesAttemptIdentity()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.Delivery.cs");
        string type = Type(source, "ProductionAuthorityRuntimePorts");
        string record = Method(type, "RecordDeliveryLocked");
        string correlate = Method(type, "CorrelationOf");
        string observed = Method(type, "ObservedGenerationOf");
        string capture = Method(type, "CaptureDeliveryReceipts");

        RequireOrdered(record,
            "long ordinal = checked(++_nextDeliveryAttemptOrdinal)",
            "new AuthorityDeliveryReceipt(", "ordinal,", "correlation,",
            "observedGeneration,", "status,", "detail", "_deliveryReceipts.Add(receipt)");
        Require(capture, "return _deliveryReceipts.ToArray()");
        RequireOrdered(correlate,
            "request.Peer", "request.Binding", "request.LeaseRevision",
            "request.CanonicalMessage.Digest");
        Require(observed,
            "new ConnectionGeneration(connection.Identity.ConnectionGeneration)");
    }

    private static void PublishedAndSendRejectedAreExactOutcomes()
    {
        string publish = ReservationMethod("PublishCommittedLocked");

        RequireCount(publish, "_sender.TrySend", 0);
        RequireCount(publish, "P13AuthenticatedCarrierResolver", 0);
        RequireOrdered(publish,
            "P13AuthenticatedHostPeerPublicationResult result =",
            "_publisher.TryPublishHostPeer(",
            "request.Peer",
            "request.Binding",
            "reservation.Input.Connection",
            "out P13AuthenticatedTransportConnection observed",
            "if (result == P13AuthenticatedHostPeerPublicationResult.BindingStale)",
            "AuthorityDeliveryStatus.BindingStale",
            "if (result == P13AuthenticatedHostPeerPublicationResult.SendRejected)",
            "AuthorityDeliveryStatus.SendRejected",
            "if (result != P13AuthenticatedHostPeerPublicationResult.Published)",
            "_committed.Remove(key)",
            "AuthorityDeliveryStatus.Published");
    }

    private static void BindingStaleRetainsObservedGenerationWhenAvailable()
    {
        string publish = ReservationMethod("PublishCommittedLocked");

        RequireCount(publish, "AuthorityDeliveryStatus.BindingStale", 1);
        RequireOrdered(publish,
            "out P13AuthenticatedTransportConnection observed",
            "ConnectionGeneration? observedGeneration = ObservedGenerationOf(observed)",
            "if (result == P13AuthenticatedHostPeerPublicationResult.BindingStale)",
            "observedGeneration",
            "AuthorityDeliveryStatus.BindingStale");
    }

    private static void TerminalInvalidationReceiptsPrecedeCommittedStateRemoval()
    {
        string root = Type(Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.cs"),
            "ProductionAuthorityRuntimePorts");
        string trip = Method(root, "TripTerminal");
        string delivery = Type(Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.Delivery.cs"),
            "ProductionAuthorityRuntimePorts");
        string invalidate = Method(delivery, "InvalidatePendingDeliveriesLocked");

        RequireOrdered(trip,
            "_terminal = true", "InvalidatePendingDeliveriesLocked(",
            "_reserved.Clear()", "_committed.Clear()");
        RequireOrdered(invalidate,
            "foreach (DispatchReservation reservation in _committed.Values)",
            "CorrelationOf(reservation.Input.Request)",
            "ObservedGenerationOf(reservation.Input.Connection)",
            "AuthorityDeliveryStatus.TerminalInvalidated", "detail");
        Require(ReservationMethod("DispatchCommitted"),
            "if (_terminal)\n                    return RecordDeliveryLocked(\n                        correlation,\n                        null,\n                        AuthorityDeliveryStatus.TerminalInvalidated");
    }

    private static string ReservationMethod(string methodName)
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.Reservations.cs");
        return Method(Type(source, "ProductionAuthorityRuntimePorts"),
            methodName);
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "Authority delivery receipt source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();
    }

    private static string Enum(string source, string enumName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<EnumDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == enumName).ToFullString();
    }

    private static string Method(string type, string methodName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().First();
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();
    }

    private static void Require(string source, string expected)
    {
        if (!source.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Missing authority delivery receipt contract: " + expected);
    }

    private static void RequireCount(string source, string expected, int count)
    {
        int actual = source.Split(expected, StringSplitOptions.None).Length - 1;
        if (actual != count)
            throw new InvalidOperationException(
                $"Authority delivery receipt contract count for '{expected}' "
                + $"was {actual}; expected {count}.");
    }

    private static void RequireOrdered(string source, params string[] fragments)
    {
        int cursor = -1;
        foreach (string fragment in fragments)
        {
            int next = source.IndexOf(fragment, cursor + 1, StringComparison.Ordinal);
            if (next < 0)
                throw new InvalidOperationException(
                    "Missing or reordered authority delivery contract: " + fragment);
            cursor = next;
        }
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
