using System.Reflection;
using System.Linq;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ReflectionExecutionGraphTests
	{
		[UnitTest(name: "Scenario action chain: reflection graph follows real calls only",
			category: "StaticContract")]
		public static UnitTestResult ConnectedAndDisconnectedCallsAreDistinguished()
		{
			MethodInfo root = Method(nameof(ConnectedRoot), typeof(void));
			MethodInfo leaf = Method(nameof(ConnectedLeaf), typeof(void));
			MethodInfo disconnected = Method(nameof(Disconnected), typeof(void));
			if (!ReflectionExecutionGraph.Reaches(root, leaf))
				return UnitTestResult.Fail("transitive method call was not discovered");
			return ReflectionExecutionGraph.Reaches(root, disconnected)
				? UnitTestResult.Fail("disconnected method was treated as reachable")
				: UnitTestResult.Pass("reflection graph distinguishes connected methods");
		}

		[UnitTest(
			name: "Scenario action chain: type-bounded graph excludes dispatcher detours",
			category: "StaticContract")]
		public static UnitTestResult TypeBoundedTraversalStopsAtOwnerBoundary()
		{
			MethodInfo sameTypeRoot = Method(nameof(ConnectedRoot), typeof(void));
			MethodInfo sameTypeLeaf = Method(nameof(ConnectedLeaf), typeof(void));
			MethodInfo crossTypeRoot = Method(nameof(CrossTypeRoot), typeof(void));
			MethodInfo crossTypeLeaf = Method(nameof(CrossTypeLeaf), typeof(void));
			bool exact =
				ReflectionExecutionGraph.ReachesWithinType(
					sameTypeRoot, sameTypeLeaf)
				&& ReflectionExecutionGraph.Reaches(
					crossTypeRoot, crossTypeLeaf)
				&& !ReflectionExecutionGraph.ReachesWithinType(
					crossTypeRoot, crossTypeLeaf);
			return exact
				? UnitTestResult.Pass(
					"Type-bounded traversal retained owner helpers without following cross-layer dispatcher callbacks")
				: UnitTestResult.Fail(
					"Type-bounded traversal no longer isolates owner-local control flow");
		}

		[UnitTest(name: "Scenario action chain: reflection graph observes constructed types",
			category: "StaticContract")]
		public static UnitTestResult ConstructedTypesAreObserved()
		{
			return ReflectionExecutionGraph.ReachesType(
					Method(nameof(CreateMarker), typeof(GraphMarker)), typeof(GraphMarker))
				? UnitTestResult.Pass("constructed type is visible in the execution graph")
				: UnitTestResult.Fail("constructed type was not discovered");
		}

		[UnitTest(name: "Scenario action chain: real production PacketSender is recognized",
			category: "StaticContract")]
		public static UnitTestResult ProductionPacketSenderSymbolIsRecognized()
		{
			MethodInfo[] candidates = typeof(global::ONI_Together.Networking.PacketSender)
				.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
				.Where(method => method.Name == "SendToAllClients"
					&& method.ReturnType == typeof(void)
					&& HasExactParameters(
						method,
						typeof(global::ONI_Together.Networking.Packets.Architecture.IPacket),
						typeof(global::ONI_Together.Networking.PacketSendMode)))
				.OrderBy(method => method.MetadataToken)
				.ToArray();
			if (candidates.Length != 1)
				return UnitTestResult.Fail(
					$"Expected one exact PacketSender.SendToAllClients(IPacket, PacketSendMode) overload, found {candidates.Length}");
			MethodInfo sender = candidates[0];
			return ReflectionExecutionGraph.ReachesPacketSender(sender)
				? UnitTestResult.Pass("recognized ONI_Together.Networking.PacketSender")
				: UnitTestResult.Fail("real ONI_Together.Networking.PacketSender was rejected");
		}

		private static MethodInfo Method(string name, System.Type returnType)
		{
			MethodInfo[] candidates = typeof(ReflectionExecutionGraphTests)
				.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
				.Where(method => method.Name == name
					&& method.ReturnType == returnType
					&& method.GetParameters().Length == 0)
				.OrderBy(method => method.MetadataToken)
				.ToArray();
			if (candidates.Length != 1)
				throw new System.InvalidOperationException(
					$"Expected one exact {returnType.FullName} {name}() method, found {candidates.Length}");
			return candidates[0];
		}

		private static bool HasExactParameters(
			MethodInfo method,
			params System.Type[] expected)
		{
			ParameterInfo[] actual = method.GetParameters();
			return actual.Length == expected.Length
				&& actual.Select(parameter => parameter.ParameterType)
					.SequenceEqual(expected);
		}

		private static void ConnectedRoot() => ConnectedMiddle();
		private static void ConnectedMiddle() => ConnectedLeaf();
		private static void ConnectedLeaf() { }
		private static void Disconnected() { }
		private static void CrossTypeRoot() => GraphBridge.Forward();
		private static void CrossTypeLeaf() { }
		private static GraphMarker CreateMarker() => new();

		private static class GraphBridge
		{
			internal static void Forward() => CrossTypeLeaf();
		}

		private sealed class GraphMarker { }
	}
}
