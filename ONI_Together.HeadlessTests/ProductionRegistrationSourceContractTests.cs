using System.Reflection;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.HeadlessTests;

internal static class ProductionRegistrationSourceContractTests
{
    internal static void TypedSourcesFreezeWithProvenanceAndLifecycleSeparation()
    {
        var proposal = new ProposalSource("z.proposal");
        var execution = new ExecutionSource("a.execution");
        var planner = new PlannerSource("m.planner");
        var bundle = new ProductionRegistrationSourceBundle(
            new[] { proposal }, new[] { execution }, new[] { planner });

        Require(bundle.Proposals.Count == 1 && ReferenceEquals(bundle.Proposals[0], proposal),
            "Proposal source role was not preserved.");
        Require(bundle.Executions.Count == 1 && ReferenceEquals(bundle.Executions[0], execution),
            "Execution source role was not preserved.");
        Require(bundle.Planners.Count == 1 && ReferenceEquals(bundle.Planners[0], planner),
            "Planner source role was not preserved.");
        Require(bundle.SourceIds.SequenceEqual(new[] { "a.execution", "m.planner", "z.proposal" }),
            "Production source provenance was not canonically frozen.");
        Throws<ArgumentException>(() => _ = new ProductionRegistrationSourceBundle(
            new IProductionProposalRegistrationSource[] { new ProposalSource("duplicate") },
            new IProductionExecutionRegistrationSource[] { new ExecutionSource("duplicate") },
            new IProductionPlannerRegistrationSource[] { new PlannerSource("planner") }),
            "Duplicate source provenance was accepted.");
        Throws<ArgumentException>(() => _ = new ProductionRegistrationSourceBundle(
            Array.Empty<IProductionProposalRegistrationSource>(), new[] { execution }, new[] { planner }),
            "An empty typed source role was accepted.");
        VerifyPlannerFingerprintAndSemanticDigestLayout();
    }

    private static void VerifyPlannerFingerprintAndSemanticDigestLayout()
    {
        HostCommandPlannerRegistry stable = FreezePlanner("proposal.alpha", new PlannerA());
        HostCommandPlannerRegistry same = FreezePlanner("proposal.alpha", new PlannerA());
        HostCommandPlannerRegistry changedProposal = FreezePlanner("proposal.beta", new PlannerA());
        HostCommandPlannerRegistry changedPlanner = FreezePlanner("proposal.alpha", new PlannerB());
        Require(stable.Fingerprint.Equals(same.Fingerprint), "Planner fingerprint was not stable.");
        Require(!stable.Fingerprint.Equals(changedProposal.Fingerprint), "Planner fingerprint ignored proposal id.");
        Require(!stable.Fingerprint.Equals(changedPlanner.Fingerprint), "Planner fingerprint ignored concrete planner type.");

        SyncRegistry executions = Construct<SyncRegistry>((object)new ISyncRegistration[] { new Execution() });
        ProposalRegistry proposals = Construct<ProposalRegistry>((object)new IProposalRegistration[]
            { new Proposal("proposal.alpha") }, executions.Fingerprint);
        var patches = new SyncPatchRegistryBuilder().AddMethod(new SyncMethodRegistration(
            new SyncMethodDescriptor("tests.Registry", "Patch", Array.Empty<string>(), "System.Void",
                ProposalReturnPolicy.Void, "", "patch-fingerprint"),
            new SyncMethodRegistrationMode.HostNativeObservation(new RegistryId("execution.alpha")))).Freeze();
        var contributor = new RegistryFingerprintSnapshotContributor(executions, proposals, patches, stable.Fingerprint);
        byte[] bytes = contributor.CaptureCanonicalState().ToArray();
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Require(reader.ReadInt32() == 3, "Registry fingerprint contributor schema is not v3.");
        Require(reader.ReadBytes(32).SequenceEqual(executions.Fingerprint.Digest.ToArray()), "v3 execution digest is wrong.");
        Require(reader.ReadBytes(32).SequenceEqual(proposals.Fingerprint.Digest.ToArray()), "v3 proposal digest is wrong.");
        Require(reader.ReadBytes(32).SequenceEqual(patches.Fingerprint.Digest.ToArray()), "v3 patch digest is wrong.");
        Require(reader.ReadBytes(32).SequenceEqual(stable.Fingerprint.Digest.ToArray()), "v3 planner digest is wrong.");
        Require(reader.BaseStream.Position == reader.BaseStream.Length, "v3 contributor wrote an unexpected digest layout.");
    }

    private static HostCommandPlannerRegistry FreezePlanner(string id, IHostCommandPlanner<PlannerProposal> planner)
    {
        ProposalRegistry proposals = Construct<ProposalRegistry>((object)new IProposalRegistration[] { new Proposal(id) },
            new SyncRegistryFingerprint(StableFingerprint.FromOrderedValues(new[] { "execution" })));
        var builder = new HostCommandPlannerRegistryBuilder().Add(new ProposalRegistryId(id), planner);
        return builder.Freeze(proposals);
    }

    private static T Construct<T>(params object[] arguments)
        => (T)(typeof(T).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single().Invoke(arguments));

    private sealed class ProposalSource(string id) : IProductionProposalRegistrationSource
    {
        public string SourceId => id;
        public void RegisterProposals(ONI_Together.Multiplayer.Common.Syncing.ProposalRegistryBuilder builder) { }
    }
    private sealed class ExecutionSource(string id) : IProductionExecutionRegistrationSource
    {
        public string SourceId => id;
        public void RegisterExecutions(ONI_Together.Multiplayer.Common.Syncing.SyncRegistryBuilder builder) { }
    }
    private sealed class PlannerSource(string id) : IProductionPlannerRegistrationSource
    {
        public string SourceId => id;
        public void RegisterHostPlanners(ONI_Together.Multiplayer.Host.Admission.HostCommandPlannerRegistryBuilder builder) { }
    }
    private sealed class PlannerProposal : ICommandProposal { }
    private sealed class PlannerA : IHostCommandPlanner<PlannerProposal>
    { public HostCommandPlan Plan(TrustedProposalIngress i, PlannerProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector r) => throw new NotSupportedException(); }
    private sealed class PlannerB : IHostCommandPlanner<PlannerProposal>
    { public HostCommandPlan Plan(TrustedProposalIngress i, PlannerProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector r) => throw new NotSupportedException(); }
    private sealed class Proposal(string id) : IProposalRegistration
    {
        public ProposalRegistryId Id { get; } = new(id); public CommandScope Scope => CommandScope.Global;
        public AuthorityPolicy AuthorityPolicy => AuthorityPolicy.AnyReadyPeer; public string ProposalContractIdentity => typeof(PlannerProposal).FullName!;
        public string CodecId => "test.codec"; public int ProposalSchemaVersion => 1; public int MaximumProposalBytes => 1;
        public IReadOnlyList<RegistryId> AllowedOutputRegistrations => new[] { new RegistryId("execution.alpha") };
        public string CanonicalIdentity => Id.Value + "|" + ProposalContractIdentity; public ImmutableDigest ContractFingerprint => StableFingerprint.FromOrderedValues(new[] { CanonicalIdentity });
        public bool Decode(ImmutablePayload bytes, out ICommandProposal proposal, out string error) { proposal = null!; error = ""; return false; }
    }
    private sealed class Execution : ISyncRegistration
    {
        public RegistryId Id { get; } = new("execution.alpha"); public CommandKind Kind => CommandKind.Build; public CommandScope Scope => CommandScope.Global;
        public SyncCommandDescriptor Descriptor { get; } = new("test.execution", "schema", "execution-fingerprint"); public AuthorityPolicy AuthorityPolicy => AuthorityPolicy.AnyReadyPeer;
        public int PayloadSchemaVersion => 1; public int MaximumPayloadBytes => 1; public string CanonicalIdentity => "execution.alpha|test";
        public ImmutableDigest ContractFingerprint => StableFingerprint.FromOrderedValues(new[] { CanonicalIdentity });
        public bool DecodePayload(ImmutablePayload e, out ICommandPayload p, out string error) { p = null!; error = ""; return false; }
        public ImmutablePayload EncodePayload(ICommandPayload p) => throw new NotSupportedException();
        public bool ResolveTarget(ICommandPayload p, SyncTargetId t, out IResolvedSyncTarget r, out TargetResolutionFailure f) { r = null!; f = TargetResolutionFailure.Missing; return false; }
        public CommandExecutionResult Execute(CommandExecutionContext c, ICommandPayload p, IResolvedSyncTarget r) => throw new NotSupportedException();
    }
    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
    private static void Throws<TException>(Action action, string failure) where TException : Exception
    {
        try { action(); } catch (TException) { return; }
        throw new InvalidOperationException(failure);
    }
}
