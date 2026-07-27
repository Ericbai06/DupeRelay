using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicGameplayCoroutineScheduler
	{
		private sealed class Task
		{
			internal ulong Sequence;
			internal ulong Step;
			internal ulong InitialStateHash;
			internal ulong SenderId;
			internal double DueTime;
			internal readonly Stack<IEnumerator> Stack = new();
			internal CustomYieldInstruction CustomWait;
			internal bool ContinuationRequested;
			internal bool LocalReadyReported;
			internal readonly HashSet<ulong> ReadyPeers = new();
			internal readonly Dictionary<ulong, long> RequiredPeers = new();
		}

		private static readonly List<Task> Tasks = new();
		private static readonly FieldInfo WaitSeconds =
			AccessTools.Field(typeof(WaitForSeconds), "m_Seconds");
		private static readonly PropertyInfo WaitRealtime =
			AccessTools.Property(typeof(WaitForSecondsRealtime), "waitTime");
		private static readonly FieldInfo WaitUntilPredicate =
			AccessTools.Field(typeof(WaitUntil), "m_Predicate");
		private static ulong _nextSequence = 1;
		[ThreadStatic] private static bool _advancing;

		internal static bool IsBusy => Tasks.Count != 0;
		internal static bool IsAdvancing => _advancing;

		internal static void RequireQuiescent(string operation)
		{
			if (IsBusy)
				throw new InvalidOperationException(
					$"Cannot {operation} while deterministic gameplay coroutines are active");
		}

		internal static void Start(IEnumerator routine)
		{
			if (routine == null)
				throw new ArgumentNullException(nameof(routine));
			var task = new Task
			{
				Sequence = _nextSequence++,
				DueTime = DeterministicSimulation.SimulationTime,
				InitialStateHash = InitialCapturedStateHash(routine),
				SenderId = DeterministicCommandContext.SenderId,
			};
			task.Stack.Push(routine);
			CaptureRequiredPeers(task);
			Tasks.Add(task);
			Tasks.Sort(Compare);
			Advance(task);
		}

		internal static void RunReady()
		{
			double now = DeterministicSimulation.SimulationTime;
			foreach (Task task in Tasks.ToArray())
			{
				if (task.DueTime > now || HoldCustomWait(task))
					continue;
				Advance(task);
			}
			Tasks.RemoveAll(task => task.Stack.Count == 0);
			Tasks.Sort(Compare);
		}

		internal static ulong StateHash()
		{
			ulong hash = 1469598103934665603UL;
			foreach (Task task in Tasks)
			{
				hash = Mix(hash, task.Sequence);
				hash = Mix(hash, task.Step);
				hash = Mix(hash, task.InitialStateHash);
				hash = Mix(hash, task.SenderId);
				hash = Mix(hash, unchecked((ulong)BitConverter.DoubleToInt64Bits(task.DueTime)));
				hash = Mix(hash, unchecked((uint)task.Stack.Count));
				foreach (IEnumerator routine in task.Stack)
				{
					hash = Mix(hash, StableNameHash(routine.GetType().FullName));
					hash = Mix(hash, StableReferenceHash(routine));
				}
				if (task.CustomWait != null)
				{
					hash = Mix(hash, StableNameHash(
						task.CustomWait.GetType().FullName));
				}
			}
			return hash == 0 ? 1UL : hash;
		}

		internal static void Reset()
		{
			foreach (Task task in Tasks)
				Dispose(task);
			Tasks.Clear();
			_nextSequence = 1;
		}

		internal static void Continue(ulong sequence)
		{
			Task task = Tasks.Find(candidate => candidate.Sequence == sequence)
			            ?? throw new InvalidOperationException(
				            $"Unknown deterministic coroutine {sequence}");
			if (task.CustomWait == null)
				throw new InvalidOperationException(
					$"Coroutine {sequence} is not waiting for a condition");
			task.CustomWait = null;
			task.ContinuationRequested = false;
			task.LocalReadyReported = false;
			task.ReadyPeers.Clear();
			task.DueTime = DeterministicSimulation.SimulationTime;
		}

		internal static bool AcceptReady(ulong peerId, ulong sequence)
		{
			Task task = Tasks.Find(candidate => candidate.Sequence == sequence);
			return peerId != 0 && task?.CustomWait != null
			       && task.ReadyPeers.Add(peerId);
		}

		private static void Advance(Task task)
		{
			task.CustomWait = null;
			task.ContinuationRequested = false;
			task.LocalReadyReported = false;
			task.ReadyPeers.Clear();
			while (task.Stack.Count > 0)
			{
				IEnumerator routine = task.Stack.Peek();
				task.Step++;
				if (!MoveNext(task, routine))
				{
					(routine as IDisposable)?.Dispose();
					task.Stack.Pop();
					continue;
				}
				object yielded = routine.Current;
				if (yielded is CustomYieldInstruction)
				{
					ApplyYield(task, yielded);
					return;
				}
				if (yielded is IEnumerator nested)
				{
					task.Stack.Push(nested);
					continue;
				}
				ApplyYield(task, yielded);
				return;
			}
		}

		private static bool MoveNext(Task task, IEnumerator routine)
		{
			if (_advancing)
				throw new InvalidOperationException(
					"Nested deterministic coroutine scheduler advance");
			_advancing = true;
			try
			{
				if (task.SenderId != 0)
				{
					using var commandScope =
						DeterministicCommandContext.Enter(task.SenderId);
					return routine.MoveNext();
				}
				return routine.MoveNext();
			}
			finally
			{
				_advancing = false;
			}
		}

		private static void ApplyYield(Task task, object yielded)
		{
			double now = DeterministicSimulation.SimulationTime;
			double tick = DeterministicSimulation.SimulationDeltaTime;
			if (yielded is WaitForSeconds wait)
				task.DueTime = now + ReadDelay(WaitSeconds, wait);
			else if (yielded is WaitForSecondsRealtime realtime)
				task.DueTime = now + ReadRealtimeDelay(realtime);
			else if (yielded is CustomYieldInstruction custom)
			{
				task.CustomWait = custom;
				task.DueTime = now + tick;
			}
			else
				task.DueTime = now + tick;
		}

		private static bool HoldCustomWait(Task task)
		{
			if (task.CustomWait == null)
				return false;
			if (RequiresAllPeersReady(task))
			{
				if (!task.CustomWait.keepWaiting && !task.LocalReadyReported)
					ReportLocalReady(task);
			}
			else if (MultiplayerSession.IsTransportHost
			         && !task.CustomWait.keepWaiting)
				task.ReadyPeers.Add(MultiplayerSession.HostUserID);
			if (MultiplayerSession.IsTransportHost
			    && ReadyToContinue(task)
			    && !task.ContinuationRequested)
			{
				task.ContinuationRequested = true;
				Packets.Core.DeterministicCoroutineContinuePacket.Submit(task.Sequence);
			}
			task.DueTime = DeterministicSimulation.SimulationTime
			               + DeterministicSimulation.SimulationDeltaTime;
			return true;
		}

		private static bool ReadyToContinue(Task task)
			=> RequiresAllPeersReady(task)
				? AllReadyPeersReported(task)
				: task.ReadyPeers.Contains(MultiplayerSession.HostUserID);

		private static bool RequiresAllPeersReady(Task task)
		{
			if (task.CustomWait is not WaitUntil
			    || WaitUntilPredicate?.GetValue(task.CustomWait)
				    is not Delegate predicate
			    || predicate.Target == null)
				return false;
			foreach (FieldInfo field in AccessTools.GetDeclaredFields(
				         predicate.Target.GetType()))
				if (field.Name.Contains("templateSpawned"))
					return true;
			return false;
		}

		private static void ReportLocalReady(Task task)
		{
			task.LocalReadyReported = true;
			if (MultiplayerSession.IsTransportHost)
			{
				task.ReadyPeers.Add(MultiplayerSession.HostUserID);
				return;
			}
			Packets.Core.DeterministicCoroutineReadyPacket.Submit(task.Sequence);
		}

		private static bool AllReadyPeersReported(Task task)
		{
			foreach (KeyValuePair<ulong, long> required in task.RequiredPeers)
			{
				ulong peerId = required.Key;
				MultiplayerPlayer player = MultiplayerSession.GetPlayer(peerId);
				if (peerId != MultiplayerSession.HostUserID
				    && (player == null || !player.IsConnected
				        || player.ConnectionGeneration != required.Value))
					continue;
				if (!task.ReadyPeers.Contains(peerId))
					return false;
			}
			return task.ReadyPeers.Contains(MultiplayerSession.HostUserID);
		}

		private static void CaptureRequiredPeers(Task task)
		{
			task.RequiredPeers.Add(MultiplayerSession.HostUserID, 0);
			foreach (MultiplayerPlayer player in
			         MultiplayerSession.ConnectedPlayers.Values)
				if (player.IsConnected && player.ProtocolVerified
				    && player.readyState ==
				    ONI_Together.Networking.States.ClientReadyState.Ready)
					task.RequiredPeers[player.PlayerId] =
						player.ConnectionGeneration;
		}

		private static double ReadDelay(FieldInfo field, object wait)
		{
			if (field == null)
				throw new MissingFieldException(wait.GetType().FullName, "wait duration");
			float delay = (float)field.GetValue(wait);
			if (delay < 0f || float.IsNaN(delay) || float.IsInfinity(delay))
				throw new InvalidOperationException("Invalid deterministic coroutine delay");
			return delay;
		}

		private static double ReadRealtimeDelay(WaitForSecondsRealtime wait)
		{
			if (WaitRealtime == null)
				throw new MissingMemberException(
					typeof(WaitForSecondsRealtime).FullName, "waitTime");
			float delay = (float)WaitRealtime.GetValue(wait);
			if (delay < 0f || float.IsNaN(delay) || float.IsInfinity(delay))
				throw new InvalidOperationException(
					"Invalid deterministic coroutine realtime delay");
			return delay;
		}

		private static void Dispose(Task task)
		{
			foreach (IEnumerator routine in task.Stack)
				(routine as IDisposable)?.Dispose();
			task.Stack.Clear();
		}

		private static int Compare(Task left, Task right)
		{
			int due = left.DueTime.CompareTo(right.DueTime);
			return due != 0 ? due : left.Sequence.CompareTo(right.Sequence);
		}

		private static ulong StableNameHash(string value)
		{
			ulong hash = 1469598103934665603UL;
			foreach (char character in value ?? string.Empty)
				hash = Mix(hash, character);
			return hash;
		}

		private static ulong StableReferenceHash(object value)
		{
			ulong hash = 1469598103934665603UL;
			FieldInfo[] fields = value.GetType().GetFields(
					BindingFlags.Instance | BindingFlags.Public
					| BindingFlags.NonPublic)
				.OrderBy(field => field.Name, StringComparer.Ordinal)
				.ToArray();
			foreach (FieldInfo field in fields)
			{
				object captured = field.GetValue(value);
				if (captured is not (Delegate or Component or GameObject))
					continue;
				hash = Mix(hash, StableNameHash(field.Name));
				hash = Mix(hash, StableReferenceValueHash(captured));
			}
			return hash;
		}

		private static ulong InitialCapturedStateHash(
			object value, int depth = 0)
		{
			ulong hash = StableNameHash(value?.GetType().FullName);
			if (value == null || depth >= 2)
				return hash;
			FieldInfo[] fields = value.GetType().GetFields(
					BindingFlags.Instance | BindingFlags.Public
					| BindingFlags.NonPublic)
				.OrderBy(field => field.Name, StringComparer.Ordinal)
				.ToArray();
			foreach (FieldInfo field in fields)
			{
				hash = Mix(hash, StableNameHash(field.Name));
				hash = Mix(hash, InitialValueHash(
					field.GetValue(value), depth));
			}
			return hash;
		}

		private static ulong InitialValueHash(object value, int depth)
		{
			if (value == null) return 0;
			if (value is string text) return StableNameHash(text);
			if (value is bool boolean) return boolean ? 1UL : 0UL;
			if (value is float single)
				return unchecked((uint)BitConverter.SingleToInt32Bits(single));
			if (value is double real)
				return unchecked((ulong)BitConverter.DoubleToInt64Bits(real));
			if (value is Enum enumeration)
				return unchecked((ulong)Convert.ToInt64(enumeration));
			if (value is sbyte or short or int or long)
				return unchecked((ulong)Convert.ToInt64(value));
			if (value is byte or ushort or uint or ulong or char)
				return Convert.ToUInt64(value);
			if (value is Delegate callback)
				return InitialDelegateHash(callback, depth);
			if (value is Component component)
				return ComponentHash(component);
			if (value is GameObject gameObject)
				return ComponentHash(
					gameObject.GetComponent<NetworkIdentity>());
			if (value is StateMachine.Instance stateMachine)
				return ComponentHash(
					stateMachine.gameObject.GetComponent<NetworkIdentity>());
			if (value is UnityEngine.Object unityObject)
				return StableNameHash(unityObject.GetType().FullName);
			if (value is IList list)
				return InitialListHash(list, depth + 1);
			return InitialCapturedStateHash(value, depth + 1);
		}

		private static ulong InitialListHash(IList list, int depth)
		{
			ulong hash = unchecked((uint)list.Count);
			foreach (object item in list)
				hash = Mix(hash, InitialValueHash(item, depth));
			return hash;
		}

		private static ulong StableReferenceValueHash(object value)
		{
			if (value is Delegate callback)
				return DelegateHash(callback);
			if (value is Component component)
				return ComponentHash(component);
			if (value is GameObject gameObject)
				return ComponentHash(gameObject.GetComponent<NetworkIdentity>());
			return 0;
		}

		private static ulong DelegateHash(Delegate callback)
		{
			ulong hash = StableNameHash(
				callback.Method.DeclaringType?.FullName);
			hash = Mix(hash, StableNameHash(callback.Method.Name));
			if (callback.Target is Component component)
				hash = Mix(hash, ComponentHash(component));
			return hash;
		}

		private static ulong InitialDelegateHash(
			Delegate callback, int depth)
		{
			ulong hash = DelegateHash(callback);
			object target = callback.Target;
			if (target == null || target is Component)
				return hash;
			if (target is StateMachine.Instance stateMachine)
				return Mix(hash, ComponentHash(
					stateMachine.gameObject.GetComponent<NetworkIdentity>()));
			return Mix(hash, InitialCapturedStateHash(
				target, depth + 1));
		}

		private static ulong ComponentHash(Component component)
		{
			if (component == null)
				return 0;
			NetworkIdentity identity =
				component.GetComponent<NetworkIdentity>();
			ulong hash = unchecked((uint)(identity?.NetId ?? 0));
			return Mix(hash, StableNameHash(component.GetType().FullName));
		}

		private static ulong Mix(ulong hash, ulong value)
			=> (hash ^ value) * 1099511628211UL;
	}
}
