using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicWorldDamageTask
	{
		internal double DueTime { get; }
		internal ulong Sequence { get; }
		internal int SourceCell { get; }
		internal int DestinationCell { get; }
		internal int Offset { get; }
		internal SimHashes ElementHash { get; }
		internal ushort ElementIndex { get; }
		internal float Temperature { get; }

		internal DeterministicWorldDamageTask(
			double dueTime,
			ulong sequence,
			int sourceCell,
			int destinationCell,
			int offset,
			SimHashes elementHash,
			ushort elementIndex,
			float temperature)
		{
			DueTime = dueTime;
			Sequence = sequence;
			SourceCell = sourceCell;
			DestinationCell = destinationCell;
			Offset = offset;
			ElementHash = elementHash;
			ElementIndex = elementIndex;
			Temperature = temperature;
		}

		internal bool IsValid
			=> DueTime >= 0d && !double.IsNaN(DueTime) && !double.IsInfinity(DueTime)
			   && Sequence is > 0 and < ulong.MaxValue
			   && SourceCell >= 0 && DestinationCell >= 0
			   && !float.IsNaN(Temperature) && !float.IsInfinity(Temperature);
	}

	internal readonly struct DeterministicWorldDamageSuppression
	{
		internal int Cell { get; }
		internal float SpawnTime { get; }

		internal DeterministicWorldDamageSuppression(int cell, float spawnTime)
		{
			Cell = cell;
			SpawnTime = spawnTime;
		}

		internal bool IsValid
			=> Cell >= 0 && SpawnTime >= 0f
			   && !float.IsNaN(SpawnTime) && !float.IsInfinity(SpawnTime);
	}

	internal static class DeterministicWorldDamageScheduler
	{
		private static readonly List<DeterministicWorldDamageTask> Tasks = new();
		private static readonly FieldInfo WaitSeconds =
			AccessTools.Field(typeof(WaitForSeconds), "m_Seconds");
		private static readonly MethodInfo DelayedSpawn =
			AccessTools.Method(typeof(WorldDamage), "DelayedSpawnFX");
		private static readonly MethodInfo StartCoroutineMethod =
			AccessTools.Method(
				typeof(MonoBehaviour),
				nameof(MonoBehaviour.StartCoroutine),
				[typeof(IEnumerator)]);
		private static readonly FieldInfo SpawnTimesField =
			AccessTools.Field(typeof(WorldDamage), "spawnTimes");
		private static ulong _nextSequence = 1;

		internal static Coroutine Start(WorldDamage owner, IEnumerator routine)
		{
			if (DeterministicSimulation.IsBaselineFlushing)
			{
				(routine as IDisposable)?.Dispose();
				return null;
			}
			if (!DeterministicSimulation.IsSimulating)
				return (Coroutine)StartCoroutineMethod.Invoke(
					owner, new object[] { routine });
			if (!routine.MoveNext() || routine.Current is not WaitForSeconds wait)
				throw new InvalidOperationException("Unexpected WorldDamage coroutine shape");
			Tasks.Add(CreateTask(routine, ReadDelay(wait)));
			Tasks.Sort(Compare);
			(routine as IDisposable)?.Dispose();
			return null;
		}

		internal static void RunReady()
		{
			double now = DeterministicSimulation.SimulationTime;
			for (int index = 0; index < Tasks.Count;)
			{
				if (Tasks[index].DueTime > now)
				{
					index++;
					continue;
				}
				DeterministicWorldDamageTask task = Tasks[index];
				Tasks.RemoveAt(index);
				Run(task);
			}
		}

		internal static IReadOnlyList<DeterministicWorldDamageTask> Capture()
			=> Tasks.ToArray();

		internal static IReadOnlyList<DeterministicWorldDamageSuppression>
			CaptureSuppression()
		{
			if (WorldDamage.Instance == null)
				return Array.Empty<DeterministicWorldDamageSuppression>();
			Dictionary<int, float> values = SpawnTimes(WorldDamage.Instance);
			var result = new List<DeterministicWorldDamageSuppression>(values.Count);
			foreach (KeyValuePair<int, float> value in values)
				result.Add(new DeterministicWorldDamageSuppression(value.Key, value.Value));
			result.Sort((left, right) => left.Cell.CompareTo(right.Cell));
			return result;
		}

		internal static void Restore(
			IReadOnlyList<DeterministicWorldDamageTask> tasks)
		{
			Tasks.Clear();
			_nextSequence = 1;
			foreach (DeterministicWorldDamageTask task in tasks)
			{
				if (!task.IsValid)
					throw new InvalidOperationException("Invalid deterministic WorldDamage task");
				Tasks.Add(task);
				_nextSequence = Math.Max(_nextSequence, task.Sequence + 1);
			}
			Tasks.Sort(Compare);
		}

		internal static void RestoreSuppression(
			IReadOnlyList<DeterministicWorldDamageSuppression> entries)
		{
			if (entries.Count == 0 && WorldDamage.Instance == null)
				return;
			if (WorldDamage.Instance == null)
				throw new InvalidOperationException("WorldDamage suppression target is unavailable");
			Dictionary<int, float> values = SpawnTimes(WorldDamage.Instance);
			values.Clear();
			foreach (DeterministicWorldDamageSuppression entry in entries)
			{
				if (!entry.IsValid || values.ContainsKey(entry.Cell))
					throw new InvalidOperationException(
						"Invalid deterministic WorldDamage suppression state");
				values.Add(entry.Cell, entry.SpawnTime);
			}
		}

		internal static ulong StateHash()
		{
			ulong hash = 1469598103934665603UL;
			foreach (DeterministicWorldDamageTask task in Tasks)
			{
				hash = Mix(hash, unchecked((ulong)BitConverter.DoubleToInt64Bits(task.DueTime)));
				hash = Mix(hash, task.Sequence);
				hash = Mix(hash, unchecked((uint)task.SourceCell));
				hash = Mix(hash, unchecked((uint)task.DestinationCell));
				hash = Mix(hash, unchecked((uint)task.Offset));
				hash = Mix(hash, unchecked((uint)task.ElementHash));
				hash = Mix(hash, task.ElementIndex);
				hash = Mix(hash, unchecked((uint)BitConverter.SingleToInt32Bits(task.Temperature)));
			}
			foreach (DeterministicWorldDamageSuppression entry in CaptureSuppression())
			{
				hash = Mix(hash, unchecked((uint)entry.Cell));
				hash = Mix(hash, unchecked((uint)BitConverter.SingleToInt32Bits(entry.SpawnTime)));
			}
			return hash == 0 ? 1UL : hash;
		}

		internal static void Reset()
		{
			Tasks.Clear();
			_nextSequence = 1;
		}

		private static DeterministicWorldDamageTask CreateTask(
			IEnumerator routine, float delay)
		{
			Type type = routine.GetType();
			Element element = ReadField<Element>(type, routine, "elem");
			return new DeterministicWorldDamageTask(
				DeterministicSimulation.SimulationTime + delay,
				_nextSequence++,
				ReadField<int>(type, routine, "src_cell"),
				ReadField<int>(type, routine, "dest_cell"),
				ReadField<int>(type, routine, "offset"),
				element.id,
				ReadField<ushort>(type, routine, "idx"),
				ReadField<float>(type, routine, "temperature"));
		}

		private static T ReadField<T>(Type type, object instance, string name)
		{
			FieldInfo field = AccessTools.Field(type, name)
			                  ?? throw new MissingFieldException(type.FullName, name);
			return (T)field.GetValue(instance);
		}

		private static Dictionary<int, float> SpawnTimes(WorldDamage owner)
			=> (Dictionary<int, float>)SpawnTimesField.GetValue(owner);

		private static float ReadDelay(WaitForSeconds wait)
		{
			float delay = (float)WaitSeconds.GetValue(wait);
			if (delay < 0f || float.IsNaN(delay) || float.IsInfinity(delay))
				throw new InvalidOperationException("Invalid WorldDamage delay");
			return delay;
		}

		private static void Run(DeterministicWorldDamageTask task)
		{
			WorldDamage owner = WorldDamage.Instance;
			Element element = ElementLoader.FindElementByHash(task.ElementHash);
			if (owner == null || element == null)
				throw new InvalidOperationException("WorldDamage task target is unavailable");
			var routine = (IEnumerator)DelayedSpawn.Invoke(owner, new object[]
			{
				task.SourceCell, task.DestinationCell, task.Offset,
				element, task.ElementIndex, task.Temperature
			});
			Random.State state = Random.state;
			try
			{
				if (!routine.MoveNext())
					throw new InvalidOperationException("WorldDamage coroutine ended before delay");
			}
			finally
			{
				Random.state = state;
			}
			if (!routine.MoveNext())
				throw new InvalidOperationException("WorldDamage coroutine skipped gameplay work");
			(routine as IDisposable)?.Dispose();
		}

		private static int Compare(
			DeterministicWorldDamageTask left,
			DeterministicWorldDamageTask right)
		{
			int due = left.DueTime.CompareTo(right.DueTime);
			return due != 0 ? due : left.Sequence.CompareTo(right.Sequence);
		}

		private static ulong Mix(ulong hash, ulong value)
			=> (hash ^ value) * 1099511628211UL;
	}
}
