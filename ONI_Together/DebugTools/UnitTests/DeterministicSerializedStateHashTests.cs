using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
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

		[UnitTest(
			name: "Deterministic state hash is independent of equivalent reference sharing",
			category: "Determinism")]
		public static UnitTestResult EquivalentReferenceSharingIsCanonical()
		{
			var leaf = new DerivedGameplayValue { Value = 17 };
			var shared = new SharedValueContainer { First = leaf, Second = leaf };
			var copied = new SharedValueContainer
			{
				First = new DerivedGameplayValue { Value = 17 },
				Second = new DerivedGameplayValue { Value = 17 },
			};
			var changed = new SharedValueContainer
			{
				First = new DerivedGameplayValue { Value = 17 },
				Second = new DerivedGameplayValue { Value = 18 },
			};
			return Same(shared, copied) && Different(shared, changed)
				? UnitTestResult.Pass(
					"Equivalent shared and copied graphs hash identically while leaf mutations remain visible")
				: UnitTestResult.Fail(
					"Merkle state hashing depends on peer-local reference sharing or hid a leaf mutation");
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
			name: "Deterministic state hash rejects runaway object graphs before stack overflow",
			category: "Determinism")]
		public static UnitTestResult RunawayGraphsFailBeforeStackOverflow()
		{
			try
			{
				Encode(DeepChain(256, 1));
				return UnitTestResult.Fail(
					"An unbounded gameplay object graph was accepted");
			}
			catch (InvalidOperationException error)
			{
				return error.Message.Contains("traversal exceeded")
					? UnitTestResult.Pass(
						"Runaway gameplay graphs fail with a bounded diagnostic")
					: UnitTestResult.Fail(
						$"Runaway graph failed without the traversal diagnostic: {error.Message}");
			}
		}

		[UnitTest(
			name: "Deterministic state hash excludes peer-local native handles",
			category: "Determinism")]
		public static UnitTestResult NativeHandlesAreExcluded()
		{
			var first = new NativeHandleContainer
			{
				Value = 17,
				Handle = new IntPtr(1),
				UnsignedHandle = new UIntPtr(2)
			};
			var second = new NativeHandleContainer
			{
				Value = 17,
				Handle = new IntPtr(3),
				UnsignedHandle = new UIntPtr(4)
			};
			return Same(first, second)
				? UnitTestResult.Pass(
					"Native process handles are excluded from cross-peer state")
				: UnitTestResult.Fail(
					"Peer-local native addresses contributed to deterministic state");
		}

		[UnitTest(
			name: "Deterministic state hash excludes runtime state-machine instances",
			category: "Determinism")]
		public static UnitTestResult RuntimeStateMachineInstancesAreExcluded()
		{
			FieldInfo monitorField = typeof(Pickupable).GetField(
				"fetchable_monitor",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo statusGroupField = typeof(KSelectable).GetField(
				"statusItemGroup",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo schedulerField = typeof(Tinkerable).GetField(
				"updateHandle",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo preconditionsField = typeof(ChoreConsumer).GetField(
				"behaviourPreconditions",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo choreTableField = typeof(ChoreConsumer).GetField(
				"choreTableInstance",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo preconditionSnapshotField = typeof(ChoreConsumer).GetField(
				"lastSuccessfulPreconditionSnapshot",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo currentPreconditionSnapshotField = typeof(ChoreConsumer).GetField(
				"preconditionSnapshot",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo navGridField = typeof(Navigator).GetField(
				"<NavGrid>k__BackingField",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo pathGridField = typeof(Navigator).GetField(
				"<PathGrid>k__BackingField",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo choreField = typeof(ManuallySetRemoteWorkTargetComponent).GetField(
				"chore",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo stateMachineField = typeof(StandardWorker).GetField(
				"smi",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			return monitorField != null && statusGroupField != null && schedulerField != null
			       && preconditionsField != null && choreTableField != null
			       && preconditionSnapshotField != null && currentPreconditionSnapshotField != null
			       && navGridField != null && pathGridField != null
			       && choreField != null
			       && stateMachineField != null
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(monitorField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(statusGroupField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(schedulerField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(choreTableField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(navGridField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(pathGridField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(choreField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeType(stateMachineField.FieldType)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeField(preconditionsField)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeField(preconditionSnapshotField)
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeField(currentPreconditionSnapshotField)
				? UnitTestResult.Pass(
					"Runtime state-machine, UI status, scheduler, and chore-policy graphs are excluded from persisted gameplay state")
				: UnitTestResult.Fail(
					"A state-machine, UI status, scheduler, or chore-policy field would expand a peer-local runtime graph");
		}

		[UnitTest(
			name: "Deterministic state hash respects game save-file exclusions",
			category: "Determinism")]
		public static UnitTestResult SaveFileExclusionsAreRespected()
		{
			FieldInfo localBindingField = typeof(NetworkIdentity).GetField(
				"ExpectedDeterministicNetId",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			bool skippedTypes =
				DeterministicSerializedStateHash.IsSaveFileSerializationSkipped(typeof(KSelectable))
				&& DeterministicSerializedStateHash.IsSaveFileSerializationSkipped(typeof(OccupyArea))
				&& DeterministicSerializedStateHash.IsSaveFileSerializationSkipped(typeof(ChoreProvider));
			bool presentationType =
				DeterministicSerializedStateHash.IsPeerLocalRuntimeType(
					typeof(KBatchedAnimController))
				&& DeterministicSerializedStateHash.IsPeerLocalRuntimeType(
					typeof(KBatchedAnimTracker));
			bool trackedType =
				!DeterministicSerializedStateHash.IsSaveFileSerializationSkipped(typeof(Pickupable));
			bool skippedField = localBindingField != null
			                    && DeterministicSerializedStateHash.IsSaveFileSerializationSkipped(
				                    localBindingField);
			FieldInfo childInstanceId = Field(typeof(KPrefabID), "InstanceID");
			bool peerLocalChildIdentity = childInstanceId != null
			                              && DeterministicSerializedStateHash
				                              .IsPeerLocalRuntimeField(childInstanceId);
			return skippedTypes && presentationType && trackedType && skippedField
			       && peerLocalChildIdentity
				? UnitTestResult.Pass(
					"Save exclusions and presentation-component boundaries are honored")
				: UnitTestResult.Fail(
					$"Save exclusion drifted: types={skippedTypes}, presentation={presentationType}, "
					+ $"tracked={trackedType}, field={skippedField}, "
					+ $"childIdentity={peerLocalChildIdentity}");
		}

		[UnitTest(
			name: "Deterministic state hash follows the owning game serialization template",
			category: "Determinism")]
		public static UnitTestResult GameSerializationTemplateOwnsFieldSelection()
		{
			FieldInfo colliderHandle = Field(
				typeof(KCollider2D), "movementStateChangedHandlerId");
			FieldInfo pickupRuntime = Field(typeof(Pickupable), "isReachable");
			FieldInfo pickupState = Field(typeof(Pickupable), "deleteOffGrid");
			FieldInfo uprootLabel = Field(typeof(Uprootable), "buttonLabel");
			FieldInfo uprootState = Field(typeof(Uprootable), "isMarkedForUproot");
			FieldInfo temperature = Field(typeof(PrimaryElement), "_Temperature");
			FieldInfo diseaseCount = Field(typeof(PrimaryElement), "diseaseCount");
			PropertyInfo units = typeof(PrimaryElement).GetProperty(
				"Units",
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			bool exact = colliderHandle != null && pickupRuntime != null
			             && pickupState != null && uprootLabel != null
			             && uprootState != null && temperature != null
			             && diseaseCount != null && units != null
			             && !DeterministicSerializedStateHash.IsGameSerializedField(
				             typeof(KBoxCollider2D), colliderHandle)
			             && !DeterministicSerializedStateHash.IsGameSerializedField(
				             typeof(Pickupable), pickupRuntime)
			             && DeterministicSerializedStateHash.IsGameSerializedField(
				             typeof(Pickupable), pickupState)
			             && !DeterministicSerializedStateHash.IsGameSerializedField(
				             typeof(Uprootable), uprootLabel)
			             && DeterministicSerializedStateHash.IsGameSerializedField(
				             typeof(Uprootable), uprootState)
			             && DeterministicSerializedStateHash.IsGameSerializedField(
				             typeof(PrimaryElement), temperature)
			             && DeterministicSerializedStateHash.IsGameSerializedField(
				             typeof(PrimaryElement), diseaseCount);
			exact = exact
			        && DeterministicSerializedStateHash.IsGameSerializedProperty(
				        typeof(PrimaryElement), units);
			return exact
				? UnitTestResult.Pass(
					"Gameplay hashes include persisted state and exclude runtime handles, cache flags, and localized presentation fields")
				: UnitTestResult.Fail(
					"Gameplay hash field selection drifted from the game serialization template");
		}

		[UnitTest(
			name: "Deterministic state hash canonicalizes resolved resource references",
			category: "Determinism")]
		public static UnitTestResult ResolvedResourceReferencesUseStableIdentity()
		{
			string stored = DeterministicSerializedStateHash
				.SelectResourceReferenceIdentity(
					"Root.Accessories.hair_001", null, null);
			string resolvedGuid = DeterministicSerializedStateHash
				.SelectResourceReferenceIdentity(
					null, "Root.Accessories.hair_001", "hair_001");
			string resolvedId = DeterministicSerializedStateHash
				.SelectResourceReferenceIdentity(
					null, null, "Root.Accessories.hair_001");
			string missing = DeterministicSerializedStateHash
				.SelectResourceReferenceIdentity(null, "", " ");
			return stored == resolvedGuid && stored == resolvedId && missing == null
				? UnitTestResult.Pass(
					"Serialized and resolved ResourceRef forms share one stable resource identity")
				: UnitTestResult.Fail(
					"ResourceRef identity depends on peer-local cache representation");
		}

		[UnitTest(
			name: "Deterministic state hash excludes localized clothing labels but preserves outfit modifiers",
			category: "Determinism")]
		public static UnitTestResult ClothingLabelsArePresentationOnly()
		{
			var chinese = new ClothingWearer.ClothingInfo(
				"保暖背心", 7, 0.0025f, -1.25f);
			var english = new ClothingWearer.ClothingInfo(
				"Warm Vest", 7, 0.0025f, -1.25f);
			var changedDecor = new ClothingWearer.ClothingInfo(
				"Warm Vest", 8, 0.0025f, -1.25f);
			var changedConductivity = new ClothingWearer.ClothingInfo(
				"Warm Vest", 7, 0.008f, -1.25f);
			var changedHomeostasis = new ClothingWearer.ClothingInfo(
				"Warm Vest", 7, 0.0025f, 0f);
			FieldInfo label = Field(
				typeof(ClothingWearer.ClothingInfo), "name");
			return label != null
			       && DeterministicSerializedStateHash.IsPeerLocalRuntimeField(label)
			       && Same(chinese, english)
			       && Different(chinese, changedDecor)
			       && Different(chinese, changedConductivity)
			       && Different(chinese, changedHomeostasis)
				? UnitTestResult.Pass(
					"Localized clothing labels are ignored while every gameplay modifier remains hashed")
				: UnitTestResult.Fail(
					"Clothing hashing either includes presentation text or drops a gameplay modifier");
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
				byte[] baselineDigest;
				using (SHA256 sha = SHA256.Create())
					baselineDigest = sha.ComputeHash(baseline);
				IReadOnlyDictionary<int, byte[]> diagnostic =
					DeterministicSerializedStateHash.CaptureEntityHashes(
						new[] { identity });
				DeterministicSerializedStateHash.EntityHashDiagnostic details =
					DeterministicSerializedStateHash.CaptureEntityDiagnostic(identity);
				DeterministicSerializedStateHash.ComponentHashDiagnostic secondDetails =
					details.Components.Single(component =>
						component.TypeName == typeof(GameplayHashProbe).FullName
						&& component.Ordinal == 1);
				byte[] secondValueHash = secondDetails.Fields.Single(field =>
					field.Name.EndsWith(".Value", StringComparison.Ordinal)).Hash;
				bool diagnosticMatches =
					diagnostic.TryGetValue(identity.NetId, out byte[] diagnosticHash)
					&& baselineDigest.SequenceEqual(diagnosticHash);
				peerLocal.Value = 91;
				identity.ExpectedDeterministicNetId = 901;
				bool ignoredPeerLocal = baseline.SequenceEqual(EncodeEntity(identity));
				second.Value = 21;
				bool changedGameplay = !baseline.SequenceEqual(EncodeEntity(identity));
				bool diagnosticChanged =
					!diagnosticHash.SequenceEqual(
						DeterministicSerializedStateHash.CaptureEntityHashes(
							new[] { identity })[identity.NetId]);
				DeterministicSerializedStateHash.ComponentHashDiagnostic changedDetails =
					DeterministicSerializedStateHash.CaptureEntityDiagnostic(identity)
						.Components.Single(component =>
							component.TypeName == typeof(GameplayHashProbe).FullName
							&& component.Ordinal == 1);
				bool fieldDiagnosticChanged = !secondValueHash.SequenceEqual(
					changedDetails.Fields.Single(field =>
						field.Name.EndsWith(".Value", StringComparison.Ordinal)).Hash);
				second.Value = 20;
				(first.Value, second.Value) = (second.Value, first.Value);
				bool componentOrdinalMatters = !baseline.SequenceEqual(EncodeEntity(identity));
				(first.Value, second.Value) = (second.Value, first.Value);
				GameObject branch = new("DeterministicHashBranch");
				branch.transform.SetParent(root.transform, false);
				child.transform.SetParent(branch.transform, false);
				bool hierarchyMatters = !baseline.SequenceEqual(EncodeEntity(identity));

				return diagnosticMatches && diagnosticChanged && fieldDiagnosticChanged
				       && ignoredPeerLocal && changedGameplay && componentOrdinalMatters
				       && hierarchyMatters
					? UnitTestResult.Pass(
						"Entity hashes include gameplay hierarchy and same-type component slots while excluding peer-local state")
					: UnitTestResult.Fail(
						$"Entity hash filtering drifted: diagnostic={diagnosticMatches}/{diagnosticChanged}/"
						+ $"{fieldDiagnosticChanged}, "
						+ $"peer={ignoredPeerLocal}, gameplay={changedGameplay}, "
						+ $"ordinal={componentOrdinalMatters}, hierarchy={hierarchyMatters}");
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(root);
			}
		}

		[UnitTest(
			name: "Deterministic state hash encodes Unity objects without prefab identity",
			category: "Determinism")]
		public static UnitTestResult UnityObjectsWithoutPrefabIdentityAreStable()
		{
			GameObject target = new("UnregisteredDeterministicHashTarget");
			try
			{
				var first = new UnityObjectContainer { Target = target };
				byte[] baseline = Encode(first);
				byte[] repeated = Encode(first);
				return DeterministicEntityRegistry.StablePrefabHash(target) == 0
				       && baseline.SequenceEqual(repeated)
					? UnitTestResult.Pass(
						"Unity objects without KPrefabID use a stable zero prefab hash")
					: UnitTestResult.Fail(
						"Unity object hashing requires an unavailable prefab identity");
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(target);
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
		private static FieldInfo Field(Type type, string name)
			=> type.GetField(
				name,
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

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
		private sealed class SharedValueContainer
		{
			public DerivedGameplayValue First;
			public DerivedGameplayValue Second;
		}
		private sealed class UnityObjectContainer { public GameObject Target; }
		private sealed class NativeHandleContainer
		{
			public int Value;
			public IntPtr Handle;
			public UIntPtr UnsignedHandle;
		}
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
