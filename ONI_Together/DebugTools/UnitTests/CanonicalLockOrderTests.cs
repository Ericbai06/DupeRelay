#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class CanonicalLockOrderTests
	{
		private static readonly TimeSpan RendezvousTimeout =
			TimeSpan.FromSeconds(2);
		private static readonly TimeSpan CompletionTimeout =
			TimeSpan.FromSeconds(5);

		[UnitTest(
			name: "Canonical authority locks have one outer and two leaf layers",
			category: "Determinism")]
		internal static UnitTestResult
			CanonicalAuthorityLocksHaveOneOuterAndTwoLeafLayers()
		{
			Type orderOwner = typeof(ReliableSyncBacklog);
			Type scheduleOwner = typeof(DeterministicSimulation);
			Type coordinatorOwner = typeof(CanonicalJoinPointCoordinator);
			FieldInfo orderGate = Gate(
				orderOwner, "CanonicalOrderGate");
			FieldInfo scheduleGate = Gate(
				scheduleOwner, "CanonicalScheduleGate");
			FieldInfo coordinatorGate = Gate(
				coordinatorOwner, "Gate");
			if (orderGate == null
			    || scheduleGate == null
			    || coordinatorGate == null)
				return UnitTestResult.Fail(
					"Could not resolve the O/S/C canonical lock fields");

			var locks = new[]
			{
				new LockLayer("O", orderOwner, orderGate),
				new LockLayer("S", scheduleOwner, scheduleGate),
				new LockLayer("C", coordinatorOwner, coordinatorGate),
			};
			if (!locks.All(layer => layer.LockedRegions.Count > 0))
				return UnitTestResult.Fail(
					"One or more canonical lock fields no longer own a "
					+ "detectable Monitor protected region");

			var violations = new List<string>();
			FindLeafViolations(
				locks[1],
				locks,
				violations);
			FindLeafViolations(
				locks[2],
				locks,
				violations);

			return violations.Count == 0
				? UnitTestResult.Pass(
					"ReliableSyncBacklog remains the sole outer authority transaction; schedule and coordinator locks contain no transport, callback, teardown, or nested canonical lock edge")
				: UnitTestResult.Fail(
					"Canonical leaf-lock contract drifted: "
					+ string.Join(" | ", violations.Take(8)));
		}

		[UnitTest(
			name: "Coordinator lock is a callback-free canonical leaf",
			category: "Determinism")]
		internal static UnitTestResult
			CoordinatorLeafCannotCloseHistoricalCanonicalCycle()
		{
			Type orderOwner = typeof(ReliableSyncBacklog);
			Type scheduleOwner = typeof(DeterministicSimulation);
			Type coordinatorOwner = typeof(CanonicalJoinPointCoordinator);
			FieldInfo orderGate = Gate(orderOwner, "CanonicalOrderGate");
			FieldInfo scheduleGate = Gate(
				scheduleOwner, "CanonicalScheduleGate");
			FieldInfo coordinatorGate = Gate(coordinatorOwner, "Gate");
			if (orderGate == null
			    || scheduleGate == null
			    || coordinatorGate == null)
				return UnitTestResult.Fail(
					"Could not resolve the O/S/C canonical lock fields");

			var locks = new[]
			{
				new LockLayer("O", orderOwner, orderGate),
				new LockLayer("S", scheduleOwner, scheduleGate),
				new LockLayer("C", coordinatorOwner, coordinatorGate),
			};
			var violations = new List<string>();
			FindLeafViolations(locks[2], locks, violations);

			return violations.Count == 0
				? UnitTestResult.Pass(
					"Every coordinator Monitor region is a deterministic leaf: it reaches no O/S lock, delegate callback, or PacketSender transport")
				: UnitTestResult.Fail(
					"Coordinator leaf can recreate the historical C->S->O->C cycle or invoke an external effect: "
					+ string.Join(" | ", violations.Take(8)));
		}

		[UnitTest(
			name: "Canonical marker transition is atomic with subscription",
			category: "Determinism")]
		internal static UnitTestResult
			MarkerTransitionPrecedesQueuedSnapshotSubscription()
		{
			const ulong clientId = 9001;
			var plan = new CanonicalJoinPointPlan(
				generation: 71,
				cutTick: 120,
				cutSequence: 19,
				markerFrameOrdinal: 800,
				ProtocolCompatibility.CurrentProtocolVersion,
				gameBuild: 744825);
			var core = new CanonicalJoinPointCore(
				new CanonicalPostCutJournalLimits(
					maxEntries: 64,
					maxBytes: 4 * 1024 * 1024));
			if (core.ScheduleOrAttach(clientId, plan)
			    != CanonicalJoinPointAdmissionDecision.ScheduledNew)
				return UnitTestResult.Fail(
					"Could not prepare the pre-marker canonical core");

			object scheduleGate = GateValue(
				typeof(DeterministicSimulation), "CanonicalScheduleGate");
			object coordinatorGate = GateValue(
				typeof(CanonicalJoinPointCoordinator), "Gate");
			if (scheduleGate == null || coordinatorGate == null)
				return UnitTestResult.Fail(
					"Could not resolve leaf gates for callback ownership");

			using var markerEntered = new ManualResetEventSlim();
			using var subscriberQueued = new ManualResetEventSlim();
			var order = new List<string>();
			bool markerCallbackLeafFree = false;
			bool subscriptionCallbackLeafFree = false;
			CanonicalJoinPointIdentity subscribedIdentity = null;
			ReliableSyncBacklog.ClearAll();
			try
			{
				Task<bool> marker = Task.Run(() =>
					ReliableSyncBacklog.WithCanonicalOrderGate(() =>
					{
						markerEntered.Set();
						if (!subscriberQueued.Wait(RendezvousTimeout))
							return false;
						markerCallbackLeafFree =
							!Monitor.IsEntered(scheduleGate)
							&& !Monitor.IsEntered(coordinatorGate);
						order.Add("marker");
						var markerValue =
							new CanonicalJoinPointMarker(plan);
						return core.TryArmAfterMarkerPublished(markerValue)
						       && core.TryObserveMarker(markerValue)
						       && core.TryOpenPostCutJournal(
							       plan.Generation,
							       plan.CutTick,
							       plan.CutSequence)
						       && core.TryCompleteCapture(
							       plan.Generation,
							       Digest(3),
							       Digest(17),
							       out _);
					}));
				bool markerStarted = markerEntered.Wait(RendezvousTimeout);
				Task<bool> subscriber = Task.Run(() =>
				{
					subscriberQueued.Set();
					return ReliableSyncBacklog
						.TryBeginCanonicalSubscription(
							clientId,
							() =>
							{
								subscriptionCallbackLeafFree =
									!Monitor.IsEntered(scheduleGate)
									&& !Monitor.IsEntered(coordinatorGate);
								order.Add("subscription");
								return core.TrySnapshotPrefix(
									plan.Generation,
									core.LastFrameOrdinal,
									out CanonicalJoinPointSnapshot snapshot)
									? snapshot
									: null;
							},
							out subscribedIdentity);
				});
				bool completed;
				string taskFailure = string.Empty;
				try
				{
					completed = Task.WaitAll(
						new Task[] { marker, subscriber },
						CompletionTimeout);
				}
				catch (AggregateException exception)
				{
					completed = false;
					taskFailure = exception.Flatten().InnerExceptions
						.FirstOrDefault()?.GetType().Name
						?? "AggregateException";
				}
				bool exact =
					markerStarted
					&& completed
					&& marker.Status == TaskStatus.RanToCompletion
					&& subscriber.Status == TaskStatus.RanToCompletion
					&& marker.Result
					&& subscriber.Result
					&& markerCallbackLeafFree
					&& subscriptionCallbackLeafFree
					&& order.SequenceEqual(
						new[] { "marker", "subscription" })
					&& subscribedIdentity?.Plan == plan
					&& subscribedIdentity.MarkerFrameOrdinal
					== plan.MarkerFrameOrdinal
					&& ReliableSyncBacklog
						.CanonicalThroughFrameOrdinalForTests(clientId)
					== plan.MarkerFrameOrdinal;
				return exact
					? UnitTestResult.Pass(
						"The O transaction completed the marker transition before the queued subscription captured the exact marker prefix, with neither callback holding S or C")
					: UnitTestResult.Fail(
						$"Marker/subscription ordering drifted: started="
						+ $"{markerStarted},completed={completed},"
						+ $"marker={CompletedResult(marker)},"
						+ $"subscriber={CompletedResult(subscriber)},"
						+ $"leafFree={markerCallbackLeafFree}/"
						+ $"{subscriptionCallbackLeafFree},order="
						+ $"[{string.Join(",", order)}],identity="
						+ $"{subscribedIdentity?.Plan},through="
						+ $"{ReliableSyncBacklog
							.CanonicalThroughFrameOrdinalForTests(clientId)},"
						+ $"failure={taskFailure}");
			}
			finally
			{
				subscriberQueued.Set();
				ReliableSyncBacklog.ClearAll();
			}
		}

		private static string CompletedResult(Task<bool> task)
			=> task.Status == TaskStatus.RanToCompletion
				? task.Result.ToString()
				: task.Status.ToString();

		private static byte[] Digest(byte seed)
		{
			var digest = new byte[CanonicalJoinPointIdentity.Sha256Length];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = (byte)(seed + index);
			return digest;
		}

		private static void FindLeafViolations(
			LockLayer leaf,
			IReadOnlyList<LockLayer> locks,
			ICollection<string> violations)
		{
			foreach (LockedRegion region in leaf.LockedRegions)
			{
				var visited =
					new HashSet<(Module Module, int Token)>();
				foreach (MethodBase call in region.Calls)
				{
					if (violations.Count >= 64)
						return;
					TraceLeafCall(
						leaf,
						locks,
						call,
						visited,
						$"{Display(region.Method)}",
						violations);
				}
			}
		}

		private static void TraceLeafCall(
			LockLayer leaf,
			IReadOnlyList<LockLayer> locks,
			MethodBase method,
			ISet<(Module Module, int Token)> visited,
			string path,
			ICollection<string> violations)
		{
			if (method == null || violations.Count >= 64)
				return;
			string nextPath = $"{path}->{Display(method)}";
			if (IsDelegateInvoke(method))
			{
				violations.Add($"{leaf.Name}:callback:{nextPath}");
				return;
			}
			if (method.DeclaringType == typeof(PacketSender))
			{
				violations.Add($"{leaf.Name}:transport:{nextPath}");
				return;
			}
			foreach (LockLayer nested in locks)
			{
				if (ReferenceEquals(nested, leaf))
					continue;
				if (nested.LockedRegions.Any(
					    region => Same(region.Method, method)))
				{
					violations.Add(
						$"{leaf.Name}->{nested.Name}:{nextPath}");
					return;
				}
			}

			if (method.Module.Assembly
			    != typeof(CanonicalLockOrderTests).Assembly)
				return;
			if (!visited.Add((method.Module, method.MetadataToken)))
				return;
			foreach (MethodBase called in CalledMethods(method))
				TraceLeafCall(
					leaf,
					locks,
					called,
					visited,
					nextPath,
					violations);
		}

		private static IEnumerable<MethodBase> CalledMethods(
			MethodBase method)
			=> ReflectionExecutionGraph.ReadInstructions(method)
				.Where(instruction =>
					instruction.Code.OperandType
					== OperandType.InlineMethod)
				.Select(instruction => instruction.Operand)
				.OfType<MethodBase>();

		private static bool IsDelegateInvoke(MethodBase method)
			=> method.Name == "Invoke"
			   && method.DeclaringType != null
			   && typeof(MulticastDelegate).IsAssignableFrom(
				   method.DeclaringType);

		private static bool Same(MethodBase left, MethodBase right)
			=> left != null
			   && right != null
			   && left.Module == right.Module
			   && left.MetadataToken == right.MetadataToken;

		private static string Display(MethodBase method)
			=> $"{method.DeclaringType?.Name}.{method.Name}";

		private static FieldInfo Gate(Type owner, string name)
			=> owner.GetField(
				name,
				BindingFlags.Static | BindingFlags.NonPublic);

		private static object GateValue(Type owner, string name)
			=> Gate(owner, name)?.GetValue(null);

		private sealed class LockLayer
		{
			internal LockLayer(
				string name,
				Type owner,
				FieldInfo gate)
			{
				Name = name;
				Owner = owner;
				Gate = gate;
				LockedRegions = FindLockedRegions(owner);
			}

			internal string Name { get; }
			internal Type Owner { get; }
			internal FieldInfo Gate { get; }
			internal IReadOnlyList<LockedRegion> LockedRegions { get; }
		}

		private sealed class LockedRegion
		{
			internal LockedRegion(
				MethodBase method,
				IReadOnlyList<MethodBase> calls)
			{
				Method = method;
				Calls = calls;
			}

			internal MethodBase Method { get; }
			internal IReadOnlyList<MethodBase> Calls { get; }
		}

		private static IReadOnlyList<LockedRegion> FindLockedRegions(
			Type owner)
		{
			var result = new List<LockedRegion>();
			const BindingFlags flags =
				BindingFlags.Static
				| BindingFlags.Public
				| BindingFlags.NonPublic;
			IEnumerable<MethodBase> methods =
				owner.GetMethods(flags).Cast<MethodBase>()
					.Concat(owner.GetConstructors(flags));
			foreach (MethodBase method in methods)
			{
				MethodBody body = method.GetMethodBody();
				if (body == null)
					continue;
				IReadOnlyList<ReflectedIlInstruction> instructions =
					ReflectionExecutionGraph.ReadInstructions(method);
				foreach (ExceptionHandlingClause clause
				         in body.ExceptionHandlingClauses)
				{
					if (clause.Flags
					    != ExceptionHandlingClauseOptions.Finally)
						continue;
					bool enters = instructions.Any(
						instruction =>
							InRange(
								instruction.Offset,
								clause.TryOffset,
								clause.TryLength)
							&& IsMonitorCall(
								instruction, nameof(Monitor.Enter)));
					bool exits = instructions.Any(
						instruction =>
							InRange(
								instruction.Offset,
								clause.HandlerOffset,
								clause.HandlerLength)
							&& IsMonitorCall(
								instruction, nameof(Monitor.Exit)));
					if (!enters || !exits)
						continue;
					MethodBase[] calls = instructions
						.Where(instruction =>
							InRange(
								instruction.Offset,
								clause.TryOffset,
								clause.TryLength)
							&& instruction.Code.OperandType
							== OperandType.InlineMethod
							&& !IsMonitorCall(
								instruction, nameof(Monitor.Enter)))
						.Select(instruction => instruction.Operand)
						.OfType<MethodBase>()
						.ToArray();
					result.Add(new LockedRegion(method, calls));
				}
			}
			return result;
		}

		private static bool IsMonitorCall(
			ReflectedIlInstruction instruction,
			string name)
			=> instruction.Operand is MethodBase method
			   && method.DeclaringType == typeof(Monitor)
			   && method.Name == name;

		private static bool InRange(
			int offset, int start, int length)
			=> offset >= start && offset < start + length;
	}
}
#endif
