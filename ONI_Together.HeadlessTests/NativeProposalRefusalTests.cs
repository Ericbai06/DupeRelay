using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ONI_Together.Multiplayer.Common.Control;

namespace ONI_Together.HeadlessTests;

internal static class NativeProposalRefusalTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS native proposal refusal"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        const string fixture = """
            using System;
            using System.Linq;
            using System.Collections.Generic;
            using ONI_Together.Multiplayer.Common.Control;
            using ONI_Together.Multiplayer.Common.Protocol;
            using ONI_Together.Multiplayer.Common.Session;
            using ONI_Together.Multiplayer.Common.Syncing;
            using ONI_Together.Multiplayer.GameBridge.Composition;
            using ONI_Together.Multiplayer.Integration.Bootstrap;
            namespace ONI_Together.Multiplayer.Integration.Presentation {
                internal static class PlayerActionLabels {
                    internal static int Submitted;
                    internal static void RecordSubmitted(ProductionNativeProposal proposal) { Submitted++; }
                }
            }
            public static class ProposalRefusalProbe {
                sealed class Registration : IProposalRegistration {
                    public ProposalRegistryId Id { get; } = new ProposalRegistryId("refusal-probe.v1");
                    public CommandScope Scope => CommandScope.Global;
                    public AuthorityPolicy AuthorityPolicy => AuthorityPolicy.AnyReadyPeer;
                    public string ProposalContractIdentity => "probe";
                    public string CodecId => "probe";
                    public int ProposalSchemaVersion => 1;
                    public int MaximumProposalBytes => 256;
                    public ImmutableDigest ContractFingerprint => new ImmutableDigest(new byte[32]);
                    public IReadOnlyList<RegistryId> AllowedOutputRegistrations => Array.Empty<RegistryId>();
                    public string CanonicalIdentity => "probe";
                    public bool Decode(ImmutablePayload bytes, out ICommandProposal proposal, out string error) {
                        throw new Exception("sink must not execute or decode a proposal");
                    }
                }
                sealed class Port : IIntentPort {
                    public IntentSubmissionRole Role => IntentSubmissionRole.HostAuthorityLocal;
                    public Func<ClientIntent, IntentSubmissionOutcome> OnSubmit;
                    public IntentSubmissionOutcome Submit(ClientIntent intent) => OnSubmit(intent);
                }
                public static void Run() {
                    var registration = new Registration();
                    var key = "refusal-" + Guid.NewGuid();
                    var proposal = new ProductionNativeProposal(registration.Id, key, new ImmutablePayload(new byte[] { 1 }));
                    var port = new Port(); var sink = new NativeProposalIntentSink(port);
                    foreach (var disposition in new[] { IntentSubmissionDisposition.Rejected, IntentSubmissionDisposition.Unavailable }) {
                        port.OnSubmit = intent => new IntentSubmissionOutcome(intent.ProposalId, intent.CausalKey,
                            disposition, IntentSubmissionFailureCode.TransportUnavailable, "target vanished or recovery in progress");
                        var before = ProposalRefusalLedger.CaptureRecent().LastOrDefault()?.Ordinal ?? 0;
                        sink.Submit(registration, proposal);
                        var refused = ProposalRefusalLedger.CaptureRecent().Last();
                        Check(refused.Ordinal == before + 1 && refused.CausalKey == key
                            && refused.ProposalId == registration.Id.Value
                            && refused.Reason == "target vanished or recovery in progress", "local refusal lost its request or reason");
                        Check(ONI_Together.Multiplayer.Integration.Presentation.PlayerActionLabels.Submitted == 0,
                            "refused action was presented as queued");
                    }
                    var ordinal = ProposalRefusalLedger.CaptureRecent().Last().Ordinal;
                    port.OnSubmit = intent => new IntentSubmissionOutcome(intent.ProposalId, intent.CausalKey,
                        IntentSubmissionDisposition.Queued, IntentSubmissionFailureCode.None, "queued");
                    sink.Submit(registration, proposal);
                    Check(ProposalRefusalLedger.CaptureRecent().Last().Ordinal == ordinal
                        && ONI_Together.Multiplayer.Integration.Presentation.PlayerActionLabels.Submitted == 1,
                        "successful queue was refused or not recorded");
                    port.OnSubmit = intent => null;
                    ExpectFailure(() => sink.Submit(registration, proposal));
                    port.OnSubmit = intent => new IntentSubmissionOutcome(intent.ProposalId, key + "-other",
                        IntentSubmissionDisposition.Rejected, IntentSubmissionFailureCode.TransportRejected, "other request");
                    ExpectFailure(() => sink.Submit(registration, proposal));
                    Check(ProposalRefusalLedger.CaptureRecent().Last().Ordinal == ordinal,
                        "invalid route result was recorded as a legitimate refusal");
                    var original = new InvalidOperationException("post-publication fault");
                    port.OnSubmit = intent => throw original;
                    try { sink.Submit(registration, proposal); throw new Exception("execution exception swallowed"); }
                    catch (InvalidOperationException error) { Check(ReferenceEquals(error, original), "execution failure was replaced"); }
                }
                static void ExpectFailure(System.Action action) {
                    try { action(); } catch (InvalidOperationException) { return; }
                    throw new Exception("routing invariant did not fail closed");
                }
                static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
            }
            """;
        string source = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Bootstrap/NativeProposalIntentSink.cs"));
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = trusted.Append(typeof(IIntentPort).Assembly.Location)
            .Distinct().Select(file => MetadataReference.CreateFromFile(file));
        var compilation = CSharpCompilation.Create("NativeProposalRefusal_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(fixture) },
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var emitted = compilation.Emit(output);
        if (!emitted.Success)
            throw new InvalidOperationException("Native proposal refusal fixture did not compile: "
                + string.Join("; ", emitted.Diagnostics));
        Assembly.Load(output.ToArray()).GetType("ProposalRefusalProbe")!.GetMethod("Run")!.Invoke(null, null);
    }
}
