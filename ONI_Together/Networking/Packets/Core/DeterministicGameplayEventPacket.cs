using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Core
{
	internal enum DeterministicGameplayEventKind : byte
	{
		AutoRocket = 1,
		ArtifactVictory = 2,
		EnterTemporalTear = 3,
		FindingMinnowVictory = 4,
		GeothermalFirstEmission = 5,
		GeothermalVictory = 6,
		LargeImpactorDestroyed = 7,
		ReachedDistantPlanet = 8,
		ThrivingVictory = 9,
		WarpDuplicant = 10,
		LargeImpactorRevealCompleted = 11,
		Unlock = 12,
		GravitasBathroomPopupCompleted = 13,
		MinnowPopupCompleted = 14,
		FocusTargetCompleted = 15,
		MinnowDiscover = 16,
		MinnowToggleDelivery = 17,
		FocusTargetStarted = 18,
	}

	public sealed class DeterministicGameplayEventPacket :
		IPacket, IDeterministicGameCommand
	{
		internal DeterministicGameplayEventKind Kind { get; private set; }
		internal int TargetNetId { get; private set; }
		internal string Text { get; private set; } = string.Empty;
		internal bool AllowsClientSubmission
			=> Kind == DeterministicGameplayEventKind.AutoRocket
			   || Kind == DeterministicGameplayEventKind.MinnowToggleDelivery;

		public void Serialize(BinaryWriter writer)
		{
			writer.Write((byte)Kind);
			writer.Write(TargetNetId);
			writer.Write(Text ?? string.Empty);
		}

		public void Deserialize(BinaryReader reader)
		{
			Kind = (DeterministicGameplayEventKind)reader.ReadByte();
			TargetNetId = reader.ReadInt32();
			Text = reader.ReadString();
			if (!Enum.IsDefined(typeof(DeterministicGameplayEventKind), Kind)
			    || TargetNetId < 0 || Text.Length > 256)
				throw new InvalidDataException("Invalid deterministic gameplay event");
		}

		public void OnDispatched()
		{
			if (!DeterministicSimulation.IsSimulating)
				return;
			switch (Kind)
			{
				case DeterministicGameplayEventKind.AutoRocket:
					RunAutoRocket();
					break;
				case DeterministicGameplayEventKind.WarpDuplicant:
					RunWarp();
					break;
				case DeterministicGameplayEventKind.LargeImpactorRevealCompleted:
					RunSequenceCompleted();
					break;
				case DeterministicGameplayEventKind.Unlock:
					Game.Instance.unlocks.Unlock(Text);
					break;
				case DeterministicGameplayEventKind.GravitasBathroomPopupCompleted:
					RunGravitasBathroomPopup();
					break;
				case DeterministicGameplayEventKind.MinnowPopupCompleted:
					RunMinnowPopup();
					break;
				case DeterministicGameplayEventKind.FocusTargetCompleted:
					RunFocusTargetCompleted();
					break;
				case DeterministicGameplayEventKind.MinnowDiscover:
				case DeterministicGameplayEventKind.MinnowToggleDelivery:
					RunMinnowInteraction();
					break;
				case DeterministicGameplayEventKind.FocusTargetStarted:
					RunFocusTargetStarted();
					break;
				default:
					RunSequence();
					break;
			}
		}

		internal static bool Submit(
			DeterministicGameplayEventKind kind, GameObject target = null,
			string text = null)
		{
			int netId = target == null ? 0 : RequireNetId(target);
			var packet = new DeterministicGameplayEventPacket
			{
				Kind = kind,
				TargetNetId = netId,
				Text = text ?? string.Empty,
			};
			if (MultiplayerSession.IsTransportHost)
				return DeterministicSimulation.ScheduleHostCommand(packet);
			return PacketSender.SendToHost(packet, PacketSendMode.ReliableImmediate);
		}

		private void RunAutoRocket()
		{
			if (!NetworkIdentityRegistry.TryGetComponent(TargetNetId, out LaunchPad pad))
				throw new InvalidOperationException("Auto-rocket launch pad is unavailable");
			AutoRocketUtility.StartAutoRocket(pad);
		}

		private void RunWarp()
		{
			if (!NetworkIdentityRegistry.TryGetComponent(TargetNetId, out WarpPortal portal))
				throw new InvalidOperationException("Warp portal is unavailable");
			WorkerBase worker = portal.worker;
			if (worker == null || worker.HasTag(GameTags.Dying)
			    || worker.HasTag(GameTags.Dead))
				return;
			WarpReceiver receiver = FindStableWarpReceiver(portal);
			if (receiver == null)
			{
				SaveGame.Instance.GetComponent<WorldGenSpawner>()
					.SpawnTag(WarpReceiverConfig.ID);
				receiver = FindStableWarpReceiver(portal);
			}
			if (receiver == null)
				throw new InvalidOperationException("Warp receiver is unavailable");
			DeterministicGameplayCoroutineScheduler.Start(
				RunWarpTask(portal, worker, receiver));
			if (DeterministicCommandContext.IssuedBySelf)
			{
				portal.StartCoroutine(RunWarpPresentation(receiver));
				if (SelectTool.Instance.selected ==
				    portal.GetComponent<KSelectable>())
					SelectTool.Instance.Select(null, skipSound: true);
			}
		}

		private static IEnumerator RunWarpTask(
			WarpPortal portal, WorkerBase worker,
			WarpReceiver receiver)
		{
			yield return null;
			if (portal == null || worker == null || receiver == null
			    || portal.worker != worker
			    || worker.HasTag(GameTags.Dying)
			    || worker.HasTag(GameTags.Dead))
				yield break;
			int sourceWorld = worker.GetMyWorldId();
			int destinationWorld = receiver.GetMyWorldId();
			if (destinationWorld == sourceWorld)
				yield break;
			worker.StopWork();
			receiver.ReceiveWarpedDuplicant(worker);
			ClusterManager.Instance.MigrateMinion(
				worker.GetComponent<MinionIdentity>(),
				destinationWorld, sourceWorld);
		}

		private static IEnumerator RunWarpPresentation(
			WarpReceiver receiver)
		{
			yield return null;
			if (receiver != null)
				GameUtil.FocusCameraOnWorld(
					receiver.GetMyWorldId(),
					Grid.CellToPos(Grid.PosToCell(receiver)));
		}

		private void RunSequenceCompleted()
		{
			if (!NetworkIdentityRegistry.TryGet(
				    TargetNetId, out NetworkIdentity identity))
				throw new InvalidOperationException(
					"Large impactor reveal target is unavailable");
			identity.Trigger(-467702038);
		}

		private void RunGravitasBathroomPopup()
		{
			if (!NetworkIdentityRegistry.TryGet(
				    TargetNetId, out NetworkIdentity identity))
				throw new InvalidOperationException(
					"Gravitas bathroom target is unavailable");
			GravitasBathroomStall.Instance smi =
				identity.gameObject.GetSMI<GravitasBathroomStall.Instance>();
			if (smi == null)
				throw new InvalidOperationException(
					"Gravitas bathroom state machine is unavailable");
			smi.sm.hasShownPopup.Set(true, smi);
			MethodInfo sequence = AccessTools.Method(
				typeof(GravitasBathroomStall.Instance), "Sequence");
			if (sequence == null)
				throw new InvalidOperationException(
					"Gravitas bathroom sequence is unavailable");
			var routine = (System.Collections.IEnumerator)sequence.Invoke(
				null, new object[] { smi });
			DeterministicGameplayCoroutineScheduler.Start(routine);
			smi.GoTo(smi.sm.complete);
		}

		private void RunMinnowPopup()
		{
			if (!NetworkIdentityRegistry.TryGet(
				    TargetNetId, out NetworkIdentity identity))
				throw new InvalidOperationException(
					"Minnow imperative target is unavailable");
			MinnowImperativePOIStates.Instance smi =
				identity.gameObject.GetSMI<
					MinnowImperativePOIStates.Instance>();
			MethodInfo callback = AccessTools.Method(
				typeof(MinnowImperativePOIStates.Instance),
				"OnCompletionPopupAcknowledged");
			if (smi == null || callback == null)
				throw new InvalidOperationException(
					"Minnow imperative completion callback is unavailable");
			callback.Invoke(smi, null);
		}

		private void RunFocusTargetCompleted()
		{
			if (!NetworkIdentityRegistry.TryGet(
				    TargetNetId, out NetworkIdentity identity))
				throw new InvalidOperationException(
					"Focus target is unavailable");
			Type callbackType = AccessTools.TypeByName(Text);
			if (!IsApprovedFocusCallback(callbackType, out string methodName))
				throw new InvalidOperationException(
					$"Unsupported focus completion callback {Text}");
			StateMachineController controller =
				identity.GetComponent<StateMachineController>();
			object target = controller?.GetSMI(callbackType);
			MethodInfo callback = AccessTools.Method(callbackType, methodName);
			if (target == null || callback == null)
				throw new InvalidOperationException(
					$"Focus completion target {callbackType.Name} is unavailable");
			callback.Invoke(target, null);
		}

		private void RunMinnowInteraction()
		{
			if (!NetworkIdentityRegistry.TryGet(
				    TargetNetId, out NetworkIdentity identity))
				throw new InvalidOperationException(
					"Minnow imperative target is unavailable");
			MinnowImperativePOIStates.Instance smi =
				identity.gameObject.GetSMI<MinnowImperativePOIStates.Instance>();
			if (smi == null)
				throw new InvalidOperationException(
					"Minnow imperative state machine is unavailable");
			if (Kind == DeterministicGameplayEventKind.MinnowDiscover)
			{
				if (!smi.sm.isCompleted.Get(smi))
					smi.sm.hasShownQuestPopup.Set(true, smi);
				return;
			}
			if (!smi.sm.hasShownQuestPopup.Get(smi)
			    || smi.sm.isCompleted.Get(smi))
				return;
			bool enabled = smi.sm.hasClickedSideScreen.Get(smi);
			smi.sm.hasClickedSideScreen.Set(!enabled, smi);
		}

		private void RunFocusTargetStarted()
		{
			if (!NetworkIdentityRegistry.TryGet(
				    TargetNetId, out NetworkIdentity identity))
				throw new InvalidOperationException(
					"Focus target is unavailable");
			Type callbackType = AccessTools.TypeByName(Text);
			if (!IsApprovedFocusStart(
				    callbackType, out string methodName))
				throw new InvalidOperationException(
					$"Unsupported FocusTarget start {Text}");
			StateMachineController controller =
				identity.GetComponent<StateMachineController>();
			object target = controller?.GetSMI(callbackType);
			MethodInfo method = AccessTools.Method(callbackType, methodName);
			if (target == null || method == null)
				throw new InvalidOperationException(
					$"FocusTarget start {callbackType.Name} is unavailable");
			object[] arguments = method.GetParameters().Length == 0
				? null
				: new object[] { null };
			method.Invoke(target, arguments);
		}

		internal static bool IsApprovedFocusStart(
			Type callbackType, out string methodName)
		{
			methodName = null;
			if (callbackType == typeof(MegaBrainTank.StatesInstance))
				methodName = "ShowEventCompleteUI";
			else if (callbackType == typeof(HijackedHeadquarters.Instance))
				methodName = "CompleteStory";
			else if (callbackType ==
			         typeof(GravitasCreatureManipulator.Instance))
				methodName = "UnlockMorphMode";
			else if (callbackType == typeof(LonelyMinionHouse.Instance))
				methodName = "PlayIntroSequence";
			return methodName != null;
		}

		internal static bool IsApprovedFocusCallback(
			Type callbackType, out string methodName)
		{
			methodName = null;
			if (callbackType == typeof(MegaBrainTank.StatesInstance))
				methodName = "OnCompleteStorySequence";
			else if (callbackType == typeof(HijackedHeadquarters.Instance)
			         || callbackType ==
			         typeof(GravitasCreatureManipulator.Instance))
				methodName = "OnStorySequenceComplete";
			else if (callbackType == typeof(LonelyMinionHouse.Instance))
				methodName = "OnIntroSequenceComplete";
			if (methodName != null)
				return true;
			for (Type type = callbackType; type != null; type = type.BaseType)
			{
				if (!type.IsGenericType)
					continue;
				Type generic = type.GetGenericTypeDefinition();
				if (generic.FullName?.StartsWith(
					    "Klei.AI.StoryTraitStateMachine`") != true)
					continue;
				methodName = "OnCompleteStorySequence";
				return true;
			}
			return false;
		}

		private void RunSequence()
		{
			string typeName = SequenceTypeName(Kind);
			Type type = AccessTools.TypeByName(typeName)
			            ?? throw new TypeLoadException(typeName);
			MethodInfo start = AccessTools.Method(type, "Start")
			                   ?? throw new MissingMethodException(typeName, "Start");
			ParameterInfo[] parameters = start.GetParameters();
			if (parameters.Length == 0)
			{
				start.Invoke(null, null);
				return;
			}
			object controller = ResolveController(parameters[0].ParameterType);
			start.Invoke(null, new[] { controller });
		}

		private object ResolveController(Type expected)
		{
			if (TargetNetId != 0
			    && NetworkIdentityRegistry.TryGet(TargetNetId, out NetworkIdentity identity)
			    && expected.IsInstanceOfType(identity))
				return identity;
			if (TargetNetId != 0
			    && NetworkIdentityRegistry.TryGet(TargetNetId, out identity))
			{
				object component = identity.GetComponent(expected);
				if (component != null)
					return component;
			}
			object tracker = SaveGame.Instance?.ColonyAchievementTracker;
			if (tracker != null && expected.IsInstanceOfType(tracker))
				return tracker;
			throw new InvalidOperationException(
				$"Gameplay event controller {expected.Name} is unavailable");
		}

		private static WarpReceiver FindStableWarpReceiver(WarpPortal portal)
		{
			return UnityEngine.Object.FindObjectsByType<WarpReceiver>(FindObjectsSortMode.None)
				.Where(receiver => receiver.GetMyWorldId() != portal.GetMyWorldId())
				.OrderBy(receiver => receiver.GetMyWorldId())
				.ThenBy(receiver => RequireNetId(receiver.gameObject))
				.FirstOrDefault();
		}

		private static int RequireNetId(GameObject target)
		{
			NetworkIdentity identity = target.GetComponent<NetworkIdentity>();
			if (identity == null || identity.NetId <= 0)
				throw new InvalidOperationException("Gameplay event target has no NetId");
			return identity.NetId;
		}

		private static string SequenceTypeName(DeterministicGameplayEventKind kind)
			=> kind switch
			{
				DeterministicGameplayEventKind.ArtifactVictory => "ArtifactSequence",
				DeterministicGameplayEventKind.EnterTemporalTear => "EnterTemporalTearSequence",
				DeterministicGameplayEventKind.FindingMinnowVictory => "FindingMinnowCompleteSequence",
				DeterministicGameplayEventKind.GeothermalFirstEmission => "GeothermalFirstEmissionSequence",
				DeterministicGameplayEventKind.GeothermalVictory => "GeothermalVictorySequence",
				DeterministicGameplayEventKind.LargeImpactorDestroyed => "LargeImpactorDestroyedSequence",
				DeterministicGameplayEventKind.ReachedDistantPlanet => "ReachedDistantPlanetSequence",
				DeterministicGameplayEventKind.ThrivingVictory => "ThrivingSequence",
				_ => throw new InvalidOperationException($"Unsupported gameplay event {kind}"),
			};
	}
}
