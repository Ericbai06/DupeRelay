using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Scripts.Creatures
{
	internal class CreatureMultiplayerInitializer : KMonoBehaviour
	{
		[MyCmpGet] NetworkIdentity identity;
		[MyCmpGet] KPrefabID kpref;

		private bool HasInit = false;

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();
			base.OnSpawn();
			if (DeterministicSimulation.ControlsSimulation)
			{
				FinalizeInit();
				return;
			}
			StartCoroutine(WaitForSessionAndInit());
		}

		IEnumerator WaitForSessionAndInit()
		{
			yield return new WaitUntil(() => DeterministicSimulation.ControlsSimulation);
			FinalizeInit();
		}

		internal void FinalizeInit()
		{
			using var _ = Profiler.Scope();

			var go = gameObject;
			if (!kpref?.HasTag(GameTags.Creature) ?? false) return;
			if (kpref?.HasTag(GameTags.BaseMinion) ?? false) return;
			InitializeDeterministic(go);
			HasInit = true;
		}

		internal static bool ReconcileAll()
		{
			List<GameObject> creatures = global::Components.Brains.Items
				.Where(brain => brain != null
				                && brain.gameObject.HasTag(GameTags.Creature)
				                && !brain.gameObject.HasTag(GameTags.BaseMinion))
				.Select(brain => brain.gameObject)
				.OrderBy(StableNetId)
				.ToList();
			foreach (GameObject creature in creatures)
			{
				CreatureMultiplayerInitializer initializer =
					creature.GetComponent<CreatureMultiplayerInitializer>();
				if (initializer == null)
					return false;
				initializer.FinalizeInit();
				if (!initializer.IsDeterministicReady())
					return false;
			}
			return true;
		}

		private bool IsDeterministicReady()
			=> HasInit
			   && StableNetId() > 0
			   && IsRequiredEnabled<CreatureBrain>()
			   && IsRequiredEnabled<Sensors>()
			   && AllStateMachinesEnabled()
			   && IsDisabled<RemoteMotionPresenter>()
			   && IsDisabled<AnimStateSyncer>()
			   && IsDisabled<ClientReceiver_StatusItems>()
			   && IsDisabled<StatusBroadcaster>();

		private bool AllStateMachinesEnabled()
		{
			foreach (StateMachineController controller in
			         gameObject.GetComponents<StateMachineController>())
				if (controller != null && !controller.enabled) return false;
			return true;
		}

		private bool IsRequiredEnabled<T>() where T : Behaviour
			=> gameObject.TryGetComponent<T>(out var component)
			   && component.enabled;

		private bool IsDisabled<T>() where T : Behaviour
			=> !gameObject.TryGetComponent<T>(out var component) || !component.enabled;

		private int StableNetId()
			=> identity?.NetId
			   ?? gameObject.GetComponent<NetworkIdentity>()?.NetId
			   ?? 0;

		private static int StableNetId(GameObject target)
			=> target.GetComponent<NetworkIdentity>()?.NetId ?? 0;

		private static void InitializeDeterministic(GameObject go)
		{
			SetEnabled<CreatureBrain>(go, true);
			SetEnabled<Sensors>(go, true);
			foreach (StateMachineController controller in
			         go.GetComponents<StateMachineController>())
				if (controller != null) controller.enabled = true;
			SetEnabled<RemoteMotionPresenter>(go, false);
			SetEnabled<AnimStateSyncer>(go, false);
			SetEnabled<ClientReceiver_StatusItems>(go, false);
			SetEnabled<StatusBroadcaster>(go, false);
		}

		private static void SetEnabled<T>(GameObject go, bool enabled)
			where T : Behaviour
		{
			if (go.TryGetComponent<T>(out var component))
				component.enabled = enabled;
		}

	}
}
