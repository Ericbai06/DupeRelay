using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Packets.World;
using System.Collections;
using Shared.Profiling;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Networking.Components
{
	[SerializationConfig(MemberSerialization.OptIn)]
	public class NetworkIdentity : KMonoBehaviour
	{
		private static int managedSpawnSuppressionDepth;

		[Serialize]
		public int NetId = 0;

		[SkipSaveFileSerialization]
		private bool IsRegistered = false;
		[SkipSaveFileSerialization]
		private bool registrationRetryScheduled;
		[SkipSaveFileSerialization]
		private bool lifecycleTerminal;
		[SkipSaveFileSerialization]
		private bool destructionPending;
		[SkipSaveFileSerialization]
		internal ulong LifecycleRevision;
		[SkipSaveFileSerialization]
		internal int ExpectedDeterministicNetId;
		[SkipSaveFileSerialization]
		internal bool RequiresExistingBinding;

		internal static bool IsManagedSpawnSuppressed => managedSpawnSuppressionDepth > 0;
		internal bool IsLifecycleTerminal => lifecycleTerminal;
		internal bool IsUnavailableForBinding => lifecycleTerminal || destructionPending;

		internal readonly struct BindingState
		{
			internal readonly int NetId;
			internal readonly bool IsRegistered;
			internal readonly ulong LifecycleRevision;
			internal readonly int ExpectedDeterministicNetId;
			internal readonly bool RequiresExistingBinding;

			internal BindingState(NetworkIdentity identity)
			{
				NetId = identity.NetId;
				IsRegistered = identity.IsRegistered;
				LifecycleRevision = identity.LifecycleRevision;
				ExpectedDeterministicNetId = identity.ExpectedDeterministicNetId;
				RequiresExistingBinding = identity.RequiresExistingBinding;
			}
		}

		internal static bool ShouldBeginLifecycleForOverride(bool inSession, bool isHost)
			=> !inSession || isHost;

		internal static bool ShouldResolveBehaviourIdentity(
			bool isWorkable, bool hasSaveLoadRoot, bool hasExistingIdentity)
			=> !isWorkable || hasSaveLoadRoot || hasExistingIdentity;

		internal static bool ShouldRegisterLifecycleObject(
			bool hasPrefabIdentity, int prefabHash)
			=> hasPrefabIdentity && prefabHash != 0;

		internal static bool TryGetLifecyclePrefabHash(
			UnityEngine.GameObject gameObject, out int prefabHash)
		{
			prefabHash = 0;
			if (gameObject.IsNullOrDestroyed()
			    || !gameObject.TryGetComponent<KPrefabID>(out var prefabIdentity))
				return false;
			prefabHash = DeterministicEntityRegistry.StablePrefabHash(prefabIdentity);
			return ShouldRegisterLifecycleObject(true, prefabHash);
		}

		internal static void BeginManagedSpawn()
		{
			managedSpawnSuppressionDepth++;
		}

		internal static void EndManagedSpawn()
		{
			if (managedSpawnSuppressionDepth > 0)
				managedSpawnSuppressionDepth--;
		}

		internal static void ResetSessionState()
		{
			managedSpawnSuppressionDepth = 0;
		}

		internal static NetworkIdentity EnsurePersistentPrefabIdentity(
			UnityEngine.GameObject gameObject)
		{
			if (gameObject == null)
				return null;
			gameObject.GetComponent<SaveLoadRoot>()?
				.TryDeclareOptionalComponent<NetworkIdentity>();
			return gameObject.AddOrGet<NetworkIdentity>();
		}

		public override void OnSpawn()
		{
			using var scope = Profiler.Scope();

			base.OnSpawn();
			RegisterIdentity();
		}

		public void RegisterIdentity()
		{
			using var scope = Profiler.Scope();
			if (IsUnavailableForBinding || IsRegistered)
				return;
			if (!TryGetLifecyclePrefabHash(gameObject, out _))
				return;
			if (Grid.WidthInCells == 0)
			{
				ScheduleRegistrationWhenGridReady();
				return;
			}
			AssignDeterministicNetId();
			if (!RegisterResolvedIdentity())
				return;
			LifecycleRevision = NetworkIdentityRegistry.BeginLifecycle(NetId);
		}

		private void ScheduleRegistrationWhenGridReady()
		{
			if (registrationRetryScheduled)
				return;
			registrationRetryScheduled = true;
			StartCoroutine(RegisterWhenGridReady());
		}

		private void AssignDeterministicNetId()
		{
			if (NetId != 0)
				return;
			if (TryGetComponent<Building>(out _))
			{
				NetId = NetIdHelper.GetDeterministicBuildingId(gameObject);
				return;
			}
			if (!TryGetComponent<Pickupable>(out _)
			    && !TryGetComponent<CreatureBrain>(out _)
			    && TryGetComponent<Workable>(out _))
				NetId = NetIdHelper.GetDeterministicWorkableId(gameObject);
		}

		private bool RegisterResolvedIdentity()
		{
			if (NetId == 0)
			{
				NetId = NetworkIdentityRegistry.Register(this);
				IsRegistered = true;
				return true;
			}
			if (NetworkIdentityRegistry.RegisterExisting(this, NetId))
			{
				IsRegistered = true;
				return true;
			}
			int collidedId = NetId;
			NetId = NetworkIdentityRegistry.Register(this);
			IsRegistered = true;
			RequiresExistingBinding = true;
			DebugConsole.LogWarning(
				$"[NetworkIdentity] Reassigned colliding NetId {collidedId} to {NetId} for {gameObject.name}");
			return true;
		}

		private IEnumerator RegisterWhenGridReady()
		{
			while (Grid.WidthInCells == 0 && !gameObject.IsNullOrDestroyed())
				yield return null;

			registrationRetryScheduled = false;
			if (gameObject.IsNullOrDestroyed())
				yield break;
			RegisterIdentity();
		}

		/// <summary>
		/// This will be primarily used when the host spawns in an object and the client and host need to sync the netid
		/// </summary>
		/// <param name="netIdOverride"></param>
		public bool OverrideNetId(int netIdOverride)
		{
			using var scope = Profiler.Scope();

			if (IsUnavailableForBinding || netIdOverride == 0
			    || !TryGetLifecyclePrefabHash(gameObject, out _))
				return false;
			bool ownsLifecycle = ShouldBeginLifecycleForOverride(
				MultiplayerSession.InSession, MultiplayerSession.IsTransportHost);
			if (NetId == netIdOverride && NetworkIdentityRegistry.IsRegistered(this, NetId))
			{
				LifecycleRevision = ownsLifecycle
					? NetworkIdentityRegistry.BeginLifecycle(netIdOverride)
					: NetworkIdentityRegistry.GetLastLifecycleRevision(netIdOverride);
				return true;
			}
			int previousId = NetId;
			bool previousRegistered = NetworkIdentityRegistry.IsRegistered(this, previousId);
			if (!NetworkIdentityRegistry.RegisterOverride(this, netIdOverride))
				return false;

			if (ownsLifecycle && previousId != 0 && previousId != netIdOverride
			    && previousRegistered)
				NetworkIdentityRegistry.EndLifecycle(previousId);
			NetId = netIdOverride;
			IsRegistered = true;
			LifecycleRevision = ownsLifecycle
				? NetworkIdentityRegistry.BeginLifecycle(netIdOverride)
				: NetworkIdentityRegistry.GetLastLifecycleRevision(netIdOverride);
			ExpectedDeterministicNetId = 0;
			NetworkIdentityRegistry.UntrackUnassigned(this);
			if (previousId != 0 && previousId != netIdOverride)
				NetworkIdentityRegistry.Unregister(this, previousId);
			return true;
		}

		internal bool RetireDeterministicLifecycle()
		{
			if (!DeterministicSimulation.IsSimulating
			    || lifecycleTerminal || !NetworkIdentityRegistry.IsRegistered(this, NetId))
				return false;
			lifecycleTerminal = true;
			int retiredNetId = NetId;
			NetworkIdentityRegistry.EndLifecycle(retiredNetId);
			RemoteProgressRegistry.Clear(retiredNetId);
			NetworkIdentityRegistry.Unregister(this, retiredNetId);
			NetworkIdentityRegistry.UntrackUnassigned(this);
			IsRegistered = false;
			LifecycleRevision = 0;
			gameObject.SetActive(false);
			Util.KDestroyGameObject(gameObject);
			return true;
		}

		internal void MarkLifecycleTerminalForTests() => lifecycleTerminal = true;
		internal void MarkDestructionPending() => destructionPending = true;

		internal BindingState CaptureBindingState() => new(this);

		internal void RestoreBindingState(BindingState state)
		{
			NetId = state.NetId;
			IsRegistered = state.IsRegistered;
			LifecycleRevision = state.LifecycleRevision;
			ExpectedDeterministicNetId = state.ExpectedDeterministicNetId;
			RequiresExistingBinding = state.RequiresExistingBinding;
		}


		public override void OnCleanUp()
		{
			using var _ = Profiler.Scope();

#if DEBUG
			SpawnPrefabPacket.RecordCleanupDiagnostic(this, System.Environment.StackTrace);
#endif
			bool isRegistered = NetworkIdentityRegistry.IsRegistered(this, NetId);
			if (!lifecycleTerminal && isRegistered
			    && (!MultiplayerSession.InSession || DeterministicSimulation.IsSimulating))
				NetworkIdentityRegistry.EndLifecycle(NetId);

			RemoteProgressRegistry.Clear(NetId);
			NetworkIdentityRegistry.Unregister(this, NetId);
			NetworkIdentityRegistry.UntrackUnassigned(this);
			IsRegistered = false;
			registrationRetryScheduled = false;
			RequiresExistingBinding = false;
			LifecycleRevision = 0;
			ExpectedDeterministicNetId = 0;
			//DebugConsole.Log($"[NetworkIdentity] Unregistered NetId {NetId} for {gameObject.name}");
			base.OnCleanUp();
		}

	}
}
