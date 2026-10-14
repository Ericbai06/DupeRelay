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
        ProposalScopeIsNotRequiredToEqualExecutionScope();
        ARefusedPlacementIsARejectionAndNotASessionDeath();
        ATerminalConversionKeepsTheExceptionItWraps();
        APlannedIdentityNamesThePrefabTheBuildActuallyRaises();
        BothPeersEndACreationWithTheSameAllocatorFrontier();
        TheHostRefusesToOutrunItsSlowestPeer();
        APeerThatLeavesStopsHoldingTheSession();
    }

    /// <summary>
    /// A peer that left went on pacing the session it had left. Its lease
    /// stayed at Live and its pace report stayed in the ledger, ageing one tick
    /// per host tick, until the extrapolation crossed the drowning threshold
    /// and stopped the world -- for a machine that had disconnected seven
    /// minutes earlier. On the LAN transport a returning player is a different
    /// logical peer (LiteNetLib hands out a fresh peer id, and the sender id is
    /// that plus one), so the rejoin never overwrote the old entry and the
    /// admission-time supersede could not collide with it either.
    /// </summary>
    private static void APeerThatLeavesStopsHoldingTheSession()
    {
        // One announcement point, reached by every transport, and raised
        // outside the registry lock -- retiring a peer takes the authority
        // gate, whose own publish path resolves carriers back through here.
        string directory = Source(
            "Multiplayer/Integration/Runtime/TransportDirectories.cs");
        RequireOrdered(directory,
            "public bool TryRemoveCarrier(TrustedTransportIdentity identity)",
            "if (identity.SenderIsHost)",
            "removedClientHost = RemoveClientHostCarrier(identity);",
            "removedHostPeer = RemoveHostPeerCarrier(identity);",
            "departures = _departures;",
            "if (removedClientHost) PhysicalGridCorrectionRuntime.Active?.CarrierRetired(this, identity);",
            "// Outside the registry lock.",
            "if (removedHostPeer && departures != null)",
            "departures.PeerDeparted(new LogicalPeerId(");

        // The host end actually drops both records.
        string coordinator = Source(
            "Multiplayer/Host/HostAuthorityCoordinator.cs");
        RequireOrdered(coordinator,
            "internal void RetirePeer(LogicalPeerId peer)",
            "released = _leases.ReleasePeer(peer);",
            "_peerProgress.Forget(peer);");
        // And a finished session paces nothing.
        Require(coordinator, "_peerProgress.Clear();");

        // Bound where both halves are built, or none of the above runs.
        Require(
            Source("Multiplayer/Integration/Transport/AuthenticatedControlBootstrap.cs"),
            "Connections.BindPeerDepartures(HostAdmissions);");

        // Every transport reaches that one announcement point. This is the
        // property that makes the hook transport-agnostic: LAN peer ids are
        // per-connection and Steam's are stable SteamIDs, and neither end has
        // to know which it is.
        foreach (string transport in new[]
                 {
                     "Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs",
                     "Multiplayer/Integration/Transport/Native/Lan/LoopbackNativeTransportLifecycle.cs",
                     "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.Carriers.cs",
                 })
        {
            Require(Source(transport), "TryRemoveCarrier(");
        }
    }

    /// <summary>
    /// The host used to run at whatever speed its own game asked for. Pressing
    /// fast-forward put it at three times the pace of a slower peer, which fell
    /// behind by tens of ticks a second until its pending ledger overflowed and
    /// terminated it -- about sixteen seconds. Ported from RimWorld
    /// Multiplayer, which stops its authoritative clock outright while a player
    /// is drowning and stretches the tick period toward the slowest frame time.
    /// </summary>
    private static void TheHostRefusesToOutrunItsSlowestPeer()
    {
        // A peer may only report on itself: claiming someone else is drowning
        // would stop the world for everyone.
        string ingress = Source(
            "Multiplayer/Integration/Transport/SessionControlIngress.cs");
        RequireOrdered(ingress,
            "private SessionControlIngressStatus HandleProgress(",
            "progress.Peer.Value,",
            "source.AuthenticatedSenderId.ToString(",
            "return SessionControlIngressStatus.Rejected;",
            "_hostAdmissions.RecordPeerProgress(progress);");

        // The gate itself, and the two thresholds it turns on.
        string ledger = Source(
            "Multiplayer/Host/Simulation/HostPeerProgressLedger.cs");
        Require(ledger, "public const long DrowningTicks = 90;");
        Require(ledger, "public const long KeepingUpTicks = 40;");
        // A host with no peers at all must run exactly as it did before.
        Require(ledger,
            "=> !HasReports || (AnyKeepingUp && !AnyDrowning);");
        // Silence must never disarm the hold. A report has no expiry: it is
        // extrapolated, so a peer that stops reporting grows more overdue, the
        // way RimWorld Multiplayer's ExtrapolatedTicksBehind does. Pinning the
        // absence is the point -- an age check anywhere in this loop is the
        // defect, not an optimisation. Measured 2026-08-30: with one, a client
        // froze at tick 35160 while the host ran to 40673 and neither end
        // reported anything wrong.
        Require(ledger,
            "long behind = report.TicksBehind");
        Require(ledger,
            "+ Math.Max(0, hostTick - report.ReceivedAtTick);");
        Reject(ledger, "ReportStalenessMilliseconds");
        Reject(ledger, "ReportStalenessTicks");
        // What ends the hold instead: a wall-clock silence budget that retires
        // the peer and says so. Wall clock because the hold it ends stops host
        // ticks, and a timeout must never be measured in the units its own
        // expiry stops producing.
        Require(ledger, "internal const long PeerSilenceRemovalMilliseconds = 30000;");
        Require(ledger, "_clock.ElapsedMilliseconds");
        Require(ledger,
            "if (nowMs - report.ReceivedAtRealtimeMs");
        Require(ledger, "> PeerSilenceRemovalMilliseconds)");
        // Naming a peer unresponsive is not the same act as removing it: the
        // advisory pacer reads this too, and it swallows exceptions.
        Reject(ledger, "_reports.Remove(entry.Key)");

        string coordinator = Source(
            "Multiplayer/Host/HostAuthorityCoordinator.cs");
        RequireOrdered(coordinator,
            "|| HoldForJoiningPeerLocked()",
            "|| HoldForDrowningPeerLocked();");
        Require(coordinator, "\"[peer-pace] holding host ticks: \"");
        // The hold is unbounded, so the host resuming alone has to be a stated
        // decision rather than a gate that quietly reopened.
        RequireOrdered(coordinator,
            "if (pacing.AnyUnresponsive)",
            "RetireUnresponsivePeersLocked(pacing);",
            "pacing = _peerProgress.ReadPacing(_scheduler.CurrentTick);");
        RequireOrdered(coordinator,
            "private void RetireUnresponsivePeersLocked(",
            "has reported nothing for ",
            "retiring it and resuming without it.",
            "RetirePeer(peer);");

        // Graduated slowdown, floored at the slowest peer's frame time and
        // capped so one bad machine cannot freeze the session outright.
        string pacer = Source("Multiplayer/Host/Simulation/TickAuthority.cs");
        RequireOrdered(pacer,
            "intervalMs = PaceForSlowestPeer(intervalMs);",
            "private double PaceForSlowestPeer(double intervalMs)",
            "pacing == null || !pacing.HasReports",
            "pacing.SlowestFrameMicroseconds / 1000.0",
            "pacing.WorstTicksBehind / (double)TicksBehindPerDoubling, 2.0",
            "intervalMs * MaximumPeerSlowdownFactor");
        // Pacing is advisory: it must never be why a tick fails.
        Require(pacer, "catch (Exception)");

        // And the client actually reports, off the frame pump.
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        RequireOrdered(root,
            "_planes.ClientStatus.ArmNextPendingTick();",
            "_sessionControl.PumpClientProgress(",
            "_planes.ClientStatus.ReadPendingTickCount(),",
            "RuntimeTelemetry.ReadAverageFrameMicroseconds());");
    }

    /// <summary>
    /// The entity id frontier is hashed simulation state, but it only advanced
    /// through Reserve/Commit and only the host plans. A client that executed a
    /// build created an entity the host had numbered while its own allocator
    /// stood still, and its snapshot invariant went terminal with "allocator
    /// state must advance beyond every lifecycle entity id". Admission is the
    /// one door every entity enters by, so the frontier moves there.
    /// </summary>
    private static void BothPeersEndACreationWithTheSameAllocatorFrontier()
    {
        string allocator = Source(
            "Multiplayer/GameBridge/Entity/EntityIdAllocator.cs");
        RequireOrdered(allocator,
            "internal void ObserveAssigned(long netId)",
            "if (_nextNetId <= netId)",
            "_nextNetId = netId + 1;");

        string registry = Source(
            "Multiplayer/GameBridge/Entity/LifecycleRegistry.cs");
        RequireOrdered(registry,
            "_entries.Add(identity.NetId, NewEntry(identity));",
            "_allocator.ObserveAssigned(identity.NetId);",
            "LifecycleEventKind.Admitted, identity));");
    }

    /// <summary>
    /// A BuildingDef is three prefabs and a build order raises none of the one
    /// it is named after: TryPlace and TryReplaceTile instantiate
    /// BuildingUnderConstruction, only Build instantiates BuildingComplete
    /// (verified against the game's IL). Recording definition.PrefabID as the
    /// planned identity made the binding find 'TileUnderConstruction' where it
    /// expected 'Tile' and throw after the object existed -- terminal, so every
    /// queued build killed the session. One rule, read by both sides.
    /// </summary>
    private static void APlannedIdentityNamesThePrefabTheBuildActuallyRaises()
    {
        string rule = Source(
            "Multiplayer/GameBridge/Native/Build/NativeBuildPrefab.cs");
        RequireOrdered(rule,
            "BuildMaterializationKind.Completed => definition.BuildingComplete,",
            "BuildMaterializationKind.Queued",
            "=> definition.BuildingUnderConstruction,",
            "BuildMaterializationKind.Replacement",
            "=> definition.BuildingUnderConstruction,");

        string planning = Source(
            "Multiplayer/GameBridge/Native/Build/NativeBuildPlanningReadAdapter.cs");
        Require(planning, "NativeBuildPrefab.HashFor(definition, Kind)");
        RequireAbsent(planning, "definition.PrefabID.GetHashCode()");

        string executor = Source(
            "Multiplayer/GameBridge/Native/Build/NativeBuildingNativeAdapter.cs");
        Require(executor,
            "NativeBuildPrefab.HashFor(\n                definition, commit.Kind)");
        RequireAbsent(executor, "definition.PrefabID.GetHashCode() != commit.PrefabHash");

        // The binding's two facts must fail separately and print their values;
        // one combined sentence cost a full deploy cycle to tell apart.
        string handles = Source(
            "Multiplayer/GameBridge/Native/NativeTargetHandlePort.cs");
        RequireOrdered(handles,
            "if (gameObject.PrefabID().GetHashCode() != observed.PrefabHash)",
            "\"Native object prefab does not match the expected binding: \"",
            "if (gameObject.GetMyWorldId() != observed.WorldId)",
            "\"Native object world does not match the expected binding: \"");
    }

    /// <summary>
    /// Every host terminal conversion used to copy only exception.Message, so
    /// the exception that actually failed -- its type, stack and inner chain --
    /// was gone before anything logged it. A failed build printed "Native
    /// entity materialization failed after an observable side effect" and
    /// nothing about which check refused. The wrapper now takes the cause, and
    /// the patch boundary prints the whole chain.
    /// </summary>
    private static void ATerminalConversionKeepsTheExceptionItWraps()
    {
        string failure = Source("Multiplayer/Host/HostAuthorityFailure.cs");
        RequireOrdered(failure,
            "public HostAuthorityTerminalException(",
            "HostAuthorityFailureCode code,",
            "string message,",
            "Exception innerException)",
            ": base(message, innerException)");

        // Anywhere a caught exception becomes a terminal, the cause travels.
        foreach (string file in new[]
                 {
                     "Multiplayer/Host/HostAuthorityTickLifecycle.cs",
                     "Multiplayer/Host/HostAuthorityCoordinator.cs",
                     "Multiplayer/Host/HostAuthorityCommandCommit.cs",
                     "Multiplayer/Host/HostAuthorityActivation.cs",
                     "Multiplayer/Host/Transport/AuthorityEgressTransaction.cs",
                     "Multiplayer/Host/Joining/HostPeerAuthorityLeaseContracts.cs",
                 })
        {
            string source = Source(file);
            RequireAbsent(source, "exception.Message);");
        }

        string boundary = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.FailureBoundary.cs");
        RequireOrdered(boundary,
            "+ DescribeChain(failure));",
            "\" failure detail: \"",
            "+ failure);",
            "current = current.InnerException)",
            "\" <- \"");
    }

    /// <summary>
    /// A build the game will not place must be refused while it is still a
    /// proposal. Two things made it a session death instead: the planner never
    /// asked the game whether the cell was buildable, and planning ran outside
    /// the admission guard, so the refusal it eventually threw escaped to the
    /// Harmony patch boundary and terminated the session. In multiplayer this
    /// is routine -- a cell checked in one player's UI is executed ticks later.
    /// </summary>
    private static void ARefusedPlacementIsARejectionAndNotASessionDeath()
    {
        string admission = Source(
            "Multiplayer/Host/Admission/CommandAdmissionService.cs");
        string prepare = Method(
            Type(admission, "CommandAdmissionService"), "TryPrepare");
        // TryPlan must sit inside the try that turns a throw into a rejection.
        RequireOrdered(prepare,
            "try",
            "_planners.TryPlan(",
            "TryEncodePlan(",
            "catch (Exception exception)",
            "rejection = new CommandRejection(");

        string planning = Source(
            "Multiplayer/GameBridge/Native/Build/NativeBuildPlanningReadAdapter.cs");
        // The planner must ask the executor's exact predicate. TryPlace calls
        // IsValidPlaceLocation with replace_tile false; asking
        // IsValidBuildLocation with replace_tile true approved placements the
        // executor then refused, and a refusal there is terminal.
        RequireOrdered(planning,
            "definition.IsValidPlaceLocation(",
            "nativeOrientation, ReplaceTile,",
            "out string invalidReason, RestrictToActiveWorld)",
            "throw new InvalidOperationException(");
        RequireAbsent(planning, "definition.IsValidBuildLocation(");

        // An authoritative build must never depend on which asteroid the local
        // camera is looking at: restrictToActiveWorld compares the cell's world
        // against ClusterManager.activeWorldId, so a true here makes two peers
        // disagree about the same command. Both sides read one constant.
        string executor = Source(
            "Multiplayer/GameBridge/Native/Build/NativeBuildingNativeAdapter.cs");
        Require(executor, "internal const bool RestrictToActiveWorld = false;");
        Require(executor, "RestrictToActiveWorld,\n                    commit.ObjectLayer)");
        RequireAbsent(executor, "commit.ReplacementAllowed,");
        Require(planning,
            "NativeBuildingNativeAdapter.RestrictToActiveWorld;");
    }

    /// <summary>
    /// A proposal's scope is what the player selected; an execution
    /// registration's scope is what one command targets. Requiring them equal
    /// refused every build in the game, because the registry deliberately pairs
    /// the CellRange build proposal with the Building build commit. Both halves
    /// are pinned: the rule must stay gone, and the pairing must stay declared,
    /// so nobody "fixes" this by changing the registration instead.
    /// </summary>
    private static void ProposalScopeIsNotRequiredToEqualExecutionScope()
    {
        string ports = Source(
            "Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.cs");
        string type = Type(ports, "ProductionAuthorityRuntimePorts");
        RequireAbsent(type,
            "proposalRegistration.Scope != executionRegistration.Scope");
        // The target still has to match the execution it is routed to.
        string describe = Method(type, "DescribePlannedCommandMismatch");
        Require(describe,
            "command.Target.Scope != executionRegistration.Scope");
        Require(describe,
            "proposalRegistration.AuthorityPolicy");
        // Every branch names itself: a refused build used to say only that
        // "authority contracts differ" and never which one.
        foreach (string reason in new[]
                 {
                     "the planned command has no execution registration",
                     "the proposal planned no command",
                     "proposal admission input is incomplete or unauthenticated",
                     "does not match execution scope",
                     "does not match execution policy",
                 })
            Require(describe, reason);

        string registry = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs");
        RequireOrdered(registry,
            "Add<BuildProposal>(builder, NativeToolRegistrationIds.BuildProposal,",
            "CommandScope.CellRange,",
            "new[] { NativeToolRegistrationIds.BuildCommit });");
        string executions = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeToolExecutionCatalog.cs");
        RequireOrdered(executions,
            "NativeToolRegistrationIds.BuildCommit,",
            "CommandScope.Building,");
    }

    private static void RequireAbsent(string source, string forbidden)
    {
        if (source.Contains(forbidden, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Authority delivery receipt contract forbids: " + forbidden);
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
        RequireCount(publish, "AuthenticatedCarrierResolver", 0);
        RequireOrdered(publish,
            "AuthenticatedHostPeerPublicationResult result =",
            "_publisher.TryPublishHostPeer(",
            "request.Peer",
            "request.Binding",
            "reservation.Input.Connection",
            "out AuthenticatedTransportConnection observed",
            "if (result == AuthenticatedHostPeerPublicationResult.BindingStale)",
            "AuthorityDeliveryStatus.BindingStale",
            "if (result == AuthenticatedHostPeerPublicationResult.SendRejected)",
            "AuthorityDeliveryStatus.SendRejected",
            "if (result != AuthenticatedHostPeerPublicationResult.Published)",
            "_committed.Remove(key)",
            "AuthorityDeliveryStatus.Published");
    }

    private static void BindingStaleRetainsObservedGenerationWhenAvailable()
    {
        string publish = ReservationMethod("PublishCommittedLocked");

        RequireCount(publish, "AuthorityDeliveryStatus.BindingStale", 1);
        RequireOrdered(publish,
            "out AuthenticatedTransportConnection observed",
            "ConnectionGeneration? observedGeneration = ObservedGenerationOf(observed)",
            "if (result == AuthenticatedHostPeerPublicationResult.BindingStale)",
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

    private static void Reject(string source, string forbidden)
    {
        if (source.Contains(forbidden, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Forbidden authority delivery receipt fragment: " + forbidden);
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
