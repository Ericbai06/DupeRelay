using ONI_Together.DebugTools;
using UnityEngine;

namespace ONI_Together.Networking.Packets.World
{
	public partial class SpawnPrefabPacket
	{
		internal GameObject CreateLifecycleObject()
		{
			if (HasElementData)
			{
				Element element = ElementLoader.GetElement(new Tag(Hash));
				return element?.substance.SpawnResource(
					Position, Mass, Temperature, DiseaseIndex, DiseaseCount,
					prevent_merge: ShouldPreventElementMerge(NetId));
			}
			GameObject prefab = Assets.GetPrefab(new Tag(Hash));
			if (prefab == null || RequiresNativeMaterialization(prefab))
				return null;
			GameObject created = Util.KInstantiate(prefab, Position);
			created.SetActive(ShouldActivateForInitialization(IsActive));
			return created;
		}

		private bool CompleteMaterialization(GameObject gameObject)
		{
			if (!CanApplyMaterialization(gameObject))
				return false;
			MaterializationState previous = MaterializationState.Capture(gameObject);
			gameObject.transform.SetPosition(Position);
			if (!NetworkIdentityRegistry.TryBindLifecycle(
				    gameObject, NetId, Revision))
				return RestoreFailedMaterialization(gameObject, previous);
			ApplyElementState(gameObject);
			gameObject.SetActive(IsActive);
			if (!SnapshotMatches(gameObject) || gameObject.activeSelf != IsActive)
				return RestoreFailedMaterialization(gameObject, previous);
			return true;
		}

		private static bool RestoreFailedMaterialization(
			GameObject gameObject, MaterializationState previous)
		{
			previous.Restore(gameObject);
			return false;
		}

		private bool CanApplyMaterialization(GameObject gameObject)
		{
			if (gameObject == null || gameObject.IsNullOrDestroyed()
			    || gameObject.PrefabID().GetHashCode() != Hash
			    || gameObject.GetMyWorldId() != WorldId)
				return false;
			if (HasElementData && !gameObject.TryGetComponent<PrimaryElement>(out _))
				return false;
			return true;
		}

		private bool FinishRuntimeMaterialization(GameObject gameObject)
		{
			if (!CompleteMaterialization(gameObject))
				return false;
			return true;
		}

		private void ApplyElementState(GameObject gameObject)
		{
			if (!HasElementData || !gameObject.TryGetComponent<PrimaryElement>(out var primary))
				return;
			primary.Mass = Mass;
			primary.Temperature = Temperature;
			if (primary.DiseaseIdx == DiseaseIndex && primary.DiseaseCount == DiseaseCount)
				return;
			if (primary.DiseaseCount > 0)
				primary.ModifyDiseaseCount(
					-primary.DiseaseCount, "ONI Together claimed spawn sync");
			if (DiseaseCount > 0)
				primary.AddDisease(
					DiseaseIndex, DiseaseCount, "ONI Together claimed spawn sync");
		}

		internal static bool IsValidElementState(
			float mass, float temperature, int diseaseCount)
		{
			return ShouldSynchronizeElementLifecycle(mass)
			       && !float.IsNaN(temperature) && !float.IsInfinity(temperature)
			       && temperature >= 0f && diseaseCount >= 0;
		}

		internal static bool ShouldSynchronizeElementLifecycle(float mass)
			=> !float.IsNaN(mass) && !float.IsInfinity(mass) && mass > 0f;

		private sealed class MaterializationState
		{
			private Vector3 Position { get; set; }
			private bool ActiveSelf { get; set; }
			private bool HasElement { get; set; }
			private float Mass { get; set; }
			private float Temperature { get; set; }
			private byte DiseaseIndex { get; set; }
			private int DiseaseCount { get; set; }
			internal static MaterializationState Capture(GameObject gameObject)
			{
				bool hasElement = gameObject.TryGetComponent(out PrimaryElement element);
				return new MaterializationState
				{
					Position = gameObject.transform.position,
					ActiveSelf = gameObject.activeSelf,
					HasElement = hasElement,
					Mass = hasElement ? element.Mass : 0f,
					Temperature = hasElement ? element.Temperature : 0f,
					DiseaseIndex = hasElement ? element.DiseaseIdx : (byte)0,
					DiseaseCount = hasElement ? element.DiseaseCount : 0
				};
			}

			internal void Restore(GameObject gameObject)
			{
				if (gameObject == null || gameObject.IsNullOrDestroyed())
					return;
				gameObject.transform.position = Position;
				RestoreElement(gameObject);
				gameObject.SetActive(ActiveSelf);
			}

			private void RestoreElement(GameObject gameObject)
			{
				if (!HasElement || !gameObject.TryGetComponent(out PrimaryElement element))
					return;
				element.Mass = Mass;
				element.Temperature = Temperature;
				if (element.DiseaseCount > 0)
					element.ModifyDiseaseCount(
						-element.DiseaseCount, "ONI Together lifecycle rollback");
				if (DiseaseCount > 0)
					element.AddDisease(
						DiseaseIndex, DiseaseCount, "ONI Together lifecycle rollback");
			}
		}
	}
}
