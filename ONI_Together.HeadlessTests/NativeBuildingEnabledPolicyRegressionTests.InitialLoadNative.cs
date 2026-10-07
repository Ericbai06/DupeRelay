namespace ONI_Together.HeadlessTests;
internal static partial class NativeBuildingEnabledPolicyRegressionTests
{
    // Decompiled actual744825 SaveLoadRoot.LoadInternal; surrounding native services are inert in the fixture.
    private const string InitialLoadNativeBody = """
private static void LoadInternal(GameObject gameObject, IReader reader)
	{
		Dictionary<string, int> dictionary = new Dictionary<string, int>();
		KMonoBehaviour[] array = ((gameObject != null) ? gameObject.GetComponents<KMonoBehaviour>() : null);
		int num = reader.ReadInt32();
		for (int i = 0; i < num; i++)
		{
			string text = reader.ReadKleiString();
			int num2 = reader.ReadInt32();
			int position = reader.Position;
			if (serializableComponentManagers.TryGetValue(text, out var value))
			{
				value.Deserialize(gameObject, reader);
				continue;
			}
			int value2 = 0;
			dictionary.TryGetValue(text, out value2);
			KMonoBehaviour kMonoBehaviour = null;
			int num3 = 0;
			if (array != null)
			{
				for (int j = 0; j < array.Length; j++)
				{
					Type type = array[j].GetType();
					if (!sTypeToString.TryGetValue(type, out var value3))
					{
						value3 = type.ToString();
						sTypeToString[type] = value3;
					}
					if (value3 == text)
					{
						if (num3 == value2)
						{
							kMonoBehaviour = array[j];
							break;
						}
						num3++;
					}
				}
			}
			if (kMonoBehaviour == null && gameObject != null)
			{
				SaveLoadRoot component = gameObject.GetComponent<SaveLoadRoot>();
				int index;
				if (component != null && (index = component.m_optionalComponentTypeNames.IndexOf(text)) != -1)
				{
					DebugUtil.DevAssert(value2 == 0 && num3 == 0, $"Implementation does not support multiple components with optional components, type {text}, {value2}, {num3}. Using only the first one and skipping the rest.");
					Type type2 = Type.GetType(component.m_optionalComponentTypeNames[index]);
					if (num3 == 0)
					{
						kMonoBehaviour = (KMonoBehaviour)gameObject.AddComponent(type2);
					}
				}
			}
			if (kMonoBehaviour == null)
			{
				reader.SkipBytes(num2);
				continue;
			}
			if ((object)kMonoBehaviour == null && !(kMonoBehaviour is ISaveLoadableDetails))
			{
				DebugUtil.LogErrorArgs("Component", text, "is not ISaveLoadable");
				reader.SkipBytes(num2);
				continue;
			}
			dictionary[text] = num3 + 1;
			if (kMonoBehaviour is ISaveLoadableDetails)
			{
				ISaveLoadableDetails obj = (ISaveLoadableDetails)kMonoBehaviour;
				Deserializer.DeserializeTypeless(kMonoBehaviour, reader);
				obj.Deserialize(reader);
			}
			else
			{
				Deserializer.DeserializeTypeless(kMonoBehaviour, reader);
			}
			if (reader.Position != position + num2)
			{
				DebugUtil.LogWarningArgs("Expected to be at offset", position + num2, "but was only at offset", reader.Position, ". Skipping to catch up.");
				reader.SkipBytes(position + num2 - reader.Position);
			}
		}
	}
""";
}
