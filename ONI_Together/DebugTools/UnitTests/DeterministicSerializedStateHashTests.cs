using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using UnityEngine;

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

		[UnitTest(name: "Deterministic state hash includes runtime fields in object enumerables", category: "Determinism")]
		public static UnitTestResult RuntimeEnumerableElementFieldsChangeHash()
		{
			var listFirst = new List<object> { new DerivedGameplayValue { Value = 1 } };
			var listSecond = new List<object> { new DerivedGameplayValue { Value = 2 } };
			IEnumerable<object> enumerableFirst = new[]
			{
				(object)new DerivedGameplayValue { Value = 3 }
			};
			IEnumerable<object> enumerableSecond = new[]
			{
				(object)new DerivedGameplayValue { Value = 4 }
			};
			return Different(listFirst, listSecond)
			       && Different(enumerableFirst, enumerableSecond)
				? UnitTestResult.Pass("Runtime object fields contribute to List<object> and IEnumerable<object> hashes")
				: UnitTestResult.Fail("Runtime-derived enumerable elements were serialized as empty object values");
		}

		[UnitTest(
			name: "Deterministic state hash preserves runtime-derived fields behind object and interface declarations",
			category: "Determinism")]
		public static UnitTestResult DirectRuntimeDerivedFieldsChangeHash()
		{
			var objectLeft = new RuntimeFieldContainer
			{
				ObjectValue = new RuntimeIntegerValue { Value = 11 }
			};
			var objectRight = new RuntimeFieldContainer
			{
				ObjectValue = new RuntimeStringValue { Value = "11" }
			};
			var interfaceLeft = new RuntimeFieldContainer
			{
				InterfaceValue = new RuntimeIntegerValue { Value = 12 }
			};
			var interfaceRight = new RuntimeFieldContainer
			{
				InterfaceValue = new RuntimeStringValue { Value = "12" }
			};
			return Different(objectLeft, objectRight) && Different(interfaceLeft, interfaceRight)
				? UnitTestResult.Pass(
					"Direct object and interface fields retain their runtime-derived state in deterministic hashes")
				: UnitTestResult.Fail(
					"Object or interface fields discarded runtime-derived state during deterministic hashing");
		}

		[UnitTest(
			name: "Deterministic state hash reaches deep leaves and still terminates cycles",
			category: "Determinism")]
		public static UnitTestResult DeepLeavesChangeHashAndCyclesTerminate()
		{
			DeepNode first = DeepChain(20, 1);
			DeepNode second = DeepChain(20, 2);
			var cycle = new DeepNode { Value = 3 };
			cycle.Next = cycle;
			byte[] firstCycle = Encode(cycle);
			byte[] secondCycle = Encode(cycle);
			return Different(first, second) && firstCycle.SequenceEqual(secondCycle)
				? UnitTestResult.Pass(
					"A deep leaf remains visible to the hash while cyclic graphs terminate deterministically")
				: UnitTestResult.Fail(
					"Deep state was truncated or cyclic state did not terminate deterministically");
		}

		[UnitTest(
			name: "Deterministic state hash captures entity hierarchy and component ordinals only",
			category: "Determinism")]
		public static UnitTestResult EntityHashUsesGameplayHierarchyAndFiltersPeerLocalState()
		{
			GameObject root = new("DeterministicHashRoot");
			try
			{
				root.AddComponent<SaveLoadRoot>();
				NetworkIdentity identity = root.AddComponent<NetworkIdentity>();
				identity.NetId = 812_001;
				var first = root.AddComponent<GameplayHashProbe>();
				var second = root.AddComponent<GameplayHashProbe>();
				first.Value = 10;
				second.Value = 20;
				GameObject child = new("DeterministicHashChild");
				child.transform.SetParent(root.transform, false);
				child.AddComponent<GameplayHashProbe>().Value = 30;
				var peerLocal = root.AddComponent<PeerLocalHashProbe>();

				byte[] baseline = EncodeEntity(identity);
				peerLocal.Value = 91;
				identity.ExpectedDeterministicNetId = 901;
				bool ignoredPeerLocal = baseline.SequenceEqual(EncodeEntity(identity));
				second.Value = 21;
				bool changedGameplay = !baseline.SequenceEqual(EncodeEntity(identity));
				second.Value = 20;
				(first.Value, second.Value) = (second.Value, first.Value);
				bool componentOrdinalMatters = !baseline.SequenceEqual(EncodeEntity(identity));
				(first.Value, second.Value) = (second.Value, first.Value);
				GameObject branch = new("DeterministicHashBranch");
				branch.transform.SetParent(root.transform, false);
				child.transform.SetParent(branch.transform, false);
				bool hierarchyMatters = !baseline.SequenceEqual(EncodeEntity(identity));

				return ignoredPeerLocal && changedGameplay && componentOrdinalMatters
				       && hierarchyMatters
					? UnitTestResult.Pass(
						"Entity hashes include gameplay hierarchy and same-type component slots while excluding peer-local state")
					: UnitTestResult.Fail(
						$"Entity hash filtering drifted: peer={ignoredPeerLocal}, gameplay={changedGameplay}, " +
						$"ordinal={componentOrdinalMatters}, hierarchy={hierarchyMatters}");
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(root);
			}
		}

		private static LinkedList<int> Linked(params int[] values) => new(values);
		private static DeepNode DeepChain(int depth, int leafValue)
		{
			var root = new DeepNode();
			DeepNode current = root;
			for (int index = 1; index < depth; index++)
			{
				current.Next = new DeepNode();
				current = current.Next;
			}
			current.Value = leafValue;
			return root;
		}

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

		private static byte[] EncodeEntity(NetworkIdentity identity)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
			DeterministicSerializedStateHash.Write(writer, new[] { identity });
			writer.Flush();
			return stream.ToArray();
		}

		private sealed class Node { public int Value; public Node Next; }
		private sealed class DeepNode { public int Value; public DeepNode Next; }
		private sealed class Pair { public int First; public int Second; }
		private sealed class RuntimeFieldContainer
		{
			public object ObjectValue;
			public IRuntimeValue InterfaceValue;
		}
		private interface IRuntimeValue { }
		private sealed class RuntimeIntegerValue : IRuntimeValue { public int Value; }
		private sealed class RuntimeStringValue : IRuntimeValue { public string Value; }
		private sealed class DerivedGameplayValue { public int Value; }
		private sealed class GameplayHashProbe : MonoBehaviour { public int Value; }
	}
}

namespace ONI_Together.Networking
{
	internal sealed class PeerLocalHashProbe : MonoBehaviour
	{
		public int Value;
	}
}
