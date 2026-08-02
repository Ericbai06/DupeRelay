using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Scripts.Duplicants;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DuplicantTests
	{
		private static readonly FieldInfo BrainRunningField =
			AccessTools.Field(typeof(Brain), "running");
		private static readonly FieldInfo BrainSuspendField =
			AccessTools.Field(typeof(Brain), "suspend");

		[UnitTest(
			name: "All live duplicants have deterministic lifecycle ownership",
			category: "Duplicant",
			liveSafe: true,
			headlessUnsupportedReason:
				"Requires a loaded colony in an active deterministic multiplayer session")]
		public static UnitTestResult
			AllLiveDuplicantsHaveDeterministicLifecycleOwnership()
		{
			if (!MultiplayerSession.InSession
			    || !DeterministicSimulation.ControlsSimulation)
				return UnitTestResult.Skip(
					"Requires an active deterministic multiplayer session");

			var failures = new List<string>();
			List<MinionIdentity> registrations =
				global::Components.LiveMinionIdentities.Items.ToList();
			for (int index = 0; index < registrations.Count; index++)
				if (registrations[index] == null
				    || registrations[index].gameObject == null)
					failures.Add(
						$"liveMinionRegistry[{index}]: null identity or GameObject");
				else if (!registrations[index].gameObject.scene.IsValid())
					failures.Add(
						$"liveMinionRegistry[{index}]: entity is not in "
						+ "a valid loaded scene");
				else
				{
					KPrefabID registeredPrefab =
						registrations[index].gameObject
							.GetComponent<KPrefabID>();
					if (registeredPrefab == null
					    || !registeredPrefab.HasTag(
						    GameTags.BaseMinion)
					    || registeredPrefab.HasTag(GameTags.Dead))
						failures.Add(
							$"liveMinionRegistry[{index}]: "
							+ $"{Describe(registrations[index].gameObject)} "
							+ "is not a live BaseMinion");
				}
			List<GameObject> minions = SceneLiveMinionCandidates()
				.Distinct()
				.OrderBy(StableNetId)
				.ThenBy(StableInstanceId)
				.ToList();
			foreach (IGrouping<GameObject, MinionIdentity> duplicate in
			         registrations
				         .Where(identity =>
					         identity != null
					         && identity.gameObject != null)
				         .GroupBy(identity => identity.gameObject)
				         .Where(group => group.Count() != 1))
				failures.Add(
					$"{Describe(duplicate.Key)}: LiveMinionIdentities "
					+ $"registration count={duplicate.Count()}, expected=1");
			if (minions.Count == 0)
				failures.Add(
					"The loaded colony has no live duplicants; "
					+ "the global census cannot prove lifecycle ownership");

			MethodInfo ready = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"IsDeterministicReady");
			MethodInfo summary = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"ReadinessSummary");
			if (ready == null || summary == null)
				return UnitTestResult.Fail(
					"Minion initializer readiness observation methods are unavailable");

			foreach (GameObject minion in minions)
				InspectMinion(
					minion,
					registrations,
					ready,
					summary,
					failures);

			return failures.Count == 0
				? UnitTestResult.Pass(
					$"Validated native Chore/Brain lifecycle and deterministic "
					+ $"ownership for all {minions.Count} live duplicants")
				: UnitTestResult.Fail(
					$"{failures.Count} lifecycle invariant(s) failed across "
					+ $"{minions.Count} live duplicants:"
					+ Environment.NewLine
					+ string.Join(Environment.NewLine, failures));
		}

		private static void InspectMinion(
			GameObject minion,
			IReadOnlyCollection<MinionIdentity> registrations,
			MethodInfo ready,
			MethodInfo summary,
			ICollection<string> failures)
		{
			string entity = Describe(minion);
			KPrefabID prefab = minion.GetComponent<KPrefabID>();
			if (prefab == null)
				failures.Add($"{entity}: native KPrefabID missing");
			else
			{
				if (!prefab.HasTag(GameTags.BaseMinion))
					failures.Add($"{entity}: BaseMinion tag missing");
				if (prefab.HasTag(GameTags.Dead))
					failures.Add(
						$"{entity}: dead entity remains in LiveMinionIdentities");
			}
			NetworkIdentity identity =
				minion.GetComponent<NetworkIdentity>();
			if (identity == null)
				failures.Add($"{entity}: NetworkIdentity missing");
			else if (!NetworkIdentityRegistry.IsValidNetId(identity.NetId))
				failures.Add($"{entity}: invalid netId={identity.NetId}");
			MinionIdentity minionIdentity =
				minion.GetComponent<MinionIdentity>();
			if (minionIdentity == null)
				failures.Add($"{entity}: native MinionIdentity missing");
			else
			{
				int identityRegistrations = registrations.Count(
					candidate => ReferenceEquals(
						candidate, minionIdentity));
				if (identityRegistrations != 1)
					failures.Add(
						$"{entity}: LiveMinionIdentities membership="
						+ $"{identityRegistrations}, expected=1");
			}

			MinionMultiplayerInitializer initializer =
				minion.GetComponent<MinionMultiplayerInitializer>();
			if (initializer == null)
				failures.Add($"{entity}: MinionMultiplayerInitializer missing");

			ChoreDriver driver =
				RequireEnabled<ChoreDriver>(minion, entity, failures);
			ChoreConsumer consumer =
				RequireEnabled<ChoreConsumer>(minion, entity, failures);
			MinionBrain brain =
				RequireEnabled<MinionBrain>(minion, entity, failures);
			RequireEnabled<Sensors>(minion, entity, failures);

			ChoreConsumerState state = consumer?.consumerState;
			if (state == null)
				failures.Add($"{entity}: ChoreConsumer.consumerState missing");
			else
			{
				if (!ReferenceEquals(state.consumer, consumer))
					failures.Add(
						$"{entity}: consumerState.consumer binding mismatch");
				if (!ReferenceEquals(state.gameObject, minion))
					failures.Add(
						$"{entity}: consumerState.gameObject binding mismatch");
				if (!ReferenceEquals(state.choreDriver, driver))
					failures.Add(
						$"{entity}: consumerState.choreDriver binding mismatch");
				if (!ReferenceEquals(state.navigator, consumer?.navigator)
				    || state.navigator == null)
					failures.Add(
						$"{entity}: consumerState.navigator binding missing");
			}
			if (consumer != null
			    && !ReferenceEquals(consumer.choreDriver, driver))
				failures.Add(
					$"{entity}: ChoreConsumer.choreDriver binding mismatch");

			StateMachine.Instance driverStateMachine = driver?.GetSMI();
			if (driverStateMachine == null)
				failures.Add($"{entity}: ChoreDriver state machine missing");
			else if (!driverStateMachine.IsRunning())
				failures.Add(
					$"{entity}: ChoreDriver state machine is not running");

			if (brain != null)
			{
				int brainRegistrations =
					global::Components.Brains.Items.Count(
					candidate => ReferenceEquals(candidate, brain));
				if (brainRegistrations != 1)
					failures.Add(
						$"{entity}: Brain registry count="
						+ $"{brainRegistrations}, expected=1");
				if (BrainRunningField?.GetValue(brain) is not true)
					failures.Add(
						$"{entity}: MinionBrain native running flag is false or unavailable");
				if (BrainSuspendField == null)
					failures.Add(
						$"{entity}: MinionBrain native suspend flag is unavailable");
			}

			StateMachineController[] controllers =
				minion.GetComponents<StateMachineController>();
			if (controllers.Length == 0)
				failures.Add($"{entity}: no StateMachineController present");
			foreach (StateMachineController controller in controllers)
				if (controller == null || !controller.enabled)
					failures.Add(
						$"{entity}: StateMachineController disabled or missing");

			RequireDisabled<RemoteDuplicantPresenter>(
				minion, entity, failures);
			RequireDisabled<RemoteMotionPresenter>(
				minion, entity, failures);
			RequireDisabled<AnimStateSyncer>(
				minion, entity, failures);
			RequireDisabled<ClientReceiver_ChoreErrands>(
				minion, entity, failures);
			RequireDisabled<ClientReceiver_StatusItems>(
				minion, entity, failures);
			RequireDisabled<DuplicantStateSender>(
				minion, entity, failures);
			RequireDisabled<DuplicantChoreBroadcaster>(
				minion, entity, failures);
			RequireDisabled<StatusBroadcaster>(
				minion, entity, failures);

			if (initializer == null)
				return;
			try
			{
				if ((bool)ready.Invoke(initializer, null))
					return;
				failures.Add(
					$"{entity}: initializer readiness rejected; "
					+ $"{summary.Invoke(initializer, null)}");
			}
			catch (Exception exception)
			{
				Exception actual =
					exception is TargetInvocationException
						{ InnerException: not null } invocation
						? invocation.InnerException
						: exception;
				failures.Add(
					$"{entity}: readiness inspection threw "
					+ $"{actual.GetType().Name}: {actual.Message}");
			}
		}

		private static T RequireEnabled<T>(
			GameObject target,
			string entity,
			ICollection<string> failures)
			where T : Behaviour
		{
			T component = target.GetComponent<T>();
			if (component == null)
				failures.Add($"{entity}: native {typeof(T).Name} missing");
			else if (!component.enabled)
				failures.Add($"{entity}: native {typeof(T).Name} disabled");
			return component;
		}

		private static IEnumerable<GameObject>
			SceneLiveMinionCandidates()
		{
			var candidates = new HashSet<GameObject>();
			foreach (MinionIdentity identity in
			         UnityEngine.Object.FindObjectsByType<MinionIdentity>(
				         FindObjectsInactive.Include,
				         FindObjectsSortMode.None))
			{
				if (!IsSceneObject(identity?.gameObject))
					continue;
				KPrefabID prefab =
					identity.gameObject.GetComponent<KPrefabID>();
				if (prefab == null
				    || (prefab.HasTag(GameTags.BaseMinion)
				        && !prefab.HasTag(GameTags.Dead)))
					candidates.Add(identity.gameObject);
			}
			foreach (KPrefabID prefab in
			         UnityEngine.Object.FindObjectsByType<KPrefabID>(
				         FindObjectsInactive.Include,
				         FindObjectsSortMode.None))
				if (IsSceneObject(prefab?.gameObject)
				    && prefab.HasTag(GameTags.BaseMinion)
				    && !prefab.HasTag(GameTags.Dead))
					candidates.Add(prefab.gameObject);
			foreach (SaveLoadRoot root in
			         UnityEngine.Object.FindObjectsByType<SaveLoadRoot>(
				         FindObjectsInactive.Include,
				         FindObjectsSortMode.None))
			{
				if (!IsSceneObject(root?.gameObject))
					continue;
				KPrefabID prefab =
					root.gameObject.GetComponent<KPrefabID>();
				if ((prefab != null
				     && prefab.HasTag(GameTags.BaseMinion)
				     && !prefab.HasTag(GameTags.Dead))
				    || (prefab == null
				        && root.gameObject.GetComponent<MinionIdentity>()
				        != null))
					candidates.Add(root.gameObject);
			}
			return candidates;
		}

		private static bool IsSceneObject(GameObject target)
			=> target != null && target.scene.IsValid();

		private static void RequireDisabled<T>(
			GameObject target,
			string entity,
			ICollection<string> failures)
			where T : Behaviour
		{
			T component = target.GetComponent<T>();
			if (component != null && component.enabled)
				failures.Add(
					$"{entity}: legacy {typeof(T).Name} is enabled");
		}

		private static string Describe(GameObject target)
		{
			KPrefabID prefab = target.GetComponent<KPrefabID>();
			NetworkIdentity identity =
				target.GetComponent<NetworkIdentity>();
			return $"name={target.name};"
			       + $"prefab={prefab?.PrefabTag.ToString() ?? "<none>"};"
			       + $"instanceId="
			       + $"{prefab?.InstanceID ?? KPrefabID.InvalidInstanceID};"
			       + $"netId={identity?.NetId ?? 0}";
		}

		private static int StableNetId(GameObject target)
			=> target.GetComponent<NetworkIdentity>()?.NetId ?? 0;

		private static int StableInstanceId(GameObject target)
			=> target.GetComponent<KPrefabID>()?.InstanceID
			   ?? KPrefabID.InvalidInstanceID;
	}
}
