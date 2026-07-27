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

namespace ONI_Together.Scripts.Duplicants
{
	internal class MinionMultiplayerInitializer : KMonoBehaviour
	{
		[MyCmpGet] NetworkIdentity identity;
		[MyCmpGet] KPrefabID kpref;

		private bool HasInit = false;
#if DEBUG
		internal bool IsInitialized => HasInit;
#endif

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
			if (!kpref?.HasTag(GameTags.BaseMinion) ?? false) return;
#if DEBUG
			int componentCount = go.GetComponents<Component>().Length;
			NetworkIdentity originalIdentity = go.GetComponent<NetworkIdentity>();
			IFaultInputMutation fault = ProductionFaultInputGates.DestroyedMinionObject(ref go);
			if (fault.Applied)
			{
				bool attachmentRejected = go == null
					|| go.GetComponents<Component>().Length == componentCount
					&& go.GetComponent<NetworkIdentity>() == originalIdentity;
				FaultInjectionUnitySeams.EmitReceipt(fault, attachmentRejected, this);
				return;
			}
			FaultInjectionUnitySeams.EmitReceipt(fault, runtimeTarget: this);
#endif

			InitializeDeterministic(go);
			HasInit = true;
		}

		internal static bool ReconcileAll()
		{
			List<GameObject> minions = global::Components.LiveMinionIdentities.Items
				.Where(identity => identity != null)
				.Select(identity => identity.gameObject)
				.OrderBy(StableNetId)
				.ToList();
			foreach (GameObject minion in minions)
			{
				MinionMultiplayerInitializer initializer =
					minion.GetComponent<MinionMultiplayerInitializer>();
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
			   && IsRequiredEnabled<ChoreDriver>()
			   && IsRequiredEnabled<ChoreConsumer>()
			   && IsRequiredEnabled<MinionBrain>()
			   && IsRequiredEnabled<Sensors>()
			   && AllStateMachinesEnabled()
			   && IsDisabled<RemoteDuplicantPresenter>()
			   && IsDisabled<RemoteMotionPresenter>()
			   && IsDisabled<AnimStateSyncer>()
			   && IsDisabled<ClientReceiver_ChoreErrands>()
			   && IsDisabled<ClientReceiver_StatusItems>()
			   && IsDisabled<DuplicantStateSender>()
			   && IsDisabled<DuplicantChoreBroadcaster>()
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
			SetEnabled<ChoreDriver>(go, true);
			SetEnabled<ChoreConsumer>(go, true);
			SetEnabled<MinionBrain>(go, true);
			SetEnabled<Sensors>(go, true);
			foreach (StateMachineController controller in
			         go.GetComponents<StateMachineController>())
				if (controller != null) controller.enabled = true;
			SetEnabled<RemoteDuplicantPresenter>(go, false);
			SetEnabled<RemoteMotionPresenter>(go, false);
			SetEnabled<AnimStateSyncer>(go, false);
			SetEnabled<ClientReceiver_ChoreErrands>(go, false);
			SetEnabled<ClientReceiver_StatusItems>(go, false);
			SetEnabled<DuplicantStateSender>(go, false);
			SetEnabled<DuplicantChoreBroadcaster>(go, false);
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
