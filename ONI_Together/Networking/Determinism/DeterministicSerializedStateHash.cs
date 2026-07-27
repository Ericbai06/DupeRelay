using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicSerializedStateHash
	{
		internal static void Write(
			BinaryWriter writer, IEnumerable<NetworkIdentity> identities)
		{
			NetworkIdentity[] ordered = identities
				.Where(identity => identity.GetComponent<SaveLoadRoot>() != null)
				.OrderBy(identity => identity.NetId)
				.ToArray();
			writer.Write(ordered.Length);
			foreach (NetworkIdentity identity in ordered)
				WriteEntity(writer, identity);
		}

		internal static void WriteRootObject(BinaryWriter writer, object value)
		{
			writer.Write(value != null);
			if (value == null)
				return;
			Type type = value.GetType();
			writer.Write(type.FullName ?? type.Name);
			WriteComplexValue(writer, value, type, new List<object> { value });
		}

		private static void WriteEntity(BinaryWriter writer, NetworkIdentity identity)
		{
			SaveLoadRoot root = identity.GetComponent<SaveLoadRoot>();
			ComponentRecord[] components = root.GetComponentsInChildren<Component>(true)
					.Where(component =>
						component.GetComponentInParent<SaveLoadRoot>() == root)
					.Where(IsGameplayComponent)
					.Select(component => new ComponentRecord(
						component,
						CreateHierarchyPath(root.transform, component.transform),
						ComponentOrdinal(component)))
					.OrderBy(record => record.HierarchyPath, StringComparer.Ordinal)
					.ThenBy(record => record.TypeName, StringComparer.Ordinal)
					.ThenBy(record => record.Ordinal)
					.ToArray();
			writer.Write(identity.NetId);
			writer.Write(components.Length);
			foreach (ComponentRecord component in components)
				WriteComponent(writer, component);
		}

		private static bool IsGameplayComponent(Component component)
		{
			if (!DeterministicGameplayObjectFilter.IsGameplayComponent(component))
				return false;
			Type type = component.GetType();
			if (!typeof(MonoBehaviour).IsAssignableFrom(type))
				return false;
			return GetSerializableFields(type).Length > 0;
		}

		private static void WriteComponent(BinaryWriter writer, ComponentRecord record)
		{
			Component component = record.Component;
			Type type = component.GetType();
			FieldInfo[] fields = GetSerializableFields(type);
			writer.Write(record.HierarchyPath);
			writer.Write(type.FullName ?? type.Name);
			writer.Write(record.Ordinal);
			writer.Write(fields.Length);
			var path = new List<object> { component };
			foreach (FieldInfo field in fields)
			{
				writer.Write($"{field.DeclaringType?.FullName}.{field.Name}");
				WriteValue(writer, field.GetValue(component), field.FieldType, path);
			}
		}

		private static FieldInfo[] GetSerializableFields(Type type)
			=> GetSerializableFields(
				type,
				typeof(KMonoBehaviour).IsAssignableFrom(type)
					? typeof(KMonoBehaviour)
					: typeof(MonoBehaviour));

		private static FieldInfo[] GetSerializableFields(Type type, Type stopType)
		{
			var fields = new List<FieldInfo>();
			for (Type current = type;
			     current != null && current != stopType;
			     current = current.BaseType)
			{
				bool optIn = UsesOptInSerialization(current);
				fields.AddRange(current
					.GetFields(BindingFlags.Instance | BindingFlags.Public
					           | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
					.Where(field => IsSerializableField(field, optIn)));
			}
			return fields
				.OrderBy(field => field.DeclaringType?.FullName, StringComparer.Ordinal)
				.ThenBy(field => field.Name, StringComparer.Ordinal)
				.ToArray();
		}

		private static bool UsesOptInSerialization(Type type)
		{
			CustomAttributeData config = type.CustomAttributes.FirstOrDefault(attribute =>
				attribute.AttributeType.FullName == "KSerialization.SerializationConfig");
			return config != null && config.ConstructorArguments.Count == 1
			                      && Convert.ToInt32(config.ConstructorArguments[0].Value) == 1;
		}

		private static bool IsSerializableField(FieldInfo field, bool optIn)
		{
			if (field.IsStatic || field.IsNotSerialized
			    || typeof(Delegate).IsAssignableFrom(field.FieldType))
				return false;
			bool explicitlySerialized = HasAttribute(field, "KSerialization.Serialize");
			if (HasAttribute(field, "KSerialization.SkipSaveFileSerialization"))
				return false;
			return !optIn || explicitlySerialized;
		}

		private static bool HasAttribute(MemberInfo member, string fullName)
			=> member.CustomAttributes.Any(attribute =>
				attribute.AttributeType.FullName == fullName);

		private static void WriteValue(
			BinaryWriter writer, object value, Type declaredType,
			List<object> path)
		{
			Type effectiveType = value?.GetType() ?? declaredType;
			writer.Write(effectiveType.FullName ?? effectiveType.Name);
			if (value == null)
			{
				writer.Write((byte)0);
				return;
			}
			writer.Write((byte)1);
			if (TryWriteScalar(writer, value, effectiveType))
				return;
			if (value is UnityEngine.Object unityObject)
			{
				WriteUnityObject(writer, unityObject);
				return;
			}
			if (path.Any(item => ReferenceEquals(item, value)))
			{
				writer.Write((byte)0);
				return;
			}
			path.Add(value);
			WriteComplexValue(writer, value, effectiveType, path);
			path.RemoveAt(path.Count - 1);
		}

		private static bool TryWriteScalar(
			BinaryWriter writer, object value, Type declaredType)
		{
			Type type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
			if (type.IsEnum)
			{
				writer.Write(Convert.ToInt64(value));
				return true;
			}
			switch (Type.GetTypeCode(type))
			{
				case TypeCode.Boolean: writer.Write((bool)value); return true;
				case TypeCode.Byte: writer.Write((byte)value); return true;
				case TypeCode.SByte: writer.Write((sbyte)value); return true;
				case TypeCode.Int16: writer.Write((short)value); return true;
				case TypeCode.UInt16: writer.Write((ushort)value); return true;
				case TypeCode.Int32: writer.Write((int)value); return true;
				case TypeCode.UInt32: writer.Write((uint)value); return true;
				case TypeCode.Int64: writer.Write((long)value); return true;
				case TypeCode.UInt64: writer.Write((ulong)value); return true;
				case TypeCode.Char: writer.Write((char)value); return true;
				case TypeCode.String: writer.Write((string)value); return true;
				case TypeCode.Single: writer.Write(FloatBits((float)value)); return true;
				case TypeCode.Double: writer.Write(DoubleBits((double)value)); return true;
				case TypeCode.Decimal:
					foreach (int bit in decimal.GetBits((decimal)value)) writer.Write(bit);
					return true;
				case TypeCode.DateTime:
					writer.Write(((System.DateTime)value).ToBinary());
					return true;
				default: return false;
			}
		}

		private static void WriteComplexValue(
			BinaryWriter writer, object value, Type type,
			List<object> path)
		{
			if (value is IDictionary dictionary)
			{
				WriteDictionary(writer, dictionary, type, path);
				return;
			}
			if (value is IList list)
			{
				WriteList(writer, list, type, path);
				return;
			}
			if (value is IEnumerable set && IsSetType(value.GetType()))
			{
				WriteUnorderedEnumerable(writer, set, type, path);
				return;
			}
			if (value is IEnumerable enumerable)
			{
				WriteOrderedEnumerable(writer, enumerable, type, path);
				return;
			}
			WriteObjectFields(writer, value, type, path);
		}

		private static void WriteUnityObject(BinaryWriter writer, UnityEngine.Object value)
		{
			GameObject gameObject = value switch
			{
				GameObject target => target,
				Component component => component.gameObject,
				_ => null,
			};
			if (gameObject == null || gameObject.IsNullOrDestroyed())
			{
				writer.Write(0);
				return;
			}
			NetworkIdentity identity = gameObject.GetComponentInParent<NetworkIdentity>();
			writer.Write(identity?.NetId ?? 0);
			writer.Write(DeterministicEntityRegistry.StablePrefabHash(gameObject));
			writer.Write(gameObject.GetMyWorldId());
			writer.Write(Grid.PosToCell(gameObject.transform.position));
		}

		private static void WriteDictionary(
			BinaryWriter writer, IDictionary dictionary, Type type,
			List<object> path)
		{
			GetDictionaryTypes(type, out Type keyType, out Type valueType);
			var entries = new List<byte[]>();
			foreach (DictionaryEntry entry in dictionary)
				entries.Add(Encode(writer =>
				{
					WriteValue(writer, entry.Key, keyType, path);
					WriteValue(writer, entry.Value, valueType, path);
				}));
			WriteSortedRecords(writer, entries);
		}

		private static void WriteList(
			BinaryWriter writer, IList list, Type type,
			List<object> path)
		{
			Type itemType = type.IsArray
				? type.GetElementType()
				: type.IsGenericType ? type.GetGenericArguments()[0] : typeof(object);
			writer.Write(list.Count);
			foreach (object item in list)
				WriteValue(writer, item, itemType ?? typeof(object), path);
		}

		private static void WriteUnorderedEnumerable(
			BinaryWriter writer, IEnumerable enumerable, Type type,
			List<object> path)
		{
			Type itemType = GetEnumerableItemType(type);
			var records = new List<byte[]>();
			foreach (object item in enumerable)
				records.Add(Encode(itemWriter =>
					WriteValue(itemWriter, item, itemType, path)));
			WriteSortedRecords(writer, records);
		}

		private static void WriteOrderedEnumerable(
			BinaryWriter writer, IEnumerable enumerable, Type type,
			List<object> path)
		{
			Type itemType = GetEnumerableItemType(type);
			var items = enumerable.Cast<object>().ToArray();
			writer.Write(items.Length);
			foreach (object item in items)
				WriteValue(writer, item, itemType, path);
		}

		private static bool IsSetType(Type type)
			=> type.GetInterfaces()
				.Append(type)
				.Any(candidate => candidate.IsGenericType
				                  && candidate.GetGenericTypeDefinition() == typeof(ISet<>));

		private static Type GetEnumerableItemType(Type type)
			=> FindGenericContract(type, typeof(IEnumerable<>))
				?.GetGenericArguments()[0] ?? typeof(object);

		private static void GetDictionaryTypes(
			Type type, out Type keyType, out Type valueType)
		{
			Type contract = FindGenericContract(type, typeof(IDictionary<,>));
			Type[] arguments = contract?.GetGenericArguments();
			keyType = arguments?[0] ?? typeof(object);
			valueType = arguments?[1] ?? typeof(object);
		}

		private static Type FindGenericContract(Type type, Type genericDefinition)
			=> type.GetInterfaces()
				.Append(type)
				.FirstOrDefault(candidate => candidate.IsGenericType
				                             && candidate.GetGenericTypeDefinition()
				                             == genericDefinition);

		private static string CreateHierarchyPath(Transform root, Transform target)
		{
			var segments = new Stack<string>();
			for (Transform current = target; current != root; current = current.parent)
			{
				if (current == null)
					throw new InvalidOperationException(
						"Gameplay component is outside its SaveLoadRoot hierarchy");
				segments.Push(current.GetSiblingIndex().ToString("D6"));
			}
			return string.Join("/", segments);
		}

		private static int ComponentOrdinal(Component component)
		{
			Component[] siblings = component.gameObject.GetComponents(component.GetType());
			for (int index = 0; index < siblings.Length; index++)
				if (ReferenceEquals(siblings[index], component))
					return index;
			throw new InvalidOperationException(
				$"Component {component.GetType().FullName} is detached from its GameObject");
		}

		private static void WriteObjectFields(
			BinaryWriter writer, object value, Type type,
			List<object> path)
		{
			FieldInfo[] fields = GetObjectFields(type);
			writer.Write(fields.Length);
			foreach (FieldInfo field in fields)
			{
				writer.Write($"{field.DeclaringType?.FullName}.{field.Name}");
				WriteValue(writer, field.GetValue(value), field.FieldType, path);
			}
		}

		private static FieldInfo[] GetObjectFields(Type type)
			=> GetSerializableFields(type, typeof(object));

		private static byte[] Encode(Action<BinaryWriter> write)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				write(writer);
			return stream.ToArray();
		}

		private static void WriteSortedRecords(
			BinaryWriter writer, List<byte[]> records)
		{
			records.Sort(ByteArrayComparer.Instance);
			writer.Write(records.Count);
			foreach (byte[] record in records)
			{
				writer.Write(record.Length);
				writer.Write(record);
			}
		}

		private static int FloatBits(float value)
			=> value == 0f ? 0
				: float.IsNaN(value) ? unchecked((int)0x7fc00000)
				: BitConverter.ToInt32(BitConverter.GetBytes(value), 0);

		private static long DoubleBits(double value)
			=> value == 0d ? 0L
				: double.IsNaN(value) ? unchecked((long)0x7ff8000000000000UL)
				: BitConverter.ToInt64(BitConverter.GetBytes(value), 0);

		private sealed class ByteArrayComparer : IComparer<byte[]>
		{
			internal static readonly ByteArrayComparer Instance = new();

			public int Compare(byte[] left, byte[] right)
			{
				int length = Math.Min(left.Length, right.Length);
				for (int index = 0; index < length; index++)
				if (left[index] != right[index])
					return left[index].CompareTo(right[index]);
				return left.Length.CompareTo(right.Length);
			}
		}

		private sealed class ComponentRecord
		{
			internal Component Component { get; }
			internal string HierarchyPath { get; }
			internal string TypeName { get; }
			internal int Ordinal { get; }

			internal ComponentRecord(
				Component component, string hierarchyPath, int ordinal)
			{
				Component = component;
				HierarchyPath = hierarchyPath;
				TypeName = component.GetType().FullName ?? component.GetType().Name;
				Ordinal = ordinal;
			}
		}
	}
}
