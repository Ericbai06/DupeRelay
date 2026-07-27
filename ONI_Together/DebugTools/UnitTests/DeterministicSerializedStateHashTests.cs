using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicSerializedStateHashTests
	{
		[UnitTest(name: "Deterministic state hash preserves ordered collection order", category: "Determinism")]
		public static UnitTestResult OrderedCollectionsChangeHashWhenReordered()
		{
			bool queue = Different(new Queue<int>(new[] { 1, 2, 3 }), new Queue<int>(new[] { 3, 2, 1 }));
			bool stack = Different(new Stack<int>(new[] { 1, 2, 3 }), new Stack<int>(new[] { 3, 2, 1 }));
			bool linked = Different(Linked(1, 2, 3), Linked(3, 2, 1));
			return queue && stack && linked
				? UnitTestResult.Pass("Queue, Stack, and LinkedList order contribute to deterministic state")
				: UnitTestResult.Fail("An ordered gameplay collection was canonicalized as unordered state");
		}

		[UnitTest(name: "Deterministic state hash canonicalizes unordered collections", category: "Determinism")]
		public static UnitTestResult UnorderedCollectionsIgnoreInsertionOrder()
		{
			var firstMap = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
			var secondMap = new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 };
			var firstSet = new HashSet<int> { 1, 2, 3 };
			var secondSet = new HashSet<int> { 3, 2, 1 };
			return Same(firstMap, secondMap) && Same(firstSet, secondSet)
				? UnitTestResult.Pass("Dictionary and HashSet insertion order is excluded from deterministic state")
				: UnitTestResult.Fail("An unordered gameplay collection depends on insertion order");
		}

		[UnitTest(name: "Deterministic state hash handles cycles and distinguishes gameplay fields", category: "Determinism")]
		public static UnitTestResult CyclesAreSafeAndFieldsRemainDistinct()
		{
			var cycle = new Node { Value = 7 };
			cycle.Next = cycle;
			byte[] first = Encode(cycle);
			byte[] second = Encode(cycle);
			return first.SequenceEqual(second)
			       && Different(new Pair { First = 1, Second = 2 }, new Pair { First = 2, Second = 1 })
				? UnitTestResult.Pass("Cycles terminate and distinct gameplay fields remain distinct")
				: UnitTestResult.Fail("Cycle handling is unstable or gameplay fields collide in the hash");
		}

		private static LinkedList<int> Linked(params int[] values) => new(values);
		private static bool Same(object left, object right) => Encode(left).SequenceEqual(Encode(right));
		private static bool Different(object left, object right) => !Same(left, right);

		private static byte[] Encode(object value)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
			DeterministicSerializedStateHash.WriteRootObject(writer, value);
			writer.Flush();
			return stream.ToArray();
		}

		private sealed class Node { public int Value; public Node Next; }
		private sealed class Pair { public int First; public int Second; }
	}
}
