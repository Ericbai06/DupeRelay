using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed partial class NativeLifecyclePatchAdapter
    {
        public sealed class NativeCleanupLease
        {
            internal EntityLifecycleIdentity Identity { get; }

            internal NativeCleanupLease(EntityLifecycleIdentity identity)
                => Identity = identity
                    ?? throw new ArgumentNullException(nameof(identity));
        }

        private static NativeLifecyclePatchAdapter _installed;

        private readonly LifecycleRegistry _lifecycles;
        private readonly NativeTargetHandlePort _nativeTargets;
        private readonly INativeLifecycleObservationSink _observations;

        public NativeLifecyclePatchAdapter(
            LifecycleRegistry lifecycles,
            NativeTargetHandlePort nativeTargets,
            INativeLifecycleObservationSink observations)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
            _observations = observations
                ?? throw new ArgumentNullException(nameof(observations));
        }

        public void Install()
        {
            if (_installed != null && !ReferenceEquals(_installed, this))
                throw new InvalidOperationException(
                    "A different Native lifecycle patch adapter is already installed.");
            _installed = this;
        }

        internal void Uninstall()
        {
            if (_installed == null)
                return;
            if (!ReferenceEquals(_installed, this))
                throw new InvalidOperationException(
                    "Native lifecycle patch adapter does not own the installed callback state.");
            _installed = null;
        }

        internal static int PrepareHostGenesisMinionIdentities(
            NativeWorldLoadCompletion completion)
        {
            if (completion == null
                || completion.Purpose != NativeWorldLoadPurpose.Genesis
                || !HostGenesisOriginRoles.IsHostGenesisOrigin(completion.Capability.Role)
                || completion.Capability.Role != WorldLoadLifecycleRole.HostCanonicalReload)
                return 0;
            NativeLifecyclePatchAdapter adapter = Installed();
            if (adapter._lifecycles.IsSnapshotAuthoritative) return 0;
            int minions = adapter.AdmitHostGenesisMinions(validateOnly: true);
            int utilities = adapter.AdmitHostGenesisCompletedUtilities(validateOnly: true);
            int plants = adapter.AdmitHostGenesisLoadedPlants(validateOnly: true);
            if (adapter._lifecycles.CaptureSnapshot().Allocator.NextNetId > long.MaxValue - minions - utilities - plants)
                throw new OverflowException("Host genesis identity allocator cannot admit the full initial batch.");
            return adapter.AdmitHostGenesisMinions() + adapter.AdmitHostGenesisCompletedUtilities() + adapter.AdmitHostGenesisLoadedPlants();
        }

        private int AdmitHostGenesisMinions(bool validateOnly = false)
        {
            // A client restores the host's ids; it never numbers loaded actors.
            if (_lifecycles.IsSnapshotAuthoritative)
                return 0;
            var ordered = new SortedDictionary<int, GameObject>();
            foreach (MinionIdentity minion in Components.LiveMinionIdentities.Items)
            {
                if (minion == null || minion.gameObject == null
                    || minion.gameObject.IsNullOrDestroyed())
                    continue;
                KPrefabID prefab = minion.GetComponent<KPrefabID>();
                if (!Simulation.LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId)
                    || savedId < 0)
                    throw new InvalidOperationException(
                        "Host genesis minion has no exact deserialized prefab identity.");
                Simulation.LoadedPrefabIdentity.Validate(prefab, savedId);
                if (ordered.ContainsKey(savedId))
                    throw new InvalidOperationException(
                        "Host genesis minions share a deserialized prefab identity.");
                ordered.Add(savedId, minion.gameObject);
            }
            var missing = new List<GameObject>();
            foreach (GameObject gameObject in ordered.Values)
            {
                if (_nativeTargets.TryCapture(gameObject, CommandScope.Entity, out SyncTargetId target))
                {
                    if (!_lifecycles.TryGetBindingExpectation(target.NetId,
                            out EntityLifecycleIdentity admitted, out ExpectedBindingDescriptor expected,
                            out bool needsRestore)
                        || needsRestore || admitted.Descriptor.Family != EntityFamily.Minion
                        || !expected.Matches(admitted)
                        || !admitted.ToTarget().Equals(target))
                        throw new InvalidOperationException(
                            "Host genesis minion handle has no exact admitted minion identity.");
                    continue;
                }
                NativeIdentity view = gameObject.GetComponent<NativeIdentity>();
                if (view != null && (view.NetId != 0 || view.LifecycleRevision != 0))
                    throw new InvalidOperationException(
                        "Host genesis minion carries an identity that did not rebind.");
                // Validate every allocation descriptor before changing the registry.
                _ = new EntityAllocationDescriptor(EntityFamily.Minion,
                    gameObject.PrefabID().GetHashCode(), gameObject.GetMyWorldId());
                missing.Add(gameObject);
            }
            long nextNetId = _lifecycles.CaptureSnapshot().Allocator.NextNetId;
            if (nextNetId > long.MaxValue - missing.Count)
                throw new OverflowException("Host genesis minion identity allocator is exhausted.");
            if (validateOnly) return missing.Count;
            foreach (GameObject gameObject in missing)
            {
                var identity = new EntityLifecycleIdentity(nextNetId++, 1,
                    new EntityAllocationDescriptor(EntityFamily.Minion,
                        gameObject.PrefabID().GetHashCode(), gameObject.GetMyWorldId()));
                var binding = new ExpectedBindingDescriptor(identity);
                _lifecycles.Admit(identity);
                _lifecycles.Bind(identity, binding);
                _nativeTargets.Bind(identity, gameObject);
            }
            if (missing.Count > 0)
                Diagnostics.ProductionLog.Log("[host-genesis] admitted " + missing.Count
                    + " loaded minion identities before sealing the initial snapshot.");
            return missing.Count;
        }

        public static void OnSpawnPostfix(KMonoBehaviour __instance)
        {
            if (__instance == null)
                return;
            if (__instance is DissolvingElementDiseaseEmitter dissolving)
                Simulation.CanonicalDissolvingInputs.Register(dissolving);
            NativeLifecyclePatchAdapter adapter = Installed();
            if (!adapter.TryReadAdmittedIdentityView(
                    __instance.gameObject, out NativeIdentity nativeIdentity))
            {
                if (!adapter._nativeTargets.TryCaptureIncubationSpawn(
                        __instance.gameObject,
                        out EntityLifecycleIdentity plannedIdentity))
                    return;
                nativeIdentity = __instance.gameObject
                    .GetComponent<NativeIdentity>();
                if (nativeIdentity == null
                    || nativeIdentity.NetId != plannedIdentity.NetId
                    || nativeIdentity.LifecycleRevision
                        != plannedIdentity.Revision)
                    throw new InvalidOperationException(
                        "Native incubation spawn did not retain its exact identity view.");
            }
            adapter.Observe(
                __instance,
                nativeIdentity,
                NativeLifecycleObservationKind.Spawned);
        }

        public static void OnCleanUpPrefix(
            KMonoBehaviour __instance,
            out NativeCleanupLease __state)
        {
            __state = null;
            if (__instance is DissolvingElementDiseaseEmitter dissolving)
                Simulation.CanonicalDissolvingInputs.Remove(dissolving);
            if (__instance is Game)
            {
                ResetWorldTransientState();
                // A controlled scene replacement retires native references,
                // while its transport, generation and reload capability keep
                // owning the session. A real exit still releases that session.
                if (!NativeWorldReloadWindow.IsOpen)
                    MultiplayerRuntimeBootstrap.ResetSessionAfterWorldUnload();
                return;
            }
            if (__instance == null
                || !__instance.gameObject.TryGetComponent(out NativeIdentity nativeIdentity)
                || nativeIdentity.NetId <= 0 || nativeIdentity.LifecycleRevision <= 0)
                return;
            // A world being replaced is not a world losing entities. The
            // registry has already been re-pointed at the incoming snapshot by
            // the time the outgoing scene is destroyed, so routing these
            // destructions into it retires ids that belong to the world about
            // to load: the entry is Allocated and awaiting its native re-bind,
            // and BeginNativeCleanup refuses anything that is not Bound. That
            // throw would land once per surviving object, out of Unity's
            // teardown, on every join after the first.
            if (NativeWorldReloadWindow.IsOpen)
                return;
            NativeLifecyclePatchAdapter adapter = Installed();
            EntityLifecycleIdentity identity = adapter.ObserveCleanupStart(
                __instance,
                nativeIdentity,
                NativeLifecycleObservationKind.CleanedUp);
            __state = new NativeCleanupLease(identity);
        }

        internal static void ResetWorldTransientState()
        {
            Harmony.NativeHarmonyBootstrap.ResetTerminalWorldForNativeWorldLifecycle();
            // Scene loading bypasses KMonoBehaviour.OnCleanUp. Sim.Start is
            // also a boundary for these references and pending callbacks: the
            // previous native world is gone, and saved objects have not yet
            // been deserialized or spawned into the new one. The protocol
            // session survives this boundary during a shared world reload.
            Simulation.CanonicalSpawnClothesRefresh.ResetWorld();
            Simulation.CanonicalElementChunkRegistration.ResetWorld();
            Simulation.CanonicalDissolvingInputs.ResetWorld();
            Simulation.CanonicalComponentLifecycle.ResetWorld();
            Simulation.LoadedPrefabIdentity.ResetWorld();
            NativeIdentity.ResetCraftViews();
        }

        public static void OnCleanUpPostfix(
            ref NativeCleanupLease __state)
        {
            if (__state == null)
                return;
            Installed().CompleteCleanup(__state);
            __state = null;
        }

        public static Exception OnCleanUpFinalizer(
            Exception __exception,
            NativeCleanupLease __state)
        {
            if (__state != null)
                Installed().CompleteCleanup(__state);
            return __exception;
        }

        /// <summary>
        /// Names the admitted entities the world that just loaded did not hand
        /// back, once the spawn callbacks have all run.
        /// </summary>
        /// <remarks>
        /// An object that arrives carrying no identity is indistinguishable, at
        /// its own spawn callback, from an object that never had one: the
        /// callback returns early and says nothing. That is correct locally and
        /// disastrous in aggregate, because the registry entry stays exactly as
        /// it was. On a joiner the entry sits in Allocated and the seal check
        /// refuses the whole restore; on a host the entry stays Bound and the
        /// registry quietly claims an identity no object in the world carries --
        /// which no joiner can ever reproduce, and which nothing else reports.
        /// </remarks>
        internal static void ReportEntitiesTheWorldDidNotHandBack()
        {
            NativeLifecyclePatchAdapter adapter = _installed;
            if (adapter == null) return;
            System.Collections.Generic.List<string> missing =
                adapter.CaptureUnhandedIdentities();
            if (missing.Count == 0) return;
            Diagnostics.ProductionLog.LogWarning(
                "[native-restore-identity] the loaded world did not hand back "
                + missing.Count + " admitted identit"
                + (missing.Count == 1 ? "y" : "ies")
                + "; nothing in it carries them: "
                + string.Join(", ", missing.ToArray()) + ".");
        }

        private System.Collections.Generic.List<string> CaptureUnhandedIdentities()
        {
            var missing = new System.Collections.Generic.List<string>();
            try
            {
                Entity.LifecycleRegistrySnapshot snapshot =
                    _lifecycles.CaptureSnapshot();
                foreach (Entity.LifecycleSnapshotEntry entry in snapshot.Entries)
                {
                    if (entry.State == Entity.LifecycleState.Retired
                        || entry.State == Entity.LifecycleState.Tombstoned)
                        continue;
                    if (_nativeTargets.HasLiveHandle(entry.Identity.NetId))
                        continue;
                    missing.Add(
                        entry.Identity.NetId + "/" + entry.Identity.Revision
                        + " (" + entry.State + " "
                        + entry.Identity.Descriptor.Family + " prefab "
                        + entry.Identity.Descriptor.PrefabHash + ")");
                }
            }
            catch (Exception failure)
            {
                Diagnostics.ProductionLog.LogWarning(
                    "[native-restore-identity] the post-load identity census"
                    + " could not run: " + failure.Message);
            }
            return missing;
        }

        /// <summary>
        /// Reads the identity view an object arrives with, and keeps only the
        /// one this session admits.
        /// </summary>
        /// <remarks>
        /// An object that already carries an id when its spawn callback runs
        /// got it from the save file -- a live creation is numbered after the
        /// object exists, by <see cref="NativeTargetHandlePort.Bind"/>. So an
        /// id the registry has no entry for, or one a live object has already
        /// claimed, is a leftover from the session that wrote the colony. It
        /// used to be impossible to see: the base game dropped the component on
        /// load and every save read back clean. Now that the identity survives
        /// the round trip, the leftovers surface too, and passing one through
        /// would either fail the spawn outright or hand one number to two
        /// objects.
        /// </remarks>
        private bool TryReadAdmittedIdentityView(
            GameObject spawned,
            out NativeIdentity nativeIdentity)
        {
            if (!spawned.TryGetComponent(out nativeIdentity)
                || nativeIdentity.NetId <= 0
                || nativeIdentity.LifecycleRevision <= 0)
                return false;
            long netId = nativeIdentity.NetId;
            if (_nativeTargets.IsBoundToOther(netId, spawned))
                return Discard(
                    spawned, nativeIdentity,
                    "another live object already holds it",
                    out nativeIdentity);
            if (_lifecycles.TryGetBindingExpectation(netId, out _, out _, out _))
                return true;
            if (_lifecycles.IsSnapshotAuthoritative)
                return Discard(
                    spawned, nativeIdentity,
                    "the snapshot being restored does not list it",
                    out nativeIdentity);
            return TryAdoptSavedIdentity(spawned, nativeIdentity)
                || Discard(
                    spawned, nativeIdentity,
                    "it carries no readable entity family, so the colony was"
                    + " saved before ids could be taken back",
                    out nativeIdentity);
        }

        /// <summary>
        /// Takes an id the colony was saved with back into an empty registry.
        /// </summary>
        /// <remarks>
        /// A host opening a colony it has played before starts a fresh
        /// generation with no entries at all, so without this every entity that
        /// session ever created stops being addressable the moment the world is
        /// re-opened -- while an identical entity built after the re-host works
        /// -- and the allocator hands the same numbers out a second time. The
        /// save is the only record of those ids, and it is a complete one: the
        /// number, the revision and the family travel on the object, and the
        /// world and prefab are readable from it. Adoption happens before the
        /// snapshot the joiners load is captured, so both sides see one list.
        /// </remarks>
        private bool TryAdoptSavedIdentity(
            GameObject spawned,
            NativeIdentity nativeIdentity)
        {
            var family = (EntityFamily)nativeIdentity.Family;
            if (!Enum.IsDefined(typeof(EntityFamily), family))
                return false;
            int prefabHash = spawned.PrefabID().GetHashCode();
            if (prefabHash == 0)
                return false;
            var identity = new EntityLifecycleIdentity(
                nativeIdentity.NetId,
                nativeIdentity.LifecycleRevision,
                new EntityAllocationDescriptor(
                    family, prefabHash, spawned.GetMyWorldId()));
            _lifecycles.Admit(identity);
            _lifecycles.Bind(identity, new ExpectedBindingDescriptor(identity));
            Diagnostics.ProductionLog.Debug(
                "[native-restore-identity] took back the saved identity "
                + identity.NetId + "/" + identity.Revision + " for '"
                + spawned.PrefabID() + "' (" + family + ").");
            return true;
        }

        private static bool Discard(
            GameObject spawned,
            NativeIdentity view,
            string reason,
            out NativeIdentity cleared)
        {
            Diagnostics.ProductionLog.LogWarning(
                "[native-restore-identity] discarding the identity "
                + view.NetId + "/" + view.LifecycleRevision + " that '"
                + spawned.PrefabID() + "' was saved with: " + reason + ".");
            view.ClearUnadmitted();
            cleared = null;
            return false;
        }

        private EntityLifecycleIdentity ObserveCleanupStart(
            KMonoBehaviour instance,
            NativeIdentity nativeIdentity,
            NativeLifecycleObservationKind kind)
        {
            EntityLifecycleIdentity identity = Observe(
                instance, nativeIdentity, kind);
            _lifecycles.BeginNativeCleanup(identity);
            _nativeTargets.Forget(identity);
            return identity;
        }

        private void CompleteCleanup(NativeCleanupLease lease)
            => _lifecycles.CompleteNativeCleanup(
                lease?.Identity
                    ?? throw new ArgumentNullException(nameof(lease)));

        private EntityLifecycleIdentity Observe(
            KMonoBehaviour instance,
            NativeIdentity nativeIdentity,
            NativeLifecycleObservationKind kind)
        {
            int worldId = instance.gameObject.GetMyWorldId();
            int prefabHash = instance.gameObject.PrefabID().GetHashCode();
            long revision = nativeIdentity.LifecycleRevision;
            var observation = new NativeLifecycleObservation(
                kind, nativeIdentity.NetId, revision, worldId, prefabHash);
            if (kind == NativeLifecycleObservationKind.CleanedUp)
            {
                if (!TryGetExactIdentity(
                        nativeIdentity.NetId,
                        revision,
                        worldId,
                        prefabHash,
                        out EntityLifecycleIdentity cleanupIdentity,
                        out _,
                        out _))
                    throw new InvalidOperationException(
                        "Native cleanup has no exact lifecycle identity.");
                _observations.Record(observation);
                return cleanupIdentity;
            }
            _observations.Record(observation);
            if (!TryGetExactIdentity(
                    nativeIdentity.NetId,
                    revision,
                    worldId,
                    prefabHash,
                    out EntityLifecycleIdentity identity,
                    out _,
                    out bool requiresRestore))
                throw new InvalidOperationException(
                    "Native spawn callback has no exact admitted lifecycle identity.");
            var observed = new ExpectedBindingDescriptor(identity);
            _nativeTargets.Bind(identity, instance.gameObject);
            if (requiresRestore)
                _lifecycles.BindAfterNativeRestore(identity, observed);
            return identity;
        }

        private bool TryGetExactIdentity(
            long netId,
            long revision,
            int worldId,
            int prefabHash,
            out EntityLifecycleIdentity identity,
            out ExpectedBindingDescriptor expected,
            out bool requiresRestore)
        {
            if (!_lifecycles.TryGetBindingExpectation(
                    netId,
                    out identity,
                    out expected,
                    out requiresRestore))
                return false;
            var observed = new ExpectedBindingDescriptor(identity);
            if (!expected.Equals(observed)
                || expected.Revision != revision
                || expected.WorldId != worldId
                || expected.PrefabHash != prefabHash)
                throw new InvalidOperationException(
                    "Native lifecycle callback conflicts with the admitted binding descriptor.");
            return true;
        }

        private static NativeLifecyclePatchAdapter Installed()
            => _installed ?? throw new InvalidOperationException(
                "Native lifecycle patch adapter is not installed.");

#if DEBUG
        internal static string DescribeBindingForDiagnostics(long netId)
        {
            if (_installed == null) return "lifecycleInstalled=false;expectation=unavailable";
            if (netId <= 0) return "lifecycleInstalled=true;expectation=unavailable_nonpositive_id";
            if (!_installed._lifecycles.TryGetBindingExpectation(netId, out EntityLifecycleIdentity identity,
                    out ExpectedBindingDescriptor expected, out bool restoring))
                return "lifecycleInstalled=true;expectationPresent=false";
            return "lifecycleInstalled=true;expectationPresent=true;requiresRestore=" + restoring
                + ";expectedWorld=" + expected.WorldId + ";expectedRevision=" + expected.Revision
                + ";expectedPrefabHash=" + expected.PrefabHash + ";expectedFamily=" + identity.Descriptor.Family
                + ";lookup=" + _installed._lifecycles.Lookup(identity.ToTarget(CommandScope.Building)).Status;
        }
#endif
    }
}
