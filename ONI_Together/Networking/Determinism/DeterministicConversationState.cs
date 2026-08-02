using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicConversationState
	{
		private static readonly FieldInfo[] BaselineFields =
		{
			AccessTools.Field(typeof(ConversationManager), "conversations"),
			AccessTools.Field(typeof(ConversationManager), "lastConvoTimeByMinion"),
			AccessTools.Field(typeof(ConversationManager), "minionConversations"),
		};

#if DEBUG
		private static Func<IEnumerable<ConversationManager>> _managersForTests;
#endif

		internal static bool ResetForBaseline()
		{
			if (BaselineFields.Any(field => field == null))
				return false;
			ConversationManager[] managers =
				GetManagers()
					.Where(manager =>
						manager != null
						&& !manager.gameObject.IsNullOrDestroyed()
						&& manager.gameObject.scene.IsValid())
					.ToArray();
			foreach (ConversationManager manager in managers)
				foreach (FieldInfo field in BaselineFields)
				{
					object collection = field.GetValue(manager);
					switch (collection)
					{
						case IList list:
							list.Clear();
							break;
						case IDictionary dictionary:
							dictionary.Clear();
							break;
						default:
							return false;
					}
			}
			return true;
		}

		internal static bool TryValidateForBaseline(out string failure)
		{
			failure = null;
			if (BaselineFields.Any(field => field == null))
			{
				failure = "conversation baseline fields are unavailable";
				return false;
			}
			ConversationManager[] managers =
				GetManagers()
					.Where(manager =>
						manager != null
						&& !manager.gameObject.IsNullOrDestroyed()
						&& manager.gameObject.scene.IsValid())
					.ToArray();
			foreach (ConversationManager manager in managers)
				foreach (FieldInfo field in BaselineFields)
				{
					object collection = field.GetValue(manager);
					int count = collection switch
					{
						IList list => list.Count,
						IDictionary dictionary => dictionary.Count,
						_ => -1,
					};
					if (count == 0)
						continue;
					failure =
						count < 0
							? $"unsupported conversation field "
							  + $"{field.Name} on {manager.name}"
							: $"conversation field {field.Name} on "
							  + $"{manager.name} is not quiescent: "
							  + $"count={count}";
					return false;
				}
			return true;
		}

		private static IEnumerable<ConversationManager> GetManagers()
		{
#if DEBUG
			if (_managersForTests != null)
				return _managersForTests();
#endif
			return Resources.FindObjectsOfTypeAll<ConversationManager>();
		}

#if DEBUG
		internal static void SetManagersForTests(
			Func<IEnumerable<ConversationManager>> managers)
			=> _managersForTests = managers
			   ?? throw new ArgumentNullException(nameof(managers));

		internal static void ResetTestOverrides()
			=> _managersForTests = null;
#endif
	}
}
