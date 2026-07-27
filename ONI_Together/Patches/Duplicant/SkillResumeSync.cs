using ONI_Together.Networking;
using ONI_Together.Networking.Components;

namespace ONI_Together.Patches.Duplicant;

internal static class SkillResumeSync
{
	internal static bool TryResolveResume(int netId, out MinionResume resume)
	{
		resume = null;
		if (netId == 0
		    || !NetworkIdentityRegistry.TryGet(netId, out NetworkIdentity identity)
		    || identity == null || identity.NetId != netId
		    || !identity.TryGetComponent(out MinionIdentity minion)
		    || !identity.TryGetComponent(out KPrefabID prefab)
		    || !prefab.HasTag(GameTags.BaseMinion))
			return false;
		resume = identity.GetComponent<MinionResume>();
		return resume != null && ReferenceEquals(resume.GetIdentity, minion);
	}

}
