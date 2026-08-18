using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class WorldEntityExecutionLifecycleContractTests
{
    internal static void WorldEntityExecutionLifecycleIsFailClosed()
    {
        NativeCreationIsExactAndTerminalAfterObservableFailure();
        WorldCreationUsesPlannedIdentityAndMaterializer();
        RestoreRebindUsesExactIdentityBeforeResolution();
        RestoreCompletionGatesTailAndReceipt();
        AppliedReceiptFollowsNativeExecutionAndCompletion();
    }

    private static void NativeCreationIsExactAndTerminalAfterObservableFailure()
    {
        string source = Source("Multiplayer/GameBridge/Entity/EntityCreationMaterialization.cs");
        string execute = Method(Type(source, "EntityCreationMaterialization"), "Execute");
        RequireOrdered(execute, "if (identity == null)§if (expectedBinding == null || !expectedBinding.Matches(identity))§if (materializeNative == null)§bool admitted = _lifecycles.AdmitCreation(identity);§var observation = new NativeMaterializationObservation();§ExpectedBindingDescriptor observed = materializeNative(observation);§nativeReturned = true;§if (!observation.SideEffectObserved)§observed = observed§if (!expectedBinding.Equals(observed))§_lifecycles.Bind(identity, observed);§return observed;");
        RequireOrdered(execute, "if (observation.SideEffectObserved || nativeReturned)§_lifecycles.PoisonAfterNativeSideEffect(identity);§throw new NativeMaterializationTerminalException(");
        RequireOrdered(execute, "if (admitted)§_lifecycles.RollbackUnboundAdmission(identity);");

        source = Source("Multiplayer/GameBridge/Entity/NativeMaterializers.cs");
        RequireOrdered(Method(Type(source, "GenericPrefabMaterializer"), "Materialize"), "_mutationGate.Require(§return _creation.Execute(§descriptor.Identity§observation => _nativeAdapter.Instantiate(§descriptor, observation));");
        RequireOrdered(Method(Type(source, "ElementResourceMaterializer"), "Materialize"), "_mutationGate.Require(§return _creation.Execute(§descriptor.Identity§observation => _nativeAdapter.Spawn(§descriptor, observation));");

        source = Source("Multiplayer/GameBridge/Native/NativeMaterializationAdapters.cs");
        RequireOrdered(Method(Type(source, "NativeGenericPrefabNativeAdapter"), "Instantiate"), "GameObject result = Util.KInstantiate(§if (result == null || result.IsNullOrDestroyed())§observation.MarkObservableSideEffect();§return _nativeTargets.Bind(descriptor.Identity, result);");
        RequireOrdered(Method(Type(source, "NativeElementResourceNativeAdapter"), "Spawn"), "GameObject result = substance.SpawnResource(§if (result == null || result.IsNullOrDestroyed())§observation.MarkObservableSideEffect();§return _nativeTargets.Bind(descriptor.Identity, result);");
    }

    private static void WorldCreationUsesPlannedIdentityAndMaterializer()
    {
        string source = Source("Multiplayer/GameBridge/World/WorldExecutionCatalog.cs");
        string register = Method(Type(source, "WorldExecutionCatalog"), "Register");
        string planning = Source("Multiplayer/GameBridge/World/WorldPlanning.cs");
        RequireAbsent(Type(planning, "WorldContractIds"), "NativeSpawnCommit");
        RequireAbsent(source, "NativeSpawnResolver");
        RequireAbsent(source, "NativeSpawnExecutor");
        RequireOrdered(register, "WorldContractIds.IncubationTransitionCommit, 2108, CommandScope.Building§new WorldCommandCodec<IncubationTransitionCommit>()§AuthorityPolicy.HostOnly§new IncubationResolver(_nativeEventTargets)§new IncubationExecutor(_incubation)");

        source = Source("Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs");
        string lifecycle = Method(Type(source, "EntityLifecycleExecutionCatalog"), "Register");
        RequireOrdered(lifecycle, "new SyncRegistration<EntityLifecycleCommand, EntityLifecycleTarget>(§EntityLifecycleContractIds.Command,§CommandKind.EntityLifecycle,§CommandScope.Entity");

        source = Source("Multiplayer/GameBridge/World/HostNativeObservation.cs");
        RequireOrdered(Method(Type(source, "HostNativeObservationPort"), "PrepareSpawn"), "command.Identity.Descriptor.Family != EntityFamily.ElementResource§return new PreparedCommand(§EntityLifecycleContractIds.Command,§command.Identity.ToTarget(),§command);");
    }

    private static void RestoreRebindUsesExactIdentityBeforeResolution()
    {
        string source = Source("Multiplayer/GameBridge/Entity/LifecycleRegistry.cs");
        string registry = Type(source, "LifecycleRegistry");
        RequireOrdered(Method(registry, "RestoreSnapshot"), "State = item.State == LifecycleState.Bound§? LifecycleState.Allocated§RequiresNativeRestoreBinding = item.State == LifecycleState.Bound");
        // The reset empties the event ledger, so the restored entries have to
        // be replayed into it or the first re-bind is a Bound with no Admitted
        // before it -- which the ledger refuses, from inside a spawn callback,
        // once per re-bound entity.
        RequireOrdered(Method(registry, "RestoreSnapshot"), "LifecycleEventKind.Reset, null));§foreach (LifecycleSnapshotEntry item in snapshot.Entries)§ReplayRestoredLifecycle(item);");
        RequireOrdered(Method(registry, "ReplayRestoredLifecycle"), "LifecycleEventKind.Admitted, item.Identity));§item.State == LifecycleState.Allocated§|| item.State == LifecycleState.Bound)§return;§LifecycleEventKind.Bound, item.Identity));§LifecycleEventKind.Retired, item.Identity));§item.State == LifecycleState.Retired)§return;§LifecycleEventKind.Tombstoned, item.Identity));");
        RequireOrdered(Method(registry, "Bind"), "RequireExactBinding(entry, observedBinding);§if (entry.State != LifecycleState.Allocated)§if (entry.RequiresNativeRestoreBinding)§throw new InvalidOperationException(§entry.State = LifecycleState.Bound");
        RequireOrdered(Method(registry, "BindAfterNativeRestore"), "RequireExactBinding(entry, observedBinding);§if (entry.State != LifecycleState.Allocated§|| !entry.RequiresNativeRestoreBinding)§entry.RequiresNativeRestoreBinding = false;§entry.State = LifecycleState.Bound");
        RequireOrdered(Method(registry, "Lookup", "SyncTargetId"), "entry.Identity.Revision != target.LifecycleRevision§entry.Identity.Descriptor.WorldId != target.WorldId§entry.Identity.Descriptor.PrefabHash != target.PrefabHash§if (entry.State == LifecycleState.Tombstoned)§return entry.State == LifecycleState.Bound");

        source = Source("Multiplayer/GameBridge/Native/NativeLifecyclePatchAdapter.cs");
        RequireOrdered(Method(Type(source, "NativeLifecyclePatchAdapter"), "TryGetExactIdentity"), "TryGetBindingExpectation(§expected.Revision != revision§expected.WorldId != worldId§expected.PrefabHash != prefabHash§throw new InvalidOperationException");
        RequireOrdered(Method(Type(source, "NativeLifecyclePatchAdapter"), "Observe"), "if (!TryGetExactIdentity(§var observed = new ExpectedBindingDescriptor(identity);§_nativeTargets.Bind(identity, instance.gameObject);§if (requiresRestore)§_lifecycles.BindAfterNativeRestore(identity, observed);");

        source = Source("Multiplayer/GameBridge/Native/World/NativeWorldTargetPorts.cs");
        RequireOrdered(Method(Type(source, "NativeWorldTargetPorts"), "TryResolveTarget"), "IdentityLookupResult lookup = _lifecycles.Lookup(target);§failure = Map(lookup.Status);§resolved = new ResolvedEntityTarget(target, lookup.Identity);§failure = _nativeTargets.ValidateBoundTarget(resolved);§if (failure == TargetResolutionFailure.None)§return true;");
        source = Source("Multiplayer/GameBridge/Entity/IdentityLookup.cs");
        RequireOrdered(Method(Type(source, "IdentityLookupTargetResolver"), "TryResolve"), "IdentityLookupResult result = _lookup.Lookup(target);§if (failure != TargetResolutionFailure.None)§resolvedTarget = new ResolvedEntityTarget(target, result.Identity);§failure = _nativeTargets.ValidateBoundTarget(resolvedTarget);");

        source = Source("Multiplayer/Integration/Runtime/ProductionClientSnapshotLoaderFactory.cs");
        RequireOrdered(
            Type(source, "ProductionClientSnapshotStatePorts"),
            "public LifecycleRegistry Lifecycles { get; }§LifecycleRegistry lifecycles");
        string create = Method(
            Type(source, "ProductionClientSnapshotLoaderFactory"), "Create");
        RequireOrdered(
            create,
            "var deterministic = inputs.State.DeterministicState§as CanonicalDeterministicStatePort§var lifecycleRestore = new ProductionLifecycleSnapshotRestorePort(§inputs.State.Lifecycles§deterministic.CreatePostNativeRestorePort()§new NativeRestoreIdentityPrefabPort());§var restore = new CanonicalSnapshotRestorePort(§inputs.State.NativeRuntime.WorldLoads§lifecycleRestore);§new ProductionSnapshotLoader(restore)");

        source = Source(
            "Multiplayer/GameBridge/Loading/ProductionLifecycleSnapshotRestorePort.cs");
        string restoreAfterNative = Method(
            Type(source, "ProductionLifecycleSnapshotRestorePort"),
            "RestoreAfterNativeLoad");
        RequireOrdered(
            restoreAfterNative,
            "RequirePending(state);§_postNative.RestoreWithoutLifecycleAfterNativeLoad(state);");
        RequireAbsent(restoreAfterNative, "LifecycleRegistry");
        RequireAbsent(restoreAfterNative, "RestoreSnapshot");

        // The restored registry hands every Bound entry back as
        // Allocated + RequiresNativeRestoreBinding, and only a spawn callback
        // that finds the host's netId on the loaded object can return it to
        // Bound. The base game drops a component the prefab does not declare,
        // so the identity has to be put on the prefab before the load runs --
        // after it, the bytes are already gone and the seal cannot reproduce.
        string prepareBeforeNative = Method(
            Type(source, "ProductionLifecycleSnapshotRestorePort"),
            "PrepareBeforeNativeLoad");
        RequireOrdered(
            prepareBeforeNative,
            "RestoreOrRevert(restored, previous);§_restoreIdentities.CarryIdentitiesThroughNativeLoad(§ReadRestoreBindingPrefabHashes(restored));§_pendingState = state;");
        RequireOrdered(
            Method(
                Type(source, "ProductionLifecycleSnapshotRestorePort"),
                "ReadRestoreBindingPrefabHashes"),
            "entry.State == LifecycleState.Bound§hashes.Add(entry.ExpectedBinding.PrefabHash);");

        source = Source(
            "Multiplayer/GameBridge/Native/NativeRestoreIdentityPrefabPort.cs");
        string prefabPort = Type(source, "NativeRestoreIdentityPrefabPort");
        RequireOrdered(
            Method(prefabPort, "CarryIdentitiesThroughNativeLoad"),
            "foreach (KPrefabID prefab in RequirePrefabs())§prefab.PrefabTag.GetHashCode();§Carry(prefab);");
        RequireOrdered(
            Method(prefabPort, "Carry"),
            "prefabObject.GetComponent<NativeIdentity>() != null)§prefabObject.AddComponent<NativeIdentity>();");

        // A host has no snapshot to name the prefabs, so it arms all of them --
        // otherwise the load skips the ids and the colony's own entities come
        // back anonymous while the allocator reissues their numbers.
        source = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        // Scoped to the type rather than the method: the owner and its nested
        // state handlers all declare HandleHost, and this sequence occurs once.
        RequireOrdered(
            Type(source, "ProductionSessionActivationOwner"),
            "SessionState.HostLoading,§_restoreIdentities.CarryEveryIdentityThroughNativeLoad();§_worldLoads.Load(");

        // The two loads read the same bytes and mean opposite things by an id
        // they find in them: a joiner's snapshot is the whole list, a host's
        // save is the colony's own history.
        source = Source(
            "Multiplayer/GameBridge/Native/NativeLifecyclePatchAdapter.cs");
        string patchAdapter = Type(source, "NativeLifecyclePatchAdapter");
        RequireOrdered(
            Method(patchAdapter, "TryReadAdmittedIdentityView"),
            "_nativeTargets.IsBoundToOther(netId, spawned)§another live object already holds it§_lifecycles.TryGetBindingExpectation(netId, out _, out _, out _))§return true;§_lifecycles.IsSnapshotAuthoritative§the snapshot being restored does not list it§TryAdoptSavedIdentity(spawned, nativeIdentity)");
        RequireOrdered(
            Method(patchAdapter, "TryAdoptSavedIdentity"),
            "(EntityFamily)nativeIdentity.Family;§Enum.IsDefined(typeof(EntityFamily), family)§_lifecycles.Admit(identity);§_lifecycles.Bind(identity, new ExpectedBindingDescriptor(identity));");

        source = Source(
            "Multiplayer/GameBridge/Loading/CanonicalPostNativeDeterministicRestorePort.cs");
        string postNative = Method(
            Type(source, "CanonicalPostNativeDeterministicRestorePort"),
            "RestoreWithoutLifecycleAfterNativeLoad");
        RequireAbsent(postNative, "LifecycleRegistry");
        RequireAbsent(postNative, "RestoreSnapshot");
    }

    private static void RestoreCompletionGatesTailAndReceipt()
    {
        string source = Source("Multiplayer/Client/Session/ClientEpochTransaction.cs");
        RequireOrdered(Method(Type(source, "ClientEpochTransaction"), "CompleteAfterNativeSpawn"), "candidate = _binding;§candidate == null || _state != ClientEpochState.Loading§loader.CompleteAfterNativeSpawn(§_state = result.Status == ClientStepStatus.Applied§ClientEpochState.SnapshotValidated");
        source = Source("Multiplayer/Client/ClientSessionSlot.cs");
        string runtime = Type(source, "ClientSessionRuntime");
        RequireOrdered(Method(runtime, "ContinueAfterWorldSpawned"), "ClientStepResult restored = Epoch.CompleteAfterNativeSpawn(§if (restored.Status != ClientStepStatus.Applied)§BeginTailReplay();§_continuationCompleted = true");
        RequireOrdered(Method(runtime, "BeginTailReplay"), "RequireTransition(_worldLoadFence.AdvanceToTailReplay());§ClientStepResult replaying = _tail.BeginReplay();§if (replaying.Status != ClientStepStatus.Accepted)§_tailBuffer.TryBind(_tail, _decoder, CommandPlane)");
        source = Source("Multiplayer/Client/Joining/ClientTailReplayer.cs");
        RequireOrdered(Method(Type(source, "ClientTailReplayer"), "ReplayFrame"), "if (_terminal != null)§if (_targetReached)§if (_epoch.State != ClientEpochState.ReplayingTail)§ClientStepResult received = _receiver.Receive(frame);§ClientStepResult controls = DrainControls();§_targetReached = JournalReceiveCursor.CommitmentsEqual(§_checkpoint = CreateCheckpoint();");
    }

    private static void AppliedReceiptFollowsNativeExecutionAndCompletion()
    {
        string source = Source("Multiplayer/Client/Syncing/ClientSimulatorEngine.cs");
        string simulator = Type(source, "ClientSimulatorEngine");
        RequireOrdered(Method(simulator, "BeginTick"), "_pendingTicks.TryOpen(§FreezeCommands(§ClientStepResult executed = ExecuteCommands(commands, armed.ExecutionMode);§if (executed.IsFailure)§return ClientStepResult.Of(ClientStepStatus.Ready);");
        // The telemetry stamps sit between these steps; the receipt still has to
        // follow the hash, and the applied match still has to follow the receipt.
        RequireOrdered(Method(simulator, "CompleteTick"), "ClientStateHashResult hash = ComputeStateHash(lease);§_pendingTicks.RecordLocalCompletion(§outcome = matched == null§: ApplyMatch(matched);§return outcome;");
        RequireOrdered(Method(simulator, "ApplyMatch"), "ClientStepResult applied = _checkpointCoordinator.ApplyMatchedTick(matched);§if (applied.IsFailure)§return Terminate(applied);§return applied;");
        source = Source("Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs");
        string coordinator = Type(source, "ClientAppliedCheckpointCoordinator");
        RequireOrdered(Method(coordinator, "ApplyMatchedTick"), "_applyCursor.PrepareCandidate(§_journal.CaptureAfter(§_store.Commit(_checkpoint.Revision, checkpoint)§_applyCursor.CommitCandidate(candidate)§ClientStepResult committedMatch = _pendingTicks.CommitMatch(matched);§if (committedMatch.IsFailure)§return committedMatch;§_commands.RemoveCompleted(§_journal.CommitApplied(");
        source = Source("Multiplayer/Client/Syncing/ClientSimulationLoop.cs");
        string loop = Type(source, "ClientSimulationLoop");
        RequireOrdered(Method(loop, "Begin"), "var armed = invocation as NativeSimulationInvocation.ArmedCanonicalPlan;§ClientStepResult result = _simulator.BeginTick(§if (lease == null)§return new SimulationTickStart.Execute(lease);");
        RequireOrdered(Method(loop, "Complete"), "ClientStepResult result = _simulator.CompleteTick(§if (result.IsFailure)§throw new ClientSimulationTerminalException(result);");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path)) throw new InvalidOperationException("world entity execution lifecycle source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Single(node => node.Identifier.ValueText == typeName).ToFullString();

    private static string Method(
        string type,
        string methodName,
        string? firstParameterType = null)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Single(node => node.Members.OfType<MethodDeclarationSyntax>()
                .Any(method => method.Identifier.ValueText == methodName
                    && (firstParameterType == null
                        || (method.ParameterList.Parameters.Count > 0
                            && method.ParameterList.Parameters[0].Type?.ToString()
                                == firstParameterType))));
        MethodDeclarationSyntax[] methods = declaration.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == methodName
                && (firstParameterType == null
                    || (method.ParameterList.Parameters.Count > 0
                        && method.ParameterList.Parameters[0].Type?.ToString()
                            == firstParameterType)))
            .ToArray();
        if (methods.Length != 1)
            throw new InvalidOperationException(
                $"expected one {methodName} method, found {methods.Length}");
        return methods[0].ToFullString();
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (DirectoryInfo? current = new(start); current != null; current = current.Parent)
                if (File.Exists(Path.Combine(current.FullName, "ONI_Together/ONI_Together.csproj"))) return current.FullName;
        throw new DirectoryNotFoundException("Could not locate ONI_Together repository root.");
    }

    private static void RequireOrdered(string source, string sequence)
    {
        int previous = -1;
        foreach (string token in sequence.Split('§', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0) throw new InvalidOperationException("world entity execution lifecycle contract is missing or out of order: " + token);
            previous = current;
        }
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "world entity execution lifecycle contract contains forbidden token: "
                + token);
    }
}
