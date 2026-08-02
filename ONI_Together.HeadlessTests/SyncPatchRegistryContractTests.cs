using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.HeadlessTests;

internal static class SyncPatchRegistryContractTests
{
    internal static void SyncPatchRegistryContractIsTypedAndFailClosed()
    {
        SyncMethodDescriptor descriptor = Descriptor("alpha", "fingerprint-alpha");
        var proposal = new ProposalRegistryId("proposal.alpha");
        var first = new RegistryId("execution.first");
        var second = new RegistryId("execution.second");

        var client = new SyncMethodRegistration(descriptor,
            new SyncMethodRegistrationMode.ClientProposal(proposal, new[] { second, first }));
        var observation = new SyncMethodRegistration(Descriptor("observation", "fingerprint-observation"),
            new SyncMethodRegistrationMode.HostNativeObservation(new RegistryId("execution.observation")));

        Require(client.Mode is SyncMethodRegistrationMode.ClientProposal,
            "Client proposal registration did not retain its typed mode.");
        Require(observation.Mode is SyncMethodRegistrationMode.HostNativeObservation,
            "Host-native observation registration did not retain its typed mode.");
        Require(client.CanonicalIdentity.Contains("client-proposal|proposal.alpha|execution.first", StringComparison.Ordinal),
            "Client route identity was not canonically ordered.");
        Require(observation.CanonicalIdentity.Contains("host-native-observation|execution.observation", StringComparison.Ordinal),
            "Observation identity incorrectly encoded a proposal route.");
        Require(client.ContractFingerprint.Equals(new SyncMethodRegistration(descriptor,
                new SyncMethodRegistrationMode.ClientProposal(proposal, new[] { first, second }))
            .ContractFingerprint), "Canonical client registration fingerprint was unstable.");

        Throws<ArgumentException>(() => _ = new SyncMethodRegistrationMode.ClientProposal(new[]
        {
            new SyncMethodRoute(proposal, first), new SyncMethodRoute(proposal, second)
        }), "A multi-route client proposal accepted duplicate proposal ids.");

        var builder = new SyncPatchRegistryBuilder().AddMethod(client).AddMethod(observation);
        SyncPatchRegistry frozen = builder.Freeze();
        Require(frozen.TryGet(descriptor.BindingKey, out ISyncPatchRegistration resolved)
                && ReferenceEquals(client, resolved),
            "Frozen registry did not route the exact typed registration.");
        Require(frozen.GetByKind(SyncPatchKind.Method).Count == 2,
            "Frozen registry lost typed method registrations.");
        Throws<InvalidOperationException>(() => builder.AddMethod(new SyncMethodRegistration(
                Descriptor("after-freeze", "fingerprint-after-freeze"),
                new SyncMethodRegistrationMode.HostNativeObservation(new RegistryId("execution.after-freeze")))),
            "Frozen registry builder accepted a new registration.");
        Throws<InvalidOperationException>(() => new SyncPatchRegistryBuilder()
            .AddMethod(client)
            .AddMethod(new SyncMethodRegistration(descriptor,
                new SyncMethodRegistrationMode.HostNativeObservation(new RegistryId("execution.duplicate")))),
            "Duplicate binding key was accepted by the typed registry.");
    }

    private static SyncMethodDescriptor Descriptor(string method, string fingerprint)
        => new("ONI_Together.HeadlessTests.TypedRegistration", method,
            new[] { "System.Int32" }, "System.Void", ProposalReturnPolicy.Void, "", fingerprint);

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    private static void Throws<TException>(Action action, string failure)
        where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(failure);
    }
}
