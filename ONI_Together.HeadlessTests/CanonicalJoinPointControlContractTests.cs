using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the third canonical control command -- the join point -- as a real
/// registration rather than a name, and pins every sink that must refuse one.
/// </summary>
/// <remarks>
/// A join point is the one canonical instant at which every peer round-trips a
/// save, so that the peer that simulated into tick T and the peer that loaded
/// tick T stop being distinguishable. That asymmetry is what leaves all 39
/// navigators differing in state dwell by one constant, 21.66 s: the mod's own
/// CanonicalStateDwell table is a process-local weak table stamped from
/// GameClock, and one peer stamped it while its entities entered their states
/// while the other stamped it when its world loaded.
///
/// Everything this suite pins is inert on its own -- nothing publishes a join
/// point yet. It is landed first for one reason: the registry the client uses
/// is the same frozen instance the host uses, so from the moment the third
/// registration exists a client already has it, and a frame arriving at a sink
/// that has no join-point stage must say so by name rather than by throwing a
/// C# type name at ClientCommandExecutor and terminalizing the session.
/// </remarks>
internal static class CanonicalJoinPointControlContractTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical join point control contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL canonical join point control contract: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyTheThirdKindIsDistinctAndNumbered();
        VerifyTheExecutionIdentityAdmitsExactlyThreeKinds();
        VerifyTheRegistryFreezesAllThreeControlCommands();
        VerifyTheThreeMagicsAreDistinct();
        VerifyThePayloadRoundTripsAndRefusesEveryCorruption();
        VerifyThePayloadCarriesWhatARefusalNeeds();
        VerifyGenesisRefusesAJoinPointAndTheCoordinatorArmsOne();
        VerifyTheSlotRoutesTheThirdMethodLikeTheOtherTwo();
    }

    /// <summary>
    /// 102, beside 100 and 101, and not equal to any gameplay kind.
    /// </summary>
    /// <remarks>
    /// SyncRegistryBuilder.Add rejects a duplicate CommandKind, so a value
    /// collision would be caught at process composition -- but it would be
    /// caught as "duplicate command kind" against whichever registration
    /// happened to be added first, which names the wrong command.
    /// </remarks>
    private static void VerifyTheThirdKindIsDistinctAndNumbered()
    {
        Require(CommandKind.ControlCut.Value == 100,
            "ControlCut is no longer 100");
        Require(CommandKind.ControlRestore.Value == 101,
            "ControlRestore is no longer 101");
        Require(CommandKind.ControlJoinPoint.Value == 102,
            "ControlJoinPoint is not 102");

        var seen = new HashSet<int>();
        foreach (PropertyInfo property in typeof(CommandKind)
                     .GetProperties(BindingFlags.Public | BindingFlags.Static)
                     .Where(property => property.PropertyType == typeof(CommandKind)))
        {
            var kind = (CommandKind)property.GetValue(null)!;
            Require(seen.Add(kind.Value),
                "two CommandKind values collide at " + kind.Value);
        }
    }

    /// <summary>
    /// The constructor guard that would otherwise refuse every join point
    /// before any of the rest of this could run.
    /// </summary>
    private static void VerifyTheExecutionIdentityAdmitsExactlyThreeKinds()
    {
        var generation = new CanonicalEpochGeneration(7);
        foreach (CommandKind kind in new[]
                 {
                     CommandKind.ControlCut,
                     CommandKind.ControlRestore,
                     CommandKind.ControlJoinPoint
                 })
        {
            var identity = new CanonicalControlExecutionIdentity(
                generation, 12, 34, kind);
            Require(identity.Kind == kind,
                "the control execution identity dropped " + kind);
        }

        RequireThrows(
            () => new CanonicalControlExecutionIdentity(
                generation, 12, 34, CommandKind.Build),
            "the control execution identity admits a gameplay kind");
    }

    /// <summary>
    /// The registration actually freezes, which is where a mistyped id lands.
    /// </summary>
    /// <remarks>
    /// Freeze() runs SyncCommandDescriptorValidator.ValidateAll, which enforces
    /// BindingKey == "command::" + HandlerId, and Add rejects a duplicate id,
    /// kind, binding key, binding fingerprint or contract fingerprint. This is
    /// the one assertion in the suite that would have caught every string this
    /// step could have got wrong, and it runs where the real freeze runs: in
    /// the menu, before any world exists.
    /// </remarks>
    private static void VerifyTheRegistryFreezesAllThreeControlCommands()
    {
        var builder = new SyncRegistryBuilder();
        new CanonicalControlRegistrationSource(
            new CanonicalControlExecutionSlot()).Register(builder);
        SyncRegistry registry = builder.Freeze();

        foreach ((RegistryId id, CommandKind kind, string handler) in new[]
                 {
                     (ControlCommandContracts.CutRegistrationId,
                         ControlCommandContracts.CutKind,
                         ControlCommandContracts.CutHandlerId),
                     (ControlCommandContracts.RestoreRegistrationId,
                         ControlCommandContracts.RestoreKind,
                         ControlCommandContracts.RestoreHandlerId),
                     (ControlCommandContracts.JoinPointRegistrationId,
                         ControlCommandContracts.JoinPointKind,
                         ControlCommandContracts.JoinPointHandlerId)
                 })
        {
            Require(registry.TryGet(id, out ISyncRegistration registration),
                id.Value + " is absent from the frozen control registry");
            Require(registration.Kind == kind,
                id.Value + " is registered under the wrong command kind");
            Require(registration.Scope == CommandScope.Global,
                id.Value + " is not a global-scope registration");
            Require(registration.AuthorityPolicy == AuthorityPolicy.ControlPlane,
                id.Value + " is not on the control plane, so CommitControlCommand "
                + "would refuse it");
            Require(string.Equals(registration.Descriptor.HandlerId, handler,
                    StringComparison.Ordinal),
                id.Value + " no longer carries its own handler id");
        }

        Require(ControlCommandContracts.JoinPointRegistrationId.Value
                == "control.joinpoint.execute.v1",
            "the join-point registration id drifted from its wire name");
        // Pinned as a literal, not against the descriptor: the descriptor's
        // binding key is derived from the handler id, so a renamed handler id
        // moves both sides of that comparison together and freezes clean while
        // the wire name has changed underneath every peer.
        Require(ControlCommandContracts.JoinPointHandlerId
                == "control.joinpoint.execute.v1",
            "the join-point handler id drifted from its wire name");
        Require(ControlCommandContracts.JoinPointExecutionSchemaId
                == "control.joinpoint.payload.v1/global/v1",
            "the join-point execution schema id drifted from its wire name");
    }

    /// <summary>
    /// Three payload types, three magics: a frame decoded with the wrong codec
    /// must fail on the magic rather than on a field that happens to parse.
    /// </summary>
    private static void VerifyTheThreeMagicsAreDistinct()
    {
        ImmutablePayload cut = new CanonicalCutPayloadCodec().Encode(
            new CanonicalCutPayload(SampleCut()));
        ImmutablePayload joinPoint = new CanonicalJoinPointPayloadCodec().Encode(
            new CanonicalJoinPointPayload(SampleJoinPoint()));

        // The refusal has to name the magic. A codec whose magic collided with
        // another's would still refuse most cross-decodes -- on a field width
        // further in -- so "it refused" is not evidence the magics differ.
        const string MagicRefusal = "Canonical control payload magic does not match.";
        Require(!new CanonicalJoinPointPayloadCodec().TryDecode(
                cut, out _, out string cutError),
            "the join-point codec accepted a CUT payload");
        Require(cutError == MagicRefusal,
            "the join-point codec refused a CUT payload for something other "
            + "than its magic, which is what a magic collision looks like: "
            + cutError);
        Require(!new CanonicalCutPayloadCodec().TryDecode(
                joinPoint, out _, out string joinError),
            "the CUT codec accepted a join-point payload");
        Require(joinError == MagicRefusal,
            "the CUT codec refused a join-point payload for something other "
            + "than its magic: " + joinError);

        // And the constants themselves, read from source, because the three
        // magics are internal to the production assembly.
        string codecSource = Uncommented(Production(
            "Multiplayer/Common/Control/CanonicalControlCommands.cs"));
        string[] magics = CSharpSyntaxTree.ParseText(codecSource)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Where(field => field.Declaration.Variables.Single()
                .Identifier.ValueText.EndsWith("Magic", StringComparison.Ordinal))
            .Select(field => field.Declaration.Variables.Single()
                .Initializer!.Value.ToString())
            .ToArray();
        Require(magics.Length == 3,
            "there are no longer exactly three canonical control magics");
        Require(magics.Distinct(StringComparer.Ordinal).Count() == 3,
            "two canonical control payload magics are the same literal");
    }

    /// <summary>
    /// The round trip, and the three corruptions the shared codec refuses.
    /// </summary>
    private static void VerifyThePayloadRoundTripsAndRefusesEveryCorruption()
    {
        var codec = new CanonicalJoinPointPayloadCodec();
        CanonicalJoinPointIdentity original = SampleJoinPoint();
        ImmutablePayload encoded = codec.Encode(
            new CanonicalJoinPointPayload(original));
        Require(codec.TryDecode(encoded, out CanonicalJoinPointPayload decoded,
                out string error),
            "the join-point payload does not round trip: " + error);
        Require(decoded.JoinPoint.Equals(original),
            "the decoded join point is not the encoded one");
        Require(decoded.JoinPoint.ArtifactDigest.ToHex()
                == original.ArtifactDigest.ToHex(),
            "the artifact digest did not survive the round trip");

        byte[] bytes = encoded.ToArray();
        Require(!codec.TryDecode(
                new ImmutablePayload(bytes.Take(bytes.Length - 1).ToArray()),
                out _, out _),
            "the join-point codec accepted a truncated payload");
        Require(!codec.TryDecode(
                new ImmutablePayload(bytes.Concat(new byte[] { 0 }).ToArray()),
                out _, out _),
            "the join-point codec accepted trailing bytes");
        Require(!codec.TryDecode(new ImmutablePayload([]), out _, out _),
            "the join-point codec accepted an empty payload");
    }

    /// <summary>
    /// Every field a peer needs to refuse a stale or foreign join point.
    /// </summary>
    /// <remarks>
    /// The digest is the load-bearing one. Without it "every peer loaded the
    /// same bytes" is assumed rather than checked, and a peer that loaded
    /// different bytes is the exact failure the join point exists to prevent.
    /// </remarks>
    private static void VerifyThePayloadCarriesWhatARefusalNeeds()
    {
        foreach (string field in new[]
                 {
                     "ArtifactId", "CanonicalGeneration", "JoinPointTick",
                     "JoinPointSequence", "SnapshotGeneration",
                     "ArtifactDigest", "ProtocolVersion", "GameBuildId"
                 })
            Require(typeof(CanonicalJoinPointIdentity).GetProperty(field) != null,
                "the join-point identity no longer carries " + field);

        RequireThrows(
            () => new CanonicalJoinPointIdentity(
                "artifact", new CanonicalEpochGeneration(3), 500, 900,
                new SnapshotGeneration(2), SampleDigest(),
                ProtocolCompatibility.Current + 1, "build"),
            "the join-point identity admits a foreign protocol version");
        RequireThrows(
            () => new CanonicalJoinPointIdentity(
                "artifact", new CanonicalEpochGeneration(3), 0, 900,
                new SnapshotGeneration(2), SampleDigest(),
                ProtocolCompatibility.Current, "build"),
            "the join-point identity admits a non-positive tick");
        RequireThrows(
            () => new CanonicalJoinPointIdentity(
                "artifact", new CanonicalEpochGeneration(3), 500, 900,
                default, SampleDigest(),
                ProtocolCompatibility.Current, "build"),
            "the join-point identity admits an unset snapshot generation");
        RequireThrows(
            () => new CanonicalJoinPointIdentity(
                "artifact", new CanonicalEpochGeneration(3), 500, 900,
                new SnapshotGeneration(2), null!,
                ProtocolCompatibility.Current, "build"),
            "the join-point identity admits a missing artifact digest");
    }

    /// <summary>
    /// Genesis refuses a join point by name; the cut coordinator executes one
    /// only from the stage that armed it.
    /// </summary>
    /// <remarks>
    /// A Failure maps to ClientStepResult.Freeze(HandlerRejected), which names
    /// the cause; a throw maps to Terminal(HandlerThrew), which names only C#.
    /// The genesis sink must never be relaxed: a join point re-points a running
    /// session at an artifact cut from a world that already exists, and at
    /// genesis there is no such session.
    ///
    /// The cut coordinator's half of this used to assert the same refusal,
    /// because when it was written the coordinator had no join-point stage to
    /// execute into. It has one now, and asserting the placeholder would pin
    /// the join point permanently unimplemented. What it owes instead is what
    /// ExecuteCut and ExecuteRestore already owe: succeed from exactly one
    /// stage and take the whole host down, loudly and by name, from any other.
    /// A host that mis-executes its own control command has no correct
    /// continuation -- unlike a client, which can be frozen and dropped.
    /// </remarks>
    private static void VerifyGenesisRefusesAJoinPointAndTheCoordinatorArmsOne()
    {
        string genesis = Uncommented(Production(
            "Multiplayer/Host/Genesis/FreshHostGenesisControlExecutionSink.cs"));
        Require(genesis.Contains("ExecuteJoinPoint", StringComparison.Ordinal),
            "the fresh-genesis sink does not implement ExecuteJoinPoint");
        Require(genesis.Contains(
                "\"Fresh genesis cannot execute ControlJoinPoint.\"",
                StringComparison.Ordinal),
            "the fresh-genesis sink does not refuse a join point by name");
        Require(!Body(genesis, "ExecuteJoinPoint").Contains(
                "CommandExecutionResult.Success", StringComparison.Ordinal),
            "the fresh-genesis sink can succeed at a join point");

        string cut = Uncommented(Production(
            "Multiplayer/Host/Joining/CanonicalCutCoordinator.Validation.cs"));
        string execute = Body(cut, "ExecuteJoinPoint");
        Require(execute.Contains("CanonicalCutState.JoinPointScheduled",
                StringComparison.Ordinal),
            "the cut coordinator executes a join point from any stage");
        Require(execute.Contains("Fail<CommandExecutionResult>",
                StringComparison.Ordinal),
            "the cut coordinator's join-point mismatch is not the same loud "
            + "terminal failure its CUT and RESTORE mismatches are");
        Require(execute.Contains("Transition(CanonicalCutState.JoinPointExecuting)",
                StringComparison.Ordinal),
            "executing a join point does not move the stage on, so the tick "
            + "that carries it would complete into a stage that never started");
    }

    /// <summary>
    /// The slot routes all three the same way, so a client binding added later
    /// inherits the third method rather than needing its own route.
    /// </summary>
    private static void VerifyTheSlotRoutesTheThirdMethodLikeTheOtherTwo()
    {
        string source = Uncommented(Production(
            "Multiplayer/Host/Joining/CanonicalControlRegistrationSource.cs"));
        foreach (string method in new[]
                 { "ExecuteCut", "ExecuteRestore", "ExecuteJoinPoint" })
            Require(source.Contains(
                    "return RequireBound()." + method + "(payload, context);",
                    StringComparison.Ordinal),
                "the control slot does not route " + method
                + " through its single bound-sink guard");

        Require(source.Contains("new JoinPointExecutor(_slot)",
                StringComparison.Ordinal),
            "the join point has no typed executor on the registration source");

        MethodDeclarationSyntax register = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Register");
        Require(register.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(call => call.ToString().StartsWith(
                    "builder.Add(", StringComparison.Ordinal)) == 3,
            "the control registration source no longer registers exactly three "
            + "commands");
    }

    private static CanonicalCutIdentity SampleCut()
        => new("snapshot-1", new CanonicalEpochGeneration(3), 400, 800, 12,
            ProtocolCompatibility.Current, "build-id");

    private static CanonicalJoinPointIdentity SampleJoinPoint()
        => new("artifact-1", new CanonicalEpochGeneration(3), 500, 900,
            new SnapshotGeneration(2), SampleDigest(),
            ProtocolCompatibility.Current, "build-id");

    private static ImmutableDigest SampleDigest()
        => new(Enumerable.Range(0, ImmutableDigest.Sha256Length)
            .Select(index => (byte)(index * 7 + 1)).ToArray());

    internal static string Body(string source, string methodName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Production(string relative)
        => File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(), "ONI_Together", relative));

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void RequireThrows(Action action, string message)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
