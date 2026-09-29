using System.Text.RegularExpressions;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// A player who leaves a host must be able to come back, and a player the host
/// will not admit must be told so.
/// </summary>
/// <remarks>
/// Both were reproduced on two machines: the ledger had no release path at all,
/// so the second hello from a returning peer hit "Logical peer already has an
/// active authority lease" for the rest of the host's session; and the refusal
/// reason was written to the host's own log and nowhere else, so the joiner sat
/// in ClientJoining with nothing to show and no deadline.
/// </remarks>
internal static class SessionRejoinAndRefusalContractTests
{
    internal static void VerifyAll()
    {
        SupersededLeaseIsReleasedBeforeTheRefusal();
        LedgerReleaseDropsEverythingKeyedOnThePeer();
        RefusalIsSentToTheJoinerAndOnlyTrustedFromTheHost();
        JoinCarriesAnAdmissionDeadline();
        AnAdmittedJoinerHasADeadlineForTheWorldItWasPromised();
        TheHostTickHoldForAJoinerIsBoundedAndSaysHowItEnded();
        AQuittingProcessClosesItsSessionTransport();
        SessionResetForgetsThePreviousSnapshotLineage();
        GenerationSlotsAdmitARepeatOfTheSameGeneration();
        AHostDerivesItsLifecycleRegistryFromTheWorldItLoads();
        EndingASessionDoesNotCloseTheColony();
        AClientReceiveFailureNamesItsKiller();
        ARefusedJoinFailsFastInsteadOfWaitingOutItsDeadline();
        TheLobbyPasswordIsCheckedOnTheAdmissionPath();
        AMissingPasswordFieldIsNotAnEmptyPassword();
        TheLobbyPasswordIsStatedPerSessionAndNeverPersisted();
        NoSecondLobbyPasswordMechanismSurvives();
        ARefusedAttemptLeavesTheLocalPortJoinable();
        AnAuthorityRefusalIsReportedAtItsOrigin();
        ARefusalIsReadableBySomethingOtherThanAHumanReadingTheLog();
        OneOwnerBeginsOneSteamJoin();
        RoutineTeardownDoesNotLogLikeAFailure();
        EveryTeardownEntryPointHasACaller();
    }

    /// <summary>
    /// An attempt the host refused hands the local port back, so the next
    /// attempt is not refused by the failure of the last one.
    /// </summary>
    /// <remarks>
    /// Terminated is scoped to the world, not to the process: the reset that
    /// returns it to Idle is driven by the world unload. A join refused during
    /// its handshake never loads a world, so that trigger can never fire for
    /// it, and the owner parked in a state whose row rejects host and join
    /// alike -- one mistyped lobby password cost a redundant terminate before
    /// the next attempt could even be dispatched, and the session query kept
    /// reporting the joiner's own attempted password as lobbyPasswordRequired.
    ///
    /// The fix is the missing trigger, not a wider table: a failure that did
    /// take the world still stays Terminated until that world unloads.
    ///
    /// The state machine was only half of it. The redundant terminate was also
    /// releasing the bootstrap incarnation back to the preload source, and the
    /// failure path was not -- so fixing only the state would have handed the
    /// next join a Terminal bootstrap. Both halves are pinned here.
    /// </remarks>
    private static void ARefusedAttemptLeavesTheLocalPortJoinable()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        string support = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.Support.cs");

        // Exactly the states in which a world belongs to this session. Anything
        // else failed before the game was asked to replace the world.
        // Expression bodied, so it is sliced to its statement rather than to a
        // brace block.
        string holds = Expression(owner, "private static bool HoldsTheWorld(");
        foreach (string state in new[]
                 {
                     "SessionState.HostLoading", "SessionState.HostLive",
                     "SessionState.ClientLoading", "SessionState.ClientLive",
                 })
            Require(holds, state);
        foreach (string state in new[]
                 {
                     "SessionState.Idle", "SessionState.HostArming",
                     "SessionState.ClientJoining", "SessionState.Terminated",
                 })
            RequireAbsent(holds, state);

        RequireOrdered(Method(owner, "SettleUnsuccessfulAttempt"),
            "if (_terminating || HoldsTheWorld(failedFrom)) return;",
            "ClearSessionBindings(detail);",
            "_owedRootSessionReset = true;");

        // Every failure path states which state it failed from, before the
        // teardown that overwrites it.
        foreach (string failure in new[] { "FailHost", "FailSession" })
            RequireOrdered(Method(owner, failure),
                "SessionState failedFrom = _state;",
                "TerminateFailedAttempt(ref detail);",
                "SetState(SessionState.Terminated",
                "SettleUnsuccessfulAttempt(failedFrom",
                "return Terminal(");
        RequireOrdered(
            MemberBody(owner,
                "void IClientSessionActivationObserver.OnClientTransportFault("),
            "SessionState failedFrom = _state;",
            "TerminateFailedAttempt(ref detail);",
            "SetState(SessionState.Terminated, detail);",
            "SettleUnsuccessfulAttempt(failedFrom, detail);",
            "DrainOwedRootSessionReset();");

        // Handing back means handing back everything, including the two fields
        // that outlived the attempt and misreported it.
        string clear = Method(owner, "ClearSessionBindings");
        RequireOrdered(clear,
            "_lobbyPasswordRequired = null;",
            "_admissionDeadlineStamp = 0;",
            "SetState(SessionState.Idle, detail);");

        // The root reset the redundant terminate used to perform is owed and
        // drained outside the owner's lock, which is the order TryTerminate
        // documents. Every entry point that can incur the debt pays it.
        RequireOrdered(Method(owner, "DrainOwedRootSessionReset"),
            "if (!_owedRootSessionReset) return;",
            "_owedRootSessionReset = false;",
            "_root.ResetSession();");
        foreach (string entry in new[]
                 {
                     "TryBeginHost", "TryBeginClient",
                     "PollAdmissionDeadline", "HandleClientAdmissionInstalled",
                 })
            Require(Method(owner, entry), "DrainOwedRootSessionReset();");

        // Still fail-closed where it should be: the Terminated row does not
        // learn to accept a join.
        Require(owner,
            "handlers[(int)SessionState.Terminated, (int)SessionAction.Join] = Reject(");

        // The verdict is stated rather than inferred from the state name, since
        // the state no longer distinguishes "nothing has happened" from "the
        // host said no". Every failure path records it; a new attempt and a
        // deliberate stop clear it; the query and the entry panel both read it.
        foreach (string failure in new[]
                 { "FailHost", "FailSession", "HandleTerminate" })
            Require(Method(owner, failure), "_lastAttemptFailure");
        Require(
            MemberBody(owner,
                "void IClientSessionActivationObserver.OnClientTransportFault("),
            "_lastAttemptFailure = detail;");
        foreach (string entry in new[] { "HandleHost", "HandleClient" })
            Require(Method(owner, entry), "_lastAttemptFailure = null;");
        Require(Method(owner, "Read"), "_lastAttemptFailure);");

        string queries = Source("DebugTools/DebugMenu.AgentQueries.cs");
        RequireOrdered(queries,
            "string lastFailure = status.LastFailure;",
            "|| !string.IsNullOrWhiteSpace(lastFailure)");
        Require(
            Source("Multiplayer/Integration/Presentation/SessionEntryPresenter.cs"),
            "true, true, false, status.LastFailure ?? string.Empty);");

        // The second half. Terminating the attempt leaves the preload source
        // holding the same incarnation, and PrepareBootstrap hands back what it
        // holds, so the next join would receive a Terminal bootstrap.
        string terminateFailed = Method(support, "TerminateFailedAttempt");
        RequireOrdered(terminateFailed,
            "_sessions.ReleaseClientAttempt(_bootstrap);",
            "_sessions.ClearPendingClientAttempt();");
        RequireAbsent(terminateFailed, "_bootstrap?.TerminateAttempt();");
    }

    /// <summary>
    /// The authority's refusal of a proposal reaches the machine whose player
    /// proposed it.
    /// </summary>
    /// <remarks>
    /// Reproduced with a priority the host refused as invalid: the host logged
    /// "the authority refused ...: Tool priority is invalid." and the client
    /// that submitted it logged nothing beyond the generic bridge
    /// acknowledgement, so the player who acted could not discover that their
    /// action had been rejected. A refusal is a domain outcome and belongs at
    /// the origin of the action -- which for a client's proposal is another
    /// machine.
    /// </remarks>
    private static void AnAuthorityRefusalIsReportedAtItsOrigin()
    {
        // The reason leaves the gate as a value, not only as a log line.
        string gate = Source(
            "Multiplayer/Integration/Bootstrap/WorldLoadDispatchGate.cs");
        RequireOrdered(gate,
            "public GateDispatchStatus DispatchProposal(",
            "TrustedProposalIngress proposal,",
            "out string refusal)");
        RequireOrdered(Method(gate, "DispatchProposal"),
            "refusal = DescribeRejection(outcome);",
            "return GateDispatchStatus.Rejected;");

        // The ingress that accepted the proposal from a peer answers that peer.
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        RequireOrdered(Method(root, "ReceiveNonSessionWire"),
            "WorldLoadDispatchGate.DispatchProposal(",
            "ingress, out string refusal);",
            "if (proposal == GateDispatchStatus.Rejected)",
            "ReportProposalRefusedToItsSubmitter(");
        RequireOrdered(Method(root, "ReportProposalRefusedToItsSubmitter"),
            "_sessionControl.TryReportProposalRefusal(",
            "new AuthorityProposalRefusal(",
            "ingress.Intent.ProposalId.Value,",
            "ingress.Intent.CausalKey,");

        // Same session-control family, same schema, so composition cannot get a
        // second schema for one message set.
        string contracts = Source(
            "Multiplayer/Common/Session/SessionControlContracts.cs");
        Require(contracts, "ProposalRefusal = 6");
        string ingress = Source(
            "Multiplayer/Integration/Transport/SessionControlIngress.cs");
        RequireOrdered(ingress,
            "internal AuthorityProposalRefusalCodec ProposalRefusal { get; }",
            "ProposalRefusal = new AuthorityProposalRefusalCodec(",
            "Hello.SchemaVersion, Hello.MaximumMessageBytes);");

        // Only the host refuses, so a peer cannot manufacture refusals for
        // another peer's actions.
        RequireOrdered(Method(ingress, "HandleProposalRefusal"),
            "if (!source.SenderIsHost)",
            "return SessionControlIngressStatus.Rejected;",
            "ProductionLog.LogWarning(",
            "\"[proposal] the authority refused this machine's \"",
            "return SessionControlIngressStatus.Applied;");
        RequireOrdered(Method(ingress, "TryReportProposalRefusal"),
            "_bindings.TryResolveHostPeer(",
            "_hostTransport.TrySendRefusal(",
            "_proposalRefusalCodec.Encode(refusal));");

        // And the host's own submitter hears the same reason locally.
        string intents = Source(
            "Multiplayer/Integration/Bootstrap/RoleAwareIntentPort.cs");
        RequireOrdered(intents,
            "private static IntentSubmissionOutcome CreateHostOutcome(",
            "string refusal)");
        RequireOrdered(Method(intents, "CreateHostOutcome"),
            "\"Host-local canonical proposal was not queued: \" + status + \".\"",
            "? string.Empty",
            ": \" \" + refusal));");
    }

    /// <summary>
    /// The refusal that reached the origin machine is readable by the thing
    /// that submitted the proposal, not only by a human reading Player.log.
    /// </summary>
    /// <remarks>
    /// The second half of the same defect. Carrying the reason home fixed the
    /// player's machine being uninformed; it did not fix the *submitter* being
    /// uninformed. An invalid priority submitted from a client was refused by
    /// the authority immediately and definitively, and the agent-control CLI
    /// reported <c>verification_timeout</c> -- "no answer arrived" about a
    /// question that had been answered and whose answer was sitting in this
    /// process's own log.
    ///
    /// Per the rwmt model a refused Intent has a verdict; only its execution is
    /// absent. A waiter that can only observe executions cannot tell a verdict
    /// of no from silence, so the verdict is published where it can be read as
    /// one, keyed by the submitter's own causal key -- the proposal id names
    /// the frozen registration and is shared by every submission of that
    /// action, so it cannot tell two of them apart.
    /// </remarks>
    private static void ARefusalIsReadableBySomethingOtherThanAHumanReadingTheLog()
    {
        // Receiving the refusal records it; the log line is not the only sink.
        string ingress = Source(
            "Multiplayer/Integration/Transport/SessionControlIngress.cs");
        RequireOrdered(Method(ingress, "HandleProposalRefusal"),
            "ProductionLog.LogWarning(",
            "ProposalRefusalLedger.Record(refusal);",
            "return SessionControlIngressStatus.Applied;");

        // The store keeps the correlation key and the authority's own words,
        // and stays bounded: it is process-scoped state holding session-scoped
        // facts, which is this repository's recurring defect.
        string ledger = Source(
            "Multiplayer/Common/Session/ProposalRefusalLedger.cs");
        RequireOrdered(ledger,
            "public static class ProposalRefusalLedger",
            "private const int Capacity = 64;",
            "public static void Record(AuthorityProposalRefusal refusal)",
            "public static IReadOnlyList<ProposalRefusalRecord> CaptureRecent()");
        RequireOrdered(Type(ledger, "ProposalRefusalRecord"),
            "public long Ordinal { get; }",
            "public string ProposalId { get; }",
            "public string CausalKey { get; }",
            "public string Reason { get; }");

        // And a reader outside the process can ask for it.
        string queries = Source("DebugTools/DebugMenu.AgentQueries.cs");
        RequireOrdered(queries,
            "\"state_hash_seals\", \"proposal_refusals\",",
            "\"proposal_refusals\" => ProposalRefusals(request),");
        RequireOrdered(Method(queries, "ProposalRefusals"),
            "ProposalRefusalLedger.CaptureRecent()",
            "[\"ordinal\"] = record.Ordinal,",
            "[\"proposalId\"] = record.ProposalId,",
            "[\"causalKey\"] = record.CausalKey,",
            "[\"reason\"] = record.Reason,");

        // The queued receipt hands back the key the answer will arrive under,
        // so no reader has to rebuild the bridge's private string format.
        string control = Source("DebugTools/DebugMenu.AgentControl.cs");
        RequireOrdered(Method(control, "SubmitCatalogAction"),
            "string causalKey = \"agent-control.\" + descriptor.Name + \":\" + request.Id;",
            "[\"causalKey\"] = causalKey,",
            "[\"state\"] = \"queued\",");
    }

    /// <summary>
    /// A Steam lobby entry begins exactly one client activation.
    /// </summary>
    /// <remarks>
    /// Two producers raced on every Steam join: the attempt's own continuation
    /// and the process-wide handler that exists for invites accepted outside
    /// the mod's UI. The second one always lost, so every Steam join logged
    /// "Steam join activation code=Rejected detail=join is not accepted in this
    /// state" immediately before the join that worked -- a guaranteed rejection
    /// followed by a recovery, reproduced 2 of 2.
    /// </remarks>
    private static void OneOwnerBeginsOneSteamJoin()
    {
        string lobby = Source("Networking/Transport/Steamworks/SteamLobby.cs");
        RequireOrdered(Method(lobby, "OnLobbyEntered"),
            "System.Action<CSteamID> success = attempt.OnJoined;",
            "success?.Invoke(CurrentLobby);",
            "if (success == null) _lobbyReadyHandler?.Invoke(hostId);");
        // The two events beside it had no subscriber anywhere in the tree, so
        // they were a third and fourth apparent producer that produced nothing.
        RequireAbsent(lobby, "OnLobbyReadyForSession");
        RequireAbsent(lobby, "OnLobbyMembersRefreshed");
    }

    /// <summary>
    /// Ending a session looks like ending a session, in the log as well.
    /// </summary>
    /// <remarks>
    /// Two lines cost real investigation time during a two-machine acceptance
    /// run. A full managed stack trace at WARNING on every terminate is
    /// visually indistinguishable from an unhandled exception; and a warning
    /// whose own detail clause says the condition was fine ("did not return to
    /// Idle: No world-load operation is active", 4 of 4 host terminates) trains
    /// everyone to ignore the line that would report a fence that really was
    /// stuck.
    /// </remarks>
    private static void RoutineTeardownDoesNotLogLikeAFailure()
    {
        string slot = Source(
            "Multiplayer/Integration/Bootstrap/GenerationSimulationLoopBindingSlot.cs");
        string detach = Method(slot, "ClearExact");
        RequireOrdered(detach,
            "Diagnostics.ProductionLog.Log(",
            "\"[loop-slot] detaching generation=\"",
            "Diagnostics.ProductionLog.Debug(",
            "Environment.StackTrace);");
        RequireAbsent(detach, "LogWarning");

        string fence = Source("Multiplayer/Host/Joining/HostWorldReloadFence.cs");
        RequireOrdered(Method(fence, "ResetAfterTeardown"),
            "bool alreadyIdle =",
            "_lifecycle.State.Phase == WorldLoadLifecyclePhase.Idle;",
            "return result.Succeeded || alreadyIdle");
    }

    /// <summary>
    /// The password comparison happens inside admission, next to the frozen
    /// configuration check, and the refusal it throws carries its own reason.
    /// </summary>
    /// <remarks>
    /// This is the whole difference between access control and a padlock icon.
    /// The gate has to sit on the path every joiner takes to be admitted -- not
    /// in a dialog, not in Steam lobby metadata, not in a transport -- because
    /// anything else is a check a joiner can decline to perform. Pinned by
    /// order: the password is compared before <c>Admit</c> mints any material,
    /// and it is the ports' policy that is consulted, which is the only object
    /// carrying this session's password.
    /// </remarks>
    private static void TheLobbyPasswordIsCheckedOnTheAdmissionPath()
    {
        string service = Source(
            "Multiplayer/Host/Joining/SessionAdmissionService.cs");
        RequireOrdered(Method(service, "Admit"),
            "ValidateHello(hello);",
            "_ports.Issuer.TryIssueInitial(");
        // Pinned by structure, not by wording: every frozen-configuration
        // check runs, the manifest comparison is the last of them, and only
        // then is the password consulted. The refusal text names which of the
        // five identities diverged, so pinning a fixed sentence here would
        // pin away the only thing that made a real two-machine refusal
        // diagnosable.
        RequireOrdered(Method(service, "ValidateHello"),
            "hello.ProtocolVersion != _configuration.ProtocolVersion",
            "hello.GameBuildId, _configuration.GameBuildId",
            "hello.ProposalRegistryFingerprint.Equals(",
            "hello.ExecutionRegistryFingerprint.Equals(",
            "!hello.FrozenManifest.Bytes.Equals(_ports.FrozenManifest.Bytes)",
            "if (!_ports.LobbyAccess.Accepts(hello.LobbyPassword))",
            "throw Reject(LobbyAccessPolicy.RefusalReason);");

        // The policy is per canonical generation and required, so a generation
        // cannot be assembled without one -- an unstated password fails the
        // assembly rather than opening a lobby that believes it is protected.
        string contracts = Source(
            "Multiplayer/Host/Joining/SessionAdmissionContracts.cs");
        RequireOrdered(Type(contracts, "SessionAdmissionPorts"),
            "public LobbyAccessPolicy LobbyAccess { get; }",
            "LobbySessionPassword lobbyPassword)",
            "?? throw new ArgumentNullException(nameof(lobbyPassword)))",
            ".CreatePolicy(FrozenManifest.Digest);");

        // And it comes off the bootstrap, which belongs to one session. Reading
        // it from the frozen policy the other inputs come from would hand every
        // session the previous one's password.
        string factory = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationCommandPlaneFactory.cs");
        RequireOrdered(factory,
            "private SessionAdmissionPorts CreateAdmissions(",
            "new SessionAdmissionPorts(",
            "bootstrap.LobbyPassword);");

        // Both entry points state it, before either can admit or be admitted.
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        RequireOrdered(Method(owner, "HandleHost"),
            "_bootstrap = _sessions.PrepareAuthenticatedBootstrap();",
            "_bootstrap.ArmLobbyPassword(request.LobbyPassword);",
            "_bootstrap.TryActivateHost(");
        RequireOrdered(Method(owner, "HandleClient"),
            "_bootstrap = _sessions.PrepareClientBootstrap();",
            "_bootstrap.ArmLobbyPassword(request.LobbyPassword);",
            "_sessions.CreateClientHello(request.LobbyPassword)");
    }

    /// <summary>
    /// A hello that carries no password proof does not decode, so it can never
    /// arrive at admission as an empty password or as a skipped comparison.
    /// </summary>
    /// <remarks>
    /// This is the shape the defect takes when it happens: the field is made
    /// optional for compatibility, the host reads null, and null becomes "no
    /// password required here" -- a lobby that shows a lock and admits anyone
    /// who omits one field. A fixed-width mandatory digest removes the state
    /// that mistake needs. The empty password is still perfectly legal; it just
    /// has a proof like every other password does.
    /// </remarks>
    private static void AMissingPasswordFieldIsNotAnEmptyPassword()
    {
        string contracts = Source(
            "Multiplayer/Common/Session/SessionControlContracts.cs");
        RequireOrdered(Type(contracts, "ClientHello"),
            "public LobbyPasswordProof LobbyPassword { get; }",
            "LobbyPasswordProof lobbyPassword)",
            "LobbyPassword = lobbyPassword",
            "?? throw new ArgumentNullException(nameof(lobbyPassword));");
        // The wire schema moved, so a peer that predates the field is refused at
        // decode rather than reaching the host with nothing to compare. It
        // moved again at 5 when the session-control family gained the
        // authority's proposal refusal: a peer that predates that message is
        // now refused at its hello rather than meeting an undecodable
        // discriminant mid-session and killing the ingress over a diagnostic.
        Require(contracts, "public const int CurrentSchemaVersion = 5;");

        string codecs = Source("Multiplayer/Common/Session/SessionControlCodecs.cs");
        Require(Method(codecs, "WriteHello"),
            "writer.Write(hello.LobbyPassword.Digest.ToArray());");
        // ReadDigest reads a fixed 32 bytes and throws when they are not there.
        Require(Method(codecs, "ReadHello"),
            "LobbyPasswordProof.FromDigest(ReadDigest(reader))");

        // Nothing in the decision may branch on emptiness: the empty password is
        // compared, not exempted. A null proof is a refusal, never an exemption.
        string password = Source("Multiplayer/Common/Session/LobbyPassword.cs");
        RequireOrdered(password,
            "public bool Accepts(LobbyPasswordProof offered)",
            "=> offered != null && Expected.Equals(offered);");
        // The proof itself is derived without a branch, so the empty password
        // produces one exactly like any other password's.
        RequireAbsent(Method(password, "Create"), "IsNullOrEmpty");
        RequireAbsent(Method(password, "Create"), "Array.Empty");
    }

    /// <summary>
    /// A lobby password is a session input, so it is stated on the request that
    /// starts the session and nothing writes it to disk.
    /// </summary>
    /// <remarks>
    /// The saved <c>PasswordHash</c>/<c>RequirePassword</c> settings are what a
    /// persisted password looks like, and they are why the Steam lobby used to
    /// advertise the previous launch's configuration rather than the session
    /// being opened. Both activation requests now carry the value, with no
    /// overload that omits it, and the Steam metadata is written from the
    /// caller's statement.
    /// </remarks>
    private static void TheLobbyPasswordIsStatedPerSessionAndNeverPersisted()
    {
        string activation = Source(
            "Multiplayer/Integration/Runtime/SessionActivationContracts.cs");
        foreach (string request in new[]
                 { "HostActivationRequest", "ClientActivationRequest" })
        {
            string type = Type(activation, request);
            Require(type, "public LobbySessionPassword LobbyPassword { get; }");
            // That a null password is refused, not how the refusal is spelled.
            // The host request checks it with a statement rather than `??`
            // because it has to read the value again afterwards, to refuse a
            // password on a lobby Steam itself gates.
            Require(type, "ArgumentNullException(nameof(lobbyPassword))");
        }

        string password = Source("Multiplayer/Common/Session/LobbyPassword.cs");
        RequireAbsent(password, "Configuration");
        RequireAbsent(password, "JsonProperty");
        RequireAbsent(password, "[Option");

        string lobby = Source("Networking/Transport/Steamworks/SteamLobby.cs");
        Require(Method(lobby, "WriteHostLobbyMetadata"),
            "\"has_password\", _activeRequiresPassword ? \"1\" : \"0\"");
        Require(Method(lobby, "CreateLobby"),
            "_pendingRequiresPassword = requiresPassword;");
    }

    /// <summary>
    /// There is one password gate. The Steam-side proof machinery that used to
    /// sit beside it is gone.
    /// </summary>
    /// <remarks>
    /// It had no callers, which is exactly what made it dangerous: a second
    /// mechanism for the same decision, reading a different source, that the
    /// next person to look would reasonably wire up and believe they were done
    /// -- while the path every joiner actually takes stayed open. Steam lobby
    /// metadata may say whether a password is wanted; it may not decide.
    /// </remarks>
    private static void NoSecondLobbyPasswordMechanismSurvives()
    {
        string root = FindRepositoryRoot();
        Require(!File.Exists(Path.Combine(
                root, "ONI_Together/Misc/PasswordHelper.cs")),
            "the retired PasswordHelper is back in the tree");
        foreach (string forbidden in new[]
                 {
                     "PasswordHelper",
                     "CreateCurrentLobbyAccessProof",
                     "ValidateCurrentLobbyAccess",
                     "HasConfiguredPassword",
                     "auth_challenge",
                     "password_hash",
                 })
        {
            RequireAbsent(
                Source("Networking/Transport/Steamworks/SteamLobby.cs"), forbidden);
            RequireAbsent(
                Source("Networking/Transport/Steamworks/SteamLobby.Metadata.cs"),
                forbidden);
        }
        // Entering a Steam lobby is not being admitted, so the join no longer
        // takes a password it cannot check.
        RequireAbsent(
            Method(Source("Networking/Transport/Steamworks/SteamLobby.cs"),
                "TryJoinLobby"),
            "string password");
    }

    /// <summary>
    /// A refused joiner is told why within a frame, not after thirty seconds of
    /// nothing.
    /// </summary>
    /// <remarks>
    /// The refusal arrives on a healthy carrier and the pump reports Pumped, so
    /// before this nothing on the client looked at it: the handshake went
    /// terminal in silence and the join sat in ClientJoining until the admission
    /// deadline expired with a timeout that named no cause. A wrong password
    /// answered by a half-minute of silence is indistinguishable from a host
    /// that is not running.
    /// </remarks>
    private static void ARefusedJoinFailsFastInsteadOfWaitingOutItsDeadline()
    {
        // And the joiner can try again. Terminated is reached by failed joins
        // that never loaded a world, so the world-unload reset that returns a
        // host to Idle never runs for them; with terminate refused as well, one
        // wrong password left the client rejecting host, join and terminate for
        // the rest of the process. Terminate is idempotent and is the way out.
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        Require(owner,
            "handlers[(int)SessionState.Terminated, (int)SessionAction.Terminate] = Accept(");
        // Which only works because terminate ends by handing the owner back.
        Require(Method(owner, "HandleTerminate"), "ClearSessionBindings(detail);");
        Require(Method(owner, "ClearSessionBindings"), "SetState(SessionState.Idle, detail);");
        // And by handing the bootstrap back to the source that caches it. Ending
        // the incarnation without releasing it left the next join holding a
        // Terminal bootstrap: "Bootstrap transport setup is closed after
        // generation activation" on every retry for the rest of the process.
        Require(Method(owner, "HandleTerminate"),
            "_sessions.ReleaseClientAttempt(_bootstrap);");
        RequireAbsent(Method(owner, "HandleTerminate"), "_bootstrap.TerminateAttempt();");
        string bridge2 = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        RequireOrdered(Method(bridge2, "ReleaseClientAttempt"),
            "_pendingClientBootstrap = null;",
            "_clientHandshakeFault = null;",
            "_clientPreloads.ReleaseAttempt(bootstrap);");

        string driver = Source(
            "Multiplayer/Integration/Transport/ClientHandshakeDriver.cs");
        Require(driver, "public string RefusalReason");
        RequireOrdered(Method(driver, "TerminateRefused"),
            "_refusalReason =",
            "_projections.Terminate();",
            "_state = ClientHandshakeState.Terminal;");

        string bridge = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        // Gated on the reason, not on the terminal state: only a host that
        // answered leaves one, so every other terminal keeps its old behaviour.
        //
        // And it returns rather than throwing. This pump runs from
        // SteamManager.Update, whose patch carries no finalizer, so a throw here
        // leaves the mod uncontained -- and a refusal is an answer the host
        // gave, already fully handled, not a fault to escalate.
        RequireOrdered(Method(bridge, "TryLatchHostRefusal"),
            "string refusal = bootstrap.ClientHandshake.RefusalReason;",
            "if (refusal == null) return false;",
            "ProductionLog.LogError(",
            "TransportFaultCause.HostRefusedAdmission,",
            "new InvalidOperationException(refusal)",
            "return true;");
        // Checked before the pump as well as after it. The host drops a refused
        // joiner, so a refusal that landed on an earlier frame would otherwise
        // be overtaken by the carrier close and reported as a disconnect.
        string pump = Method(bridge, "PumpClientHandshake");
        RequireOrdered(pump,
            "if (TryLatchHostRefusal(bootstrap)) return;",
            "TransportPumpOutcome outcome = bootstrap.TryPump();",
            "if (TryLatchHostRefusal(bootstrap)) return;");

        Require(
            Source("Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs"),
            "HostRefusedAdmission = 8");
    }

    /// <summary>
    /// A teardown method nobody calls is this repository's recurring defect: the
    /// reset exists, reads correctly in review, and never runs, so the second
    /// session in a process inherits the first one's state.
    /// </summary>
    /// <remarks>
    /// Every gate in the session-lifecycle family failed this exact way -- a
    /// <c>Reset</c>/<c>Clear*</c> written next to the slot it owns and then
    /// never wired to teardown. The specific ones are pinned by name above;
    /// this catches the next one, which by definition has no name yet.
    ///
    /// The rule is deliberately weak -- at least one mention beyond the
    /// declaration itself -- because that is what can be checked without a call
    /// graph, and it is exactly the signal the reviewed-but-unwired case emits.
    /// A method reachable only through an interface still passes (the interface
    /// declaration is a second mention), so this under-reports rather than
    /// inventing failures. It found 39 such methods and no orphan at the time
    /// it was written, so a red here is new work, not a pre-existing backlog.
    /// </remarks>
    private static void EveryTeardownEntryPointHasACaller()
    {
        string root = FindRepositoryRoot();
        string[] sources = new[] { "ONI_Together", "Shared" }
            .Select(area => Path.Combine(root, area))
            .Where(Directory.Exists)
            .SelectMany(area => Directory.EnumerateFiles(
                area, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                       StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                       StringComparison.Ordinal))
            .ToArray();
        Require(sources.Length > 0, "no production sources were found to scan");
        string corpus = string.Join("\n", sources.Select(File.ReadAllText));

        var mentions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match token in Regex.Matches(corpus, @"[A-Za-z_][A-Za-z0-9_]*"))
            mentions[token.Value] = mentions.GetValueOrDefault(token.Value) + 1;

        var declaration = new Regex(
            @"\b(?:public|internal|private|protected)\s+"
            + @"(?:static\s+|virtual\s+|override\s+|sealed\s+|async\s+)*"
            + @"[A-Za-z_][A-Za-z0-9_<>,\.\[\]\?]*\s+"
            + @"((?:Reset|Clear|Terminate|Release|Dispose|Invalidate)"
            + @"[A-Za-z0-9_]*)\s*\(");
        var orphans = new SortedSet<string>(StringComparer.Ordinal);
        int declared = 0;
        foreach (Match match in declaration.Matches(corpus))
        {
            declared++;
            string name = match.Groups[1].Value;
            if (mentions.GetValueOrDefault(name) <= 1) orphans.Add(name);
        }
        Require(declared > 0,
            "the teardown scan matched no teardown declarations at all,"
            + " so it is no longer checking anything");
        Require(orphans.Count == 0,
            "teardown entry points have no caller and can never run: "
            + string.Join(", ", orphans));
    }

    /// <summary>
    /// A live session died at t990 and the only log line was "NativePumpThrew
    /// (no exception)": the plane squashed its ClientStepResult to a bool, the
    /// root mapped the bool to Terminal without a word, and the transport
    /// blamed its own pump. Every layer on that path must now speak.
    /// </summary>
    private static void AClientReceiveFailureNamesItsKiller()
    {
        string plane = Source("Multiplayer/Client/ClientCommandPlane.cs");
        RequireOrdered(plane,
            "private bool Terminate(ClientStepResult terminal)",
            "_terminal = terminal;",
            "ProductionLog.LogError(",
            "\"[client-plane] receive went terminal: \" + terminal.FailureCode",
            "return false;");
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        RequireOrdered(root,
            "\"[root-ingress] an authority envelope could not be\"",
            "PersistentIngressStatus.Terminal;",
            "\"[root-ingress] authority frame \" + envelope.FrameOrdinal",
            "WorldLoadDispatchGate.FailClosed();",
            "return PersistentIngressStatus.Terminal;");
        // A defaultable cause is what made the mislabel possible: a caller that
        // omitted it silently reported someone else's failure as a pump throw.
        // Both transports must take the cause as a required first parameter, so
        // the compiler refuses the omission that a reviewer would miss.
        foreach (string transport in new[]
                 {
                     "Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs",
                     "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.cs",
                 })
        {
            string source = Source(transport);
            RequireOrdered(source,
                "private void ReportTerminal(",
                "TransportFaultCause cause,",
                "NativeTransportFaultDetails details = null,",
                "Exception exception = null)");
            RequireAbsent(source,
                "TransportFaultCause cause = TransportFaultCause");
        }
        Require(
            Source("Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs"),
            "ReportTerminal(TransportFaultCause.NativeIngressTerminal);");
        // Losing the carrier is not a pump throw. Both legs report it under the
        // cause that names it; the Steam leg used to default to the pump.
        foreach (string transport in new[]
                 {
                     "Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs",
                     "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.cs",
                 })
        {
            Require(Source(transport),
                "TransportFaultCause.NativeCarrierClosed");
        }
    }

    internal static int RunCli()
    {
        try
        {
            VerifyAll();
            Console.WriteLine("PASS session rejoin and refusal contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL session rejoin and refusal contract: " + error.Message);
            return 1;
        }
    }

    private static void SupersededLeaseIsReleasedBeforeTheRefusal()
    {
        string source = Source(
            "Multiplayer/Host/Joining/SessionAdmissionService.cs");
        string admit = Method(source, "Admit");
        // The release has to run before the collision check, or the check keeps
        // refusing the peer it was just told is gone.
        RequireOrdered(admit,
            "ValidateMaterial(material, binding, authority);",
            "ReleaseSupersededLease(material.Peer, binding);",
            "if (_leases.ContainsPeer(material.Peer))",
            "throw Reject(\"Logical peer already has an active authority lease.\");");

        string release = Method(source, "ReleaseSupersededLease");
        // Strictly greater, never equal: the carrier registry only replaces a
        // peer's carrier with a higher generation, so equal or lower means the
        // standing lease's connection is still the live one.
        RequireOrdered(release,
            "if (!_leases.ContainsPeer(peer)) return;",
            "HostPeerAuthorityLease standing = _leases.Read(peer);",
            "binding.ConnectionGeneration.Value",
            "<= standing.Binding.ConnectionGeneration.Value",
            "return;",
            "_leases.ReleasePeer(peer)");
        RequireAbsent(release, ">= standing.Binding.ConnectionGeneration");
    }

    private static void LedgerReleaseDropsEverythingKeyedOnThePeer()
    {
        string ledger = Source(
            "Multiplayer/Host/Joining/HostPeerAuthorityLeaseLedger.cs");
        RequireOrdered(Method(ledger, "ReleasePeer"),
            "if (peer == null || !_leases.Remove(peer)) return false;",
            "_accepted.Remove(peer);",
            "return true;");
    }

    private static void RefusalIsSentToTheJoinerAndOnlyTrustedFromTheHost()
    {
        string ingress = Source(
            "Multiplayer/Integration/Transport/SessionControlIngress.cs");
        RequireOrdered(Method(ingress, "PublishAdmission"),
            "result.Disposition == SessionAdmissionDisposition.Rejected",
            "ProductionLog.LogWarning(",
            "SendRefusal(peer, result.Detail);",
            "return SessionControlIngressStatus.Rejected;");
        // A peer must not be able to end another client's session by forging
        // the host's answer.
        // The reason is kept, not just logged: the pump reads it back and turns
        // it into a fault, which is what makes a refusal arrive as an answer
        // instead of as an admission deadline expiring in silence.
        RequireOrdered(Method(ingress, "HandleRefusal"),
            "if (!source.SenderIsHost)",
            "return SessionControlIngressStatus.Rejected;",
            "ProductionLog.LogError(",
            "_client.TerminateRefused(refusal.Reason);",
            "return SessionControlIngressStatus.Applied;");
        // Applied, never Terminal: Terminal is the answer for a peer that broke
        // the protocol, and it fails the world-load gate closed and makes the
        // transport report NativeIngressTerminal. That cause latched first, and
        // a joiner whose password was wrong was told its carrier had died.
        RequireAbsent(Method(ingress, "HandleRefusal"),
            "return SessionControlIngressStatus.Terminal;");
        Require(ingress, "_refusalCodec.TryDecode(");

        string contracts = Source(
            "Multiplayer/Common/Session/SessionControlContracts.cs");
        Require(contracts, "Refusal = 4");
        Require(contracts, "class ClientAdmissionRefusal : ISessionControlMessage");

        string ports = Source(
            "Multiplayer/Integration/Transport/NetworkTransportPorts.cs");
        Require(ports, "public bool TrySendRefusal(");
    }

    private static void JoinCarriesAnAdmissionDeadline()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        RequireOrdered(Method(owner, "HandleClient"),
            "SetState(SessionState.ClientJoining,",
            "ArmAdmissionDeadline();");
        string poll = Method(owner, "PollAdmissionDeadline");
        RequireOrdered(poll,
            "if (_state != SessionState.ClientJoining",
            "_admissionDeadlineStamp = 0;",
            "FailSession(detail);");
        // FailSession runs ungated, as it does for every other caller.
        RequireOrdered(poll, "}", "ProductionLog.LogWarning(", "FailSession(detail);");

        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        Require(Method(root, "PumpSessionTransportFromUpdate"),
            "PollJoinAdmissionDeadline();");
    }

    /// <summary>
    /// Every stretch of ClientJoining is on a clock, including the one after
    /// the host has said yes.
    /// </summary>
    /// <remarks>
    /// Two machines produced the failure this pins. A Steam joiner was admitted,
    /// installed the admission -- which cleared the deadline outright, because
    /// only the admission leg had one -- and then waited for a world snapshot
    /// that never came. The host holds every tick for an admitted peer that is
    /// not live, so the host's world sat at zero ticks per second for over four
    /// minutes and neither process was ever going to notice. The rule this
    /// keeps is not "add a timeout": it is that no reachable state inside
    /// ClientJoining may be entered with the stamp cleared and nothing armed.
    /// </remarks>
    private static void AnAdmittedJoinerHasADeadlineForTheWorldItWasPromised()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        string installed = Method(owner, "HandleClientAdmissionInstalled");
        // The exact line that made the wait unbounded. It must not come back,
        // in this method or under any other name that disarms the clock while
        // the owner is still ClientJoining.
        RequireAbsent(installed, "_admissionDeadlineStamp = 0;");
        RequireOrdered(installed,
            "if (_state != SessionState.ClientJoining)",
            "ArmClientMaterialDeadline();");

        // One clock on two legs, not two clocks: both arms stamp the same
        // field and the same poll reads it.
        string arm = Method(owner, "ArmClientMaterialDeadline");
        RequireOrdered(arm,
            "ClientMaterialLeg",
            "_joinDeadlineBudget = ClientMaterialDeadline;",
            "_admissionDeadlineStamp = System.Diagnostics.Stopwatch.GetTimestamp();");
        // The guard that makes it a deadline at all: the caller re-enters every
        // frame the material is pending, so an unguarded re-stamp would push
        // the expiry out forever and read exactly like having no deadline.
        Require(arm, "return;");
        RequireOrdered(arm, "if (string.Equals(", "return;", "_joinDeadlineLeg = ClientMaterialLeg;");

        // The poll must measure against the armed leg's budget, not against the
        // admission budget it started life with.
        string poll = Method(owner, "PollAdmissionDeadline");
        Require(poll, "_joinDeadlineBudget.TotalSeconds");
        RequireAbsent(poll, "AdmissionDeadline.TotalSeconds");
        // And it must say which leg ran out, or the player is told the host
        // never admitted a join the host did admit.
        Require(poll, "its world snapshot did not");

        Require(owner, "TimeSpan ClientMaterialDeadline =");
    }

    /// <summary>
    /// A process on its way out hands its sockets back.
    /// </summary>
    /// <remarks>
    /// Quitting mid-session used to leave LiteNetLib's NetManager running: the
    /// peer never saw a disconnect and waited out its full DisconnectTimeout --
    /// thirty seconds of a host reserving egress for a machine that had exited
    /// -- where a deliberate leave costs it nothing. The manager's receive
    /// thread was also still live through Mono's teardown, which is where one
    /// exit in ten turned into a SIGBUS.
    ///
    /// The chain is pinned end to end because every link of it is a link
    /// nothing else calls; one of them dropping is the whole hook gone, and a
    /// quit is not a path anyone re-tests by hand.
    /// </remarks>
    private static void AQuittingProcessClosesItsSessionTransport()
    {
        string trace = Source("Diagnostics/ProcessExitTrace.cs");
        Require(Method(trace, "Install"), "Application.quitting += ReportQuitting;");
        Require(Method(trace, "ReportQuitting"),
            "StopSessionTransportForProcessExit();");

        string bootstrap = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");
        Require(Method(bootstrap, "StopSessionTransportForProcessExit"),
            "root?.StopSessionTransportForProcessExit();");

        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        Require(root,
            "internal void StopSessionTransportForProcessExit()");
        Require(root, "_sessionLifecycle.StopTransportForProcessExit();");

        string bridge = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string stop = Method(bridge, "StopTransportForProcessExit");
        RequireOrdered(stop,
            "_activeRuntime?.Control.TransportLifecycle",
            "_pendingClientBootstrap?.TransportLifecycle",
            "transport.TryStop()");
        // Only the sockets: a quitting process must not also start the world
        // unload and root reset a deliberate leave runs.
        RequireAbsent(stop, "TerminateSession");
        RequireAbsent(stop, "ResetSession");
    }

    /// <summary>
    /// The host's tick hold for a joiner is bounded, ends by dropping that
    /// joiner, and reports what actually ended it.
    /// </summary>
    /// <remarks>
    /// Both halves were observed. The budget used to expire into a warning and
    /// a resume with the lease still at Loading, so the peer was never dropped
    /// and every later tick re-entered the expired branch; and the resume line
    /// announced "every admitted peer is live" even when what ended the hold
    /// was the joiner giving up and leaving -- which is how it ended, twice, in
    /// the run this was written from.
    /// </remarks>
    private static void TheHostTickHoldForAJoinerIsBoundedAndSaysHowItEnded()
    {
        string coordinator = Source("Multiplayer/Host/HostAuthorityCoordinator.cs");
        Require(coordinator,
            "TimeSpan JoiningPeerTickHoldBudget");
        // Comment-stripped, because these pins are about code that runs. A
        // mutation check found the difference: commenting the release out left
        // every substring the test looked for intact and the suite green.
        string hold = Uncommented(Method(coordinator, "HoldForJoiningPeerLocked"));
        // Entering the hold and running it out are one method, so the bound
        // cannot be removed without removing the hold.
        RequireOrdered(hold,
            "_joiningHold = System.Diagnostics.Stopwatch.StartNew();",
            "if (_joiningHold.Elapsed <= JoiningPeerTickHoldBudget)",
            "return true;",
            "ProductionLog.LogWarning(",
            "_leases.ReleasePeer(peer);",
            "return false;");
        // A hold that only resumed left the lease behind; dropping it is what
        // makes the next tick free.
        Require(hold, "_peerProgress.Forget(peer);");
        // The resume line is derived, never asserted.
        Require(hold, "DescribeHoldOutcomeLocked()");
        RequireAbsent(hold,
            "\"[join-hold] every admitted peer is live; host ticks resume.\"");

        string outcome = Uncommented(Method(coordinator, "DescribeHoldOutcomeLocked"));
        RequireOrdered(outcome,
            "_leases.ContainsPeer(peer)",
            "every admitted peer is live",
            "the joining peer left before it went live");

        // The hold is still what the tick gate consults.
        Require(Uncommented(coordinator), "|| HoldForJoiningPeerLocked()");

        string ledger = Source(
            "Multiplayer/Host/Joining/HostPeerAuthorityLeaseLedger.cs");
        Require(ledger, "IReadOnlyList<LogicalPeerId> JoiningPeers");
        Require(ledger, "internal bool HasJoiningPeer => JoiningPeers.Count > 0;");
    }

    private static void SessionResetForgetsThePreviousSnapshotLineage()
    {
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        RequireOrdered(Method(root, "ResetSessionCore"),
            "_sessionArtifacts.TryInvalidate(",
            "_sessionArtifacts.ResetTransferLineage();",
            "_roles.Reset();");

        string lifecycle = Source(
            "Multiplayer/Integration/Runtime/SealedArtifactLifecycle.cs");
        RequireOrdered(Method(lifecycle, "ResetTransferLineage"),
            "if (_state == SealedArtifactLifecycleState.Published) return;",
            "_lastSnapshotGeneration = default;");
    }

    /// <summary>
    /// A canonical generation numbers a *host session's* epochs, not the
    /// process's. No session-binding slot may keep a high-water mark of one
    /// across sessions.
    /// </summary>
    /// <remarks>
    /// Three slots did. A launch that hosted generations 1, 2 and 3 and then
    /// joined somebody else's fresh host -- whose generation is 1 -- was refused
    /// by its own machine, unrecoverably: nothing but a restart could lower a
    /// mark that only ever rose. Relaxing the comparison from &lt;= to &lt; had
    /// already been tried and only moved the wall one generation out. The mark
    /// itself is the defect, because it reads a per-session counter as if one
    /// counter spanned every session the process ever took part in.
    ///
    /// What is genuinely exclusive -- one bound generation at a time -- is
    /// enforced by the occupancy check each slot already has, and that one is
    /// released when the session ends.
    /// </remarks>
    private static void GenerationSlotsAdmitARepeatOfTheSameGeneration()
    {
        foreach ((string file, string method) in new[]
                 {
                     ("Multiplayer/Integration/Runtime/ProductionGenerationStateSlot.cs",
                         "Bind"),
                     ("Multiplayer/Integration/Runtime/ProductionWorldLoadCompletionRouter.cs",
                         "BindClient"),
                     ("Multiplayer/Integration/Runtime/ProductionProcessTransportBindingSlot.cs",
                         "Bind"),
                 })
        {
            string source = Source(file);
            RequireAbsent(Method(source, method), "_lastGeneration");
            RequireAbsent(source, "_lastGeneration");
            RequireAbsent(source, "monotonic");
        }
        // The deterministic-state slot is process-lived; the state in it is not.
        // Teardown has to give it back, or the slot keeps naming a session that
        // has already ended and the next one can only supersede it.
        string coordinator = Source(
            "Multiplayer/Integration/Runtime/GenerationAssemblyCoordinator.cs");
        Require(Method(coordinator, "TerminateSession"),
            "_simulations.ReleaseDeterministicState(generation)");
        Require(Method(coordinator, "RollBackUnpublished"),
            "_simulations.ReleaseDeterministicState(rollback.Generation)");
    }

    /// <summary>
    /// A host's entity lifecycle registry describes the world it just loaded,
    /// and nothing else. Inheriting the previous session's entries across a
    /// re-host left entries Bound that no object in the new world backed, and
    /// the first joiner -- the only party that checks -- could never reproduce
    /// entity.lifecycle/v1 and went terminal.
    /// </summary>
    private static void AHostDerivesItsLifecycleRegistryFromTheWorldItLoads()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        RequireOrdered(owner,
            "_lifecycleOrigin.ResetBeforeHostWorldLoad();",
            "_restoreIdentities.CarryEveryIdentityThroughNativeLoad();",
            "_worldLoads.Load(");
        // And the capture that becomes the loaded save has to happen before the
        // release, or the host would save a world it has already forgotten.
        RequireOrdered(owner,
            "_hostArtifact = _snapshotArtifacts.Capture(",
            "_lifecycleOrigin.ResetBeforeHostWorldLoad();");
        string origin = Source(
            "Multiplayer/Integration/Runtime/ProductionHostLifecycleRegistryOrigin.cs");
        Require(origin, "_lifecycles.Reset(new EntityIdAllocatorSnapshot(");
    }

    /// <summary>
    /// "A world is loaded" is a fact about the process, not about a session.
    /// Session teardown cleared it, so after any session ended, hosting the
    /// colony still on screen answered "host requires a loaded world" for the
    /// rest of the launch.
    /// </summary>
    private static void EndingASessionDoesNotCloseTheColony()
    {
        string gate = Source(
            "Multiplayer/Integration/Bootstrap/WorldLoadDispatchGate.cs");
        RequireAbsent(Method(gate, "ResetSession"), "_worldAvailable = false");
        Require(Method(gate, "MarkWorldUnavailable"), "_worldAvailable = false");
        // Only the world going away clears it, and every world spawn sets it --
        // including the ones a session asked for, which is every world a host
        // after the first one in a process ever sees.
        string lifecyclePatches = Source(
            "Multiplayer/GameBridge/Native/NativeLifecyclePatchAdapter.cs");
        Require(lifecyclePatches,
            "MultiplayerRuntimeBootstrap.ResetSessionAfterWorldUnload();");
        string worldLifecycle = Source(
            "Multiplayer/GameBridge/Native/NativeWorldLifecycleAdapter.cs");
        Require(Method(worldLifecycle, "GameOnSpawnPostfix"),
            "MultiplayerRuntimeBootstrap.MarkWorldLoaded();");
        string bootstrap = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");
        RequireOrdered(Method(bootstrap, "ResetSessionAfterWorldUnload"),
            "root.WorldLoadDispatchGate.MarkWorldUnavailable();",
            "root.ResetSession();");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("production source is missing: " + path);
        return File.ReadAllText(path);
    }

    /// <summary>The declared body of one type, by name.</summary>
    private static string Type(string source, string typeName)
    {
        int marker = source.IndexOf(
            "class " + typeName, StringComparison.Ordinal);
        Require(marker >= 0, "type declaration is missing: " + typeName);
        return Body(source, marker, typeName);
    }

    private static string Method(string source, string methodName)
    {
        // Anchored on the declaration line, not the first mention: a method that
        // is also called from the file this test reads would otherwise capture
        // the caller's body instead of its own.
        int marker = DeclarationIndex(source, methodName);
        Require(marker >= 0, "method declaration is missing: " + methodName);
        return Body(source, marker, methodName);
    }

    /// <summary>
    /// The text of one expression-bodied member, from its declaration to the
    /// semicolon that ends it.
    /// </summary>
    private static string Expression(string source, string declaration)
    {
        int marker = source.IndexOf(declaration, StringComparison.Ordinal);
        Require(marker >= 0, "declaration is missing: " + declaration);
        int end = source.IndexOf(';', marker);
        Require(end > marker, "expression body is unterminated: " + declaration);
        return source.Substring(marker, end - marker);
    }

    /// <summary>
    /// The brace body of one member found by its literal declaration text, for
    /// declarations no access modifier introduces -- an explicit interface
    /// implementation, for instance.
    /// </summary>
    private static string MemberBody(string source, string declaration)
    {
        int marker = source.IndexOf(declaration, StringComparison.Ordinal);
        Require(marker >= 0, "declaration is missing: " + declaration);
        return Body(source, marker, declaration);
    }

    private static string Body(string source, int marker, string name)
    {
        int openBrace = source.IndexOf('{', marker);
        Require(openBrace >= 0, "body is missing: " + name);
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            else if (source[index] == '}' && --depth == 0)
                return source.Substring(openBrace + 1, index - openBrace - 1);
        }
        throw Failure("body is unterminated: " + name);
    }

    private static int DeclarationIndex(string source, string methodName)
    {
        string needle = methodName + "(";
        for (int index = source.IndexOf(needle, StringComparison.Ordinal);
             index >= 0;
             index = source.IndexOf(needle, index + 1, StringComparison.Ordinal))
        {
            int lineStart = source.LastIndexOf('\n', index) + 1;
            string prefix = source.Substring(lineStart, index - lineStart).Trim();
            if (prefix.StartsWith("private ", StringComparison.Ordinal)
                || prefix.StartsWith("internal ", StringComparison.Ordinal)
                || prefix.StartsWith("public ", StringComparison.Ordinal))
                return index;
        }
        return -1;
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
                if (File.Exists(Path.Combine(
                        current.FullName, "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw Failure("repository root was not found");
    }

    /// <summary>
    /// The same source with its comments blanked out.
    /// </summary>
    /// <remarks>
    /// A substring pin cannot tell a statement from a statement that has been
    /// commented out, and a mutation check proved it: commenting the peer
    /// release out of the join-hold expiry left the suite entirely green. Pins
    /// that are about behaviour read this instead of the raw text.
    ///
    /// This used to truncate each line at its first <c>"//"</c>, on the
    /// argument that it needed to stop a comment hiding a statement rather
    /// than be a C# lexer. That form threw away a whole line's code after a
    /// trailing comment, saw nothing of a <c>/* */</c> block, and would have
    /// cut a string literal containing <c>"//"</c> in half. It now forwards to
    /// <see cref="SourceCommentBlanking"/>, which is a real lexer and blanks
    /// only what Roslyn calls a comment.
    /// </remarks>
    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(string source, string token)
        => Require(
            source.Contains(token, StringComparison.Ordinal),
            "contract is missing: " + token);

    private static void RequireAbsent(string source, string token)
        => Require(
            !source.Contains(token, StringComparison.Ordinal),
            "contract forbids: " + token);

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            Require(current >= 0, "contract is missing or out of order: " + token);
            previous = current;
        }
    }

    private static InvalidOperationException Failure(string detail) => new(detail);

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw Failure(detail);
    }
}
