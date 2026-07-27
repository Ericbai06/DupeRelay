using System;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicGameplayObjectFilter
	{
		internal static bool IsGameplayComponent(Component component)
		{
			if (component == null || component is Networking.Components.NetworkIdentity)
				return false;
			Type type = component.GetType();
			string fullName = type.FullName ?? type.Name;
			return !IsPeerLocalType(fullName)
			       && component.GetComponentInParent<SaveLoadRoot>() is { } root
			       && root.gameObject.scene.IsValid();
		}

		internal static bool IsGameplayCoroutineOwner(MonoBehaviour owner)
			=> owner != null && IsGameplayComponent(owner);

		private static bool IsPeerLocalType(string fullName)
			=> fullName.StartsWith("ONI_Together.Networking.", StringComparison.Ordinal)
			   || fullName.StartsWith("ONI_Together.Menus.", StringComparison.Ordinal)
			   || fullName.StartsWith("ONI_Together.UI.", StringComparison.Ordinal)
			   || fullName.EndsWith("Presenter", StringComparison.Ordinal)
			   || fullName.EndsWith("Broadcaster", StringComparison.Ordinal)
			   || fullName.EndsWith("Receiver", StringComparison.Ordinal)
			   || fullName.EndsWith("Visualizer", StringComparison.Ordinal);
	}
}
