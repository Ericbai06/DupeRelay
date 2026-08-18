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
        SessionResetForgetsThePreviousSnapshotLineage();
        GenerationSlotsAdmitARepeatOfTheSameGeneration();
        AHostDerivesItsLifecycleRegistryFromTheWorldItLoads();
        EndingASessionDoesNotCloseTheColony();
        AClientReceiveFailureNamesItsKiller();
        EveryTeardownEntryPointHasACaller();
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
        RequireOrdered(Method(ingress, "HandleRefusal"),
            "if (!source.SenderIsHost)",
            "return SessionControlIngressStatus.Rejected;",
            "ProductionLog.LogError(",
            "_client.Terminate();",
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
        // Cleared the moment admission lands: the snapshot transfer and world
        // load that follow are long and must not be on this clock.
        Require(Method(owner, "HandleClientAdmissionInstalled"),
            "_admissionDeadlineStamp = 0;");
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

    private static string Method(string source, string methodName)
    {
        // Anchored on the declaration line, not the first mention: a method that
        // is also called from the file this test reads would otherwise capture
        // the caller's body instead of its own.
        int marker = DeclarationIndex(source, methodName);
        Require(marker >= 0, "method declaration is missing: " + methodName);
        int openBrace = source.IndexOf('{', marker);
        Require(openBrace >= 0, "method body is missing: " + methodName);
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            else if (source[index] == '}' && --depth == 0)
                return source.Substring(openBrace + 1, index - openBrace - 1);
        }
        throw Failure("method body is unterminated: " + methodName);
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
