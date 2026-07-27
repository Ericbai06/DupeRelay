using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicGameplayCoroutineRunner
	{
		internal static bool TrySchedule(MonoBehaviour owner, IEnumerator routine)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || !DeterministicGameplayObjectFilter.IsGameplayCoroutineOwner(owner))
				return false;
			return ScheduleGameplayRoutine(owner?.GetType().FullName, routine);
		}

		internal static bool TrySchedule(IEnumerator routine)
		{
			if (!DeterministicSimulation.ControlsSimulation)
				return false;
			MonoBehaviour owner = FindCapturedOwner(routine);
			if (owner != null)
				return TrySchedule(owner, routine);
			if (!DeterministicSimulation.IsSimulating)
				throw new InvalidOperationException(
					"Gameplay coroutine started outside the deterministic tick");
			return false;
		}

		private static bool ScheduleGameplayRoutine(string ownerName, IEnumerator routine)
		{
			if (DeterministicSimulation.IsBaselineFlushing)
				return true;
			if (routine == null)
				throw new InvalidOperationException(
					$"Gameplay coroutine on {ownerName} returned null");
			if (!DeterministicSimulation.IsSimulating)
				throw new InvalidOperationException(
					"Gameplay coroutine started outside the deterministic tick");
			DeterministicGameplayCoroutineScheduler.Start(routine);
			return true;
		}

		internal static bool TryScheduleNamed(
			MonoBehaviour owner, string methodName, object argument, bool hasArgument)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || !DeterministicGameplayObjectFilter.IsGameplayCoroutineOwner(owner))
				return false;
			if (DeterministicSimulation.IsBaselineFlushing)
				return true;
			MethodInfo method = ResolveNamedRoutine(owner.GetType(), methodName, argument, hasArgument);
			var routine = (IEnumerator)method.Invoke(
				owner, hasArgument ? new[] { argument } : Array.Empty<object>());
			return TrySchedule(owner, routine);
		}

		private static MethodInfo ResolveNamedRoutine(
			Type ownerType, string methodName, object argument, bool hasArgument)
		{
			MethodInfo[] candidates = EnumerateInstanceMethods(ownerType)
				.Where(method => method.Name == methodName
				                 && typeof(IEnumerator).IsAssignableFrom(method.ReturnType)
				                 && ParametersMatch(method, argument, hasArgument))
				.ToArray();
			if (candidates.Length != 1)
				throw new MissingMethodException(
					ownerType.FullName,
					$"{methodName} deterministic IEnumerator overload");
			return candidates[0];
		}

		private static IEnumerable<MethodInfo> EnumerateInstanceMethods(Type type)
		{
			for (Type current = type; current != null; current = current.BaseType)
				foreach (MethodInfo method in current.GetMethods(
					         BindingFlags.Instance | BindingFlags.Public
					         | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
					yield return method;
		}

		private static MonoBehaviour FindCapturedOwner(IEnumerator routine)
			=> routine?.GetType()
				.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
				.Select(field => field.GetValue(routine))
				.OfType<MonoBehaviour>()
				.FirstOrDefault();

		private static bool ParametersMatch(
			MethodInfo method, object argument, bool hasArgument)
		{
			ParameterInfo[] parameters = method.GetParameters();
			if (!hasArgument)
				return parameters.Length == 0;
			return parameters.Length == 1
			       && (argument != null
				       ? parameters[0].ParameterType.IsInstanceOfType(argument)
				       : !parameters[0].ParameterType.IsValueType
				         || Nullable.GetUnderlyingType(parameters[0].ParameterType) != null);
		}
	}
}
