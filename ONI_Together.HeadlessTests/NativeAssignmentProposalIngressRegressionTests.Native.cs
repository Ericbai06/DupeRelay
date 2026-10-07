namespace ONI_Together.HeadlessTests;
internal static partial class NativeAssignmentProposalIngressRegressionTests
{
 internal const string NativeAssignable = """
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using KSerialization;
using UnityEngine;

public abstract class Assignable : KMonoBehaviour, ISaveLoadable
{
	public string slotID;

	private AssignableSlot _slot;

	public IAssignableIdentity assignee;

	[Serialize]
	protected Ref<KMonoBehaviour> assignee_identityRef = new Ref<KMonoBehaviour>();

	[Serialize]
	protected string assignee_slotInstanceID;

	[Serialize]
	private string assignee_groupID = "";

	public AssignableSlot[] subSlots;

	public bool canBePublic;

	[Serialize]
	private bool canBeAssigned = true;

	public int priority;

	private List<Func<MinionAssignablesProxy, bool>> autoassignmentPreconditions = new List<Func<MinionAssignablesProxy, bool>>();

	private List<Func<MinionAssignablesProxy, bool>> assignmentPreconditions = new List<Func<MinionAssignablesProxy, bool>>();

	public Func<Assignables, string> customAssignmentUITooltipFunc;

	public Func<Assignables, string> customAssignablesUITooltipFunc;

	public AssignableSlot slot
	{
		get
		{
			if (_slot == null)
			{
				_slot = Db.Get().AssignableSlots.Get(slotID);
			}
			return _slot;
		}
	}

	public bool CanBeAssigned => canBeAssigned;

	public event Action<IAssignableIdentity> OnAssign;

	[OnDeserialized]
	internal void OnDeserialized()
	{
	}

	private void RestoreAssignee()
	{
		IAssignableIdentity savedAssignee = GetSavedAssignee();
		if (savedAssignee != null)
		{
			AssignableSlotInstance savedSlotInstance = GetSavedSlotInstance(savedAssignee);
			Assign(savedAssignee, savedSlotInstance);
		}
	}

	private AssignableSlotInstance GetSavedSlotInstance(IAssignableIdentity savedAsignee)
	{
		if ((savedAsignee != null && savedAsignee is MinionIdentity) || savedAsignee is StoredMinionIdentity || savedAsignee is MinionAssignablesProxy)
		{
			Ownables soleOwner = savedAsignee.GetSoleOwner();
			if (soleOwner != null)
			{
				AssignableSlotInstance[] slots = soleOwner.GetSlots(slot);
				if (slots != null)
				{
					AssignableSlotInstance assignableSlotInstance = slots.FindFirst((AssignableSlotInstance i) => i.ID == assignee_slotInstanceID);
					if (assignableSlotInstance != null)
					{
						return assignableSlotInstance;
					}
				}
			}
			Equipment component = soleOwner.GetComponent<Equipment>();
			if (component != null)
			{
				AssignableSlotInstance[] slots2 = component.GetSlots(slot);
				if (slots2 != null)
				{
					AssignableSlotInstance assignableSlotInstance2 = slots2.FindFirst((AssignableSlotInstance i) => i.ID == assignee_slotInstanceID);
					if (assignableSlotInstance2 != null)
					{
						return assignableSlotInstance2;
					}
				}
			}
		}
		return null;
	}

	private IAssignableIdentity GetSavedAssignee()
	{
		if (assignee_identityRef.Get() != null)
		{
			return assignee_identityRef.Get().GetComponent<IAssignableIdentity>();
		}
		if (!string.IsNullOrEmpty(assignee_groupID))
		{
			return Game.Instance.assignmentManager.assignment_groups[assignee_groupID];
		}
		return null;
	}

	protected override void OnSpawn()
	{
		base.OnSpawn();
		RestoreAssignee();
		Components.AssignableItems.Add(this);
		Game.Instance.assignmentManager.Add(this);
		if (assignee == null && canBePublic)
		{
			Assign(Game.Instance.assignmentManager.assignment_groups["public"]);
		}
		assignmentPreconditions.Add(delegate(MinionAssignablesProxy proxy)
		{
			GameObject targetGameObject = proxy.GetTargetGameObject();
			return (targetGameObject.GetComponent<KMonoBehaviour>().GetMyWorldId() == this.GetMyWorldId() || targetGameObject.IsMyParentWorld(base.gameObject)) ? true : false;
		});
		autoassignmentPreconditions.Add(delegate
		{
			Operational component = GetComponent<Operational>();
			return !(component != null) || component.IsOperational;
		});
	}

	protected override void OnCleanUp()
	{
		Unassign();
		Components.AssignableItems.Remove(this);
		Game.Instance.assignmentManager.Remove(this);
		base.OnCleanUp();
	}

	public bool CanAutoAssignTo(IAssignableIdentity identity)
	{
		MinionAssignablesProxy minionAssignablesProxy = identity as MinionAssignablesProxy;
		if (minionAssignablesProxy == null)
		{
			return true;
		}
		if (!CanAssignTo(minionAssignablesProxy))
		{
			return false;
		}
		foreach (Func<MinionAssignablesProxy, bool> autoassignmentPrecondition in autoassignmentPreconditions)
		{
			if (!autoassignmentPrecondition(minionAssignablesProxy))
			{
				return false;
			}
		}
		return true;
	}

	public bool CanAssignTo(IAssignableIdentity identity)
	{
		MinionAssignablesProxy minionAssignablesProxy = identity as MinionAssignablesProxy;
		if (minionAssignablesProxy == null)
		{
			return true;
		}
		foreach (Func<MinionAssignablesProxy, bool> assignmentPrecondition in assignmentPreconditions)
		{
			if (!assignmentPrecondition(minionAssignablesProxy))
			{
				return false;
			}
		}
		return true;
	}

	public bool IsAssigned()
	{
		return assignee != null;
	}

	public bool IsAssignedTo(IAssignableIdentity identity)
	{
		Debug.Assert(identity != null, "IsAssignedTo identity is null");
		Ownables soleOwner = identity.GetSoleOwner();
		Debug.Assert(soleOwner != null, "IsAssignedTo identity sole owner is null");
		if (assignee != null)
		{
			foreach (Ownables owner in assignee.GetOwners())
			{
				Debug.Assert(owner, "Assignable owners list contained null");
				if (owner.gameObject == soleOwner.gameObject)
				{
					return true;
				}
			}
		}
		return false;
	}

	public virtual void Assign(IAssignableIdentity new_assignee)
	{
		Assign(new_assignee, null);
	}

	public virtual void Assign(IAssignableIdentity new_assignee, AssignableSlotInstance specificSlotInstance)
	{
		if (new_assignee == assignee)
		{
			return;
		}
		if (new_assignee is KMonoBehaviour)
		{
			if (!CanAssignTo(new_assignee))
			{
				return;
			}
			assignee_identityRef.Set((KMonoBehaviour)new_assignee);
			assignee_groupID = "";
		}
		else if (new_assignee is AssignmentGroup)
		{
			assignee_identityRef.Set(null);
			assignee_groupID = ((AssignmentGroup)new_assignee).id;
		}
		GetComponent<KPrefabID>().AddTag(GameTags.Assigned);
		assignee = new_assignee;
		assignee_slotInstanceID = null;
		if (slot != null && (new_assignee is MinionIdentity || new_assignee is StoredMinionIdentity || new_assignee is MinionAssignablesProxy))
		{
			if (specificSlotInstance == null)
			{
				Ownables soleOwner = new_assignee.GetSoleOwner();
				if (soleOwner != null)
				{
					AssignableSlotInstance assignableSlotInstance = soleOwner.GetSlot(slot);
					if (assignableSlotInstance != null)
					{
						assignee_slotInstanceID = assignableSlotInstance.ID;
						assignableSlotInstance.Assign(this);
					}
				}
				Equipment component = soleOwner.GetComponent<Equipment>();
				if (component != null)
				{
					AssignableSlotInstance assignableSlotInstance2 = component.GetSlot(slot);
					if (assignableSlotInstance2 != null)
					{
						assignee_slotInstanceID = assignableSlotInstance2.ID;
						assignableSlotInstance2.Assign(this);
					}
				}
			}
			else
			{
				assignee_slotInstanceID = specificSlotInstance.ID;
				specificSlotInstance.Assign(this);
			}
		}
		if (this.OnAssign != null)
		{
			this.OnAssign(new_assignee);
		}
		Trigger(684616645, (object)new_assignee);
	}

	public virtual void Unassign()
	{
		if (assignee == null)
		{
			return;
		}
		GetComponent<KPrefabID>().RemoveTag(GameTags.Assigned);
		if (slot != null)
		{
			Ownables soleOwner = assignee.GetSoleOwner();
			if ((bool)soleOwner)
			{
				(soleOwner.GetSlots(slot)?.FindFirst((AssignableSlotInstance s) => s.assignable == this))?.Unassign();
				Equipment component = soleOwner.GetComponent<Equipment>();
				if (component != null)
				{
					(component.GetSlots(slot)?.FindFirst((AssignableSlotInstance s) => s.assignable == this))?.Unassign();
				}
			}
		}
		assignee = null;
		if (canBePublic)
		{
			Assign(Game.Instance.assignmentManager.assignment_groups["public"]);
		}
		assignee_slotInstanceID = null;
		assignee_identityRef.Set(null);
		assignee_groupID = "";
		if (this.OnAssign != null)
		{
			this.OnAssign(null);
		}
		Trigger(684616645);
	}

	public void SetCanBeAssigned(bool state)
	{
		canBeAssigned = state;
	}

	public void AddAssignPrecondition(Func<MinionAssignablesProxy, bool> precondition)
	{
		assignmentPreconditions.Add(precondition);
	}

	public void AddAutoassignPrecondition(Func<MinionAssignablesProxy, bool> precondition)
	{
		autoassignmentPreconditions.Add(precondition);
	}

	public int GetNavigationCost(Navigator navigator)
	{
		int num = -1;
		int cell = Grid.PosToCell(this);
		IApproachable component = GetComponent<IApproachable>();
		CellOffset[] array = ((component != null) ? component.GetOffsets() : new CellOffset[1]);
		DebugUtil.DevAssert(navigator != null, "Navigator is mysteriously null");
		if (navigator == null)
		{
			return -1;
		}
		CellOffset[] array2 = array;
		foreach (CellOffset offset in array2)
		{
			int cell2 = Grid.OffsetCell(cell, offset);
			int navigationCost = navigator.GetNavigationCost(cell2);
			if (navigationCost != -1 && (num == -1 || navigationCost < num))
			{
				num = navigationCost;
			}
		}
		return num;
	}
}

""";
 internal const string NativeAssignableSideScreen = """
using System;
using System.Collections.Generic;
using STRINGS;
using UnityEngine;

public class AssignableSideScreen : SideScreenContent
{
	[SerializeField]
	private AssignableSideScreenRow rowPrefab;

	[SerializeField]
	private GameObject rowGroup;

	[SerializeField]
	private LocText currentOwnerText;

	[SerializeField]
	private MultiToggle dupeSortingToggle;

	[SerializeField]
	private MultiToggle generalSortingToggle;

	private MultiToggle activeSortToggle;

	private Comparison<IAssignableIdentity> activeSortFunction;

	private bool sortReversed;

	private int targetAssignableSubscriptionHandle = -1;

	private UIPool<AssignableSideScreenRow> rowPool;

	private Dictionary<IAssignableIdentity, AssignableSideScreenRow> identityRowMap = new Dictionary<IAssignableIdentity, AssignableSideScreenRow>();

	private List<MinionAssignablesProxy> identityList = new List<MinionAssignablesProxy>();

	public Assignable targetAssignable { get; private set; }

	public override string GetTitle()
	{
		if (targetAssignable != null)
		{
			return string.Format(base.GetTitle(), targetAssignable.GetProperName());
		}
		return base.GetTitle();
	}

	protected override void OnSpawn()
	{
		base.OnSpawn();
		MultiToggle multiToggle = dupeSortingToggle;
		multiToggle.onClick = (System.Action)Delegate.Combine(multiToggle.onClick, (System.Action)delegate
		{
			SortByName(reselect: true);
		});
		MultiToggle multiToggle2 = generalSortingToggle;
		multiToggle2.onClick = (System.Action)Delegate.Combine(multiToggle2.onClick, (System.Action)delegate
		{
			SortByAssignment(reselect: true);
		});
		Subscribe(Game.Instance.gameObject, 875045922, OnRefreshData);
	}

	private void OnRefreshData(object obj)
	{
		SetTarget(targetAssignable.gameObject);
	}

	public override void ClearTarget()
	{
		if (targetAssignableSubscriptionHandle != -1 && targetAssignable != null)
		{
			targetAssignable.Unsubscribe(targetAssignableSubscriptionHandle);
			targetAssignableSubscriptionHandle = -1;
		}
		targetAssignable = null;
		Components.LiveMinionIdentities.OnAdd -= OnMinionIdentitiesChanged;
		Components.LiveMinionIdentities.OnRemove -= OnMinionIdentitiesChanged;
		base.ClearTarget();
	}

	public override bool IsValidForTarget(GameObject target)
	{
		if (target.GetComponent<Assignable>() != null && target.GetComponent<Assignable>().CanBeAssigned)
		{
			return target.GetComponent<AssignmentGroupController>() == null;
		}
		return false;
	}

	public override void SetTarget(GameObject target)
	{
		Components.LiveMinionIdentities.OnAdd += OnMinionIdentitiesChanged;
		Components.LiveMinionIdentities.OnRemove += OnMinionIdentitiesChanged;
		if (targetAssignableSubscriptionHandle != -1 && targetAssignable != null)
		{
			targetAssignable.Unsubscribe(targetAssignableSubscriptionHandle);
		}
		targetAssignable = target.GetComponent<Assignable>();
		if (targetAssignable == null)
		{
			Debug.LogError($"{target.GetProperName()} selected has no Assignable component.");
			return;
		}
		if (rowPool == null)
		{
			rowPool = new UIPool<AssignableSideScreenRow>(rowPrefab);
		}
		base.gameObject.SetActive(value: true);
		identityList = new List<MinionAssignablesProxy>(Components.MinionAssignablesProxy.Items);
		dupeSortingToggle.ChangeState(0);
		generalSortingToggle.ChangeState(0);
		activeSortToggle = null;
		activeSortFunction = null;
		if (!targetAssignable.CanBeAssigned)
		{
			HideScreen(hide: true);
		}
		else
		{
			HideScreen(hide: false);
		}
		targetAssignableSubscriptionHandle = targetAssignable.Subscribe(684616645, OnAssigneeChanged);
		Refresh(identityList);
		SortByAssignment(reselect: false);
	}

	private void OnMinionIdentitiesChanged(MinionIdentity change)
	{
		identityList = new List<MinionAssignablesProxy>(Components.MinionAssignablesProxy.Items);
		Refresh(identityList);
	}

	private void OnAssigneeChanged(object data = null)
	{
		foreach (KeyValuePair<IAssignableIdentity, AssignableSideScreenRow> item in identityRowMap)
		{
			item.Value.Refresh();
		}
	}

	private void Refresh(List<MinionAssignablesProxy> identities)
	{
		ClearContent();
		currentOwnerText.text = string.Format(UI.UISIDESCREENS.ASSIGNABLESIDESCREEN.UNASSIGNED);
		if (targetAssignable == null)
		{
			return;
		}
		if (targetAssignable.GetComponent<Equippable>() == null && !targetAssignable.HasTag(GameTags.NotRoomAssignable))
		{
			Room room = null;
			room = Game.Instance.roomProber.GetRoomOfGameObject(targetAssignable.gameObject);
			if (room != null)
			{
				RoomType roomType = room.roomType;
				if (roomType.primary_constraint != null && !roomType.primary_constraint.building_criteria(targetAssignable.GetComponent<KPrefabID>()))
				{
					AssignableSideScreenRow freeElement = rowPool.GetFreeElement(rowGroup, forceActive: true);
					freeElement.sideScreen = this;
					identityRowMap.Add(room, freeElement);
					freeElement.SetContent(room, OnRowClicked, this);
					return;
				}
			}
		}
		if (targetAssignable.canBePublic)
		{
			AssignableSideScreenRow freeElement2 = rowPool.GetFreeElement(rowGroup, forceActive: true);
			freeElement2.sideScreen = this;
			freeElement2.transform.SetAsFirstSibling();
			identityRowMap.Add(Game.Instance.assignmentManager.assignment_groups["public"], freeElement2);
			freeElement2.SetContent(Game.Instance.assignmentManager.assignment_groups["public"], OnRowClicked, this);
		}
		foreach (MinionAssignablesProxy identity in identities)
		{
			AssignableSideScreenRow freeElement3 = rowPool.GetFreeElement(rowGroup, forceActive: true);
			freeElement3.sideScreen = this;
			identityRowMap.Add(identity, freeElement3);
			freeElement3.SetContent(identity, OnRowClicked, this);
		}
		ExecuteSort(activeSortFunction);
	}

	private void SortByName(bool reselect)
	{
		SelectSortToggle(dupeSortingToggle, reselect);
		ExecuteSort((IAssignableIdentity i1, IAssignableIdentity i2) => i1.GetProperName().CompareTo(i2.GetProperName()) * ((!sortReversed) ? 1 : (-1)));
	}

	private void SortByAssignment(bool reselect)
	{
		SelectSortToggle(generalSortingToggle, reselect);
		Comparison<IAssignableIdentity> sortFunction = delegate(IAssignableIdentity i1, IAssignableIdentity i2)
		{
			int num = 0;
			num = targetAssignable.CanAssignTo(i1).CompareTo(targetAssignable.CanAssignTo(i2));
			if (num != 0)
			{
				return num * -1;
			}
			num = identityRowMap[i1].currentState.CompareTo(identityRowMap[i2].currentState);
			return (num != 0) ? (num * ((!sortReversed) ? 1 : (-1))) : i1.GetProperName().CompareTo(i2.GetProperName());
		};
		ExecuteSort(sortFunction);
	}

	private void SelectSortToggle(MultiToggle toggle, bool reselect)
	{
		dupeSortingToggle.ChangeState(0);
		generalSortingToggle.ChangeState(0);
		if (toggle != null)
		{
			if (reselect && activeSortToggle == toggle)
			{
				sortReversed = !sortReversed;
			}
			activeSortToggle = toggle;
		}
		activeSortToggle.ChangeState((!sortReversed) ? 1 : 2);
	}

	private void ExecuteSort(Comparison<IAssignableIdentity> sortFunction)
	{
		if (sortFunction != null)
		{
			List<IAssignableIdentity> list = new List<IAssignableIdentity>(identityRowMap.Keys);
			list.Sort(sortFunction);
			for (int i = 0; i < list.Count; i++)
			{
				identityRowMap[list[i]].transform.SetSiblingIndex(i);
			}
			activeSortFunction = sortFunction;
		}
	}

	private void ClearContent()
	{
		if (rowPool != null)
		{
			rowPool.DestroyAll();
		}
		foreach (KeyValuePair<IAssignableIdentity, AssignableSideScreenRow> item in identityRowMap)
		{
			item.Value.targetIdentity = null;
		}
		identityRowMap.Clear();
	}

	private void HideScreen(bool hide)
	{
		if (hide)
		{
			base.transform.localScale = Vector3.zero;
		}
		else if (base.transform.localScale != Vector3.one)
		{
			base.transform.localScale = Vector3.one;
		}
	}

	private void OnRowClicked(IAssignableIdentity identity)
	{
		if (targetAssignable.assignee != identity)
		{
			ChangeAssignment(identity);
		}
		else if (CanDeselect(identity))
		{
			ChangeAssignment(null);
		}
	}

	private bool CanDeselect(IAssignableIdentity identity)
	{
		return identity is MinionAssignablesProxy;
	}

	private void ChangeAssignment(IAssignableIdentity new_identity)
	{
		targetAssignable.Unassign();
		if (!new_identity.IsNullOrDestroyed())
		{
			targetAssignable.Assign(new_identity);
		}
	}

	private void OnValidStateChanged(bool state)
	{
		if (base.gameObject.activeInHierarchy)
		{
			Refresh(identityList);
		}
	}
}

""";
 internal const string NativeSlot = """
using UnityEngine;

public abstract class AssignableSlotInstance
{
	public string ID;

	public AssignableSlot slot;

	public Assignable assignable;

	private bool unassigning;

	public Assignables assignables { get; private set; }

	public GameObject gameObject => assignables.gameObject;

	public AssignableSlotInstance(Assignables assignables, AssignableSlot slot)
		: this(slot.Id, assignables, slot)
	{
	}

	public AssignableSlotInstance(string id, Assignables assignables, AssignableSlot slot)
	{
		ID = id;
		this.slot = slot;
		this.assignables = assignables;
	}

	public void Assign(Assignable assignable)
	{
		if (!(this.assignable == assignable))
		{
			Unassign(trigger_event: false);
			this.assignable = assignable;
			assignables.Trigger(-1585839766, (object)this);
		}
	}

	public virtual void Unassign(bool trigger_event = true)
	{
		if (!unassigning && IsAssigned())
		{
			unassigning = true;
			assignable.Unassign();
			if (trigger_event)
			{
				assignables.Trigger(-1585839766, (object)this);
			}
			assignable = null;
			unassigning = false;
		}
	}

	public bool IsAssigned()
	{
		return assignable != null;
	}

	public bool IsUnassigning()
	{
		return unassigning;
	}
}

""";
 internal const string NativeOwnable = """
using System.Collections.Generic;
using KSerialization;
using STRINGS;
using UnityEngine;

[SerializationConfig(MemberSerialization.OptIn)]
public class Ownable : Assignable, ISaveLoadable, IGameObjectEffectDescriptor
{
	public bool tintWhenUnassigned = true;

	private Color unownedTint = Color.gray;

	private Color ownedTint = Color.white;

	public override void Assign(IAssignableIdentity new_assignee)
	{
		if (new_assignee == assignee)
		{
			return;
		}
		if (base.slot != null && new_assignee is MinionIdentity)
		{
			new_assignee = (new_assignee as MinionIdentity).assignableProxy.Get();
		}
		if (base.slot != null && new_assignee is StoredMinionIdentity)
		{
			new_assignee = (new_assignee as StoredMinionIdentity).assignableProxy.Get();
		}
		if (new_assignee is MinionAssignablesProxy)
		{
			AssignableSlotInstance assignableSlotInstance = new_assignee.GetSoleOwner().GetComponent<Ownables>().GetSlot(base.slot);
			if (assignableSlotInstance != null)
			{
				Assignable assignable = assignableSlotInstance.assignable;
				if (assignable != null)
				{
					assignable.Unassign();
				}
			}
		}
		base.Assign(new_assignee);
	}

	protected override void OnSpawn()
	{
		base.OnSpawn();
		UpdateTint();
		UpdateStatusString();
		base.OnAssign += OnNewAssignment;
		if (assignee != null)
		{
			return;
		}
		MinionStorage component = GetComponent<MinionStorage>();
		if (!component)
		{
			return;
		}
		List<MinionStorage.Info> storedMinionInfo = component.GetStoredMinionInfo();
		if (storedMinionInfo.Count > 0)
		{
			Ref<KPrefabID> serializedMinion = storedMinionInfo[0].serializedMinion;
			if (serializedMinion != null && serializedMinion.GetId() != -1)
			{
				StoredMinionIdentity component2 = serializedMinion.Get().GetComponent<StoredMinionIdentity>();
				component2.ValidateProxy();
				Assign(component2);
			}
		}
	}

	private void OnNewAssignment(IAssignableIdentity assignables)
	{
		UpdateTint();
		UpdateStatusString();
	}

	private void UpdateTint()
	{
		if (!tintWhenUnassigned)
		{
			return;
		}
		KAnimControllerBase component = GetComponent<KAnimControllerBase>();
		if (component != null && component.HasBatchInstanceData)
		{
			component.TintColour = ((assignee == null) ? unownedTint : ownedTint);
			return;
		}
		KBatchedAnimController component2 = GetComponent<KBatchedAnimController>();
		if (component2 != null && component2.HasBatchInstanceData)
		{
			component2.TintColour = ((assignee == null) ? unownedTint : ownedTint);
		}
	}

	private void UpdateStatusString()
	{
		KSelectable component = GetComponent<KSelectable>();
		if (!(component == null))
		{
			StatusItem statusItem = null;
			component.SetStatusItem(status_item: (assignee == null) ? Db.Get().BuildingStatusItems.Unassigned : ((assignee is MinionIdentity) ? Db.Get().BuildingStatusItems.AssignedTo : ((!(assignee is Room)) ? Db.Get().BuildingStatusItems.AssignedTo : Db.Get().BuildingStatusItems.AssignedTo)), category: Db.Get().StatusItemCategories.Ownable, data: this);
		}
	}

	public List<Descriptor> GetDescriptors(GameObject go)
	{
		List<Descriptor> list = new List<Descriptor>();
		Descriptor item = default(Descriptor);
		item.SetupDescriptor(UI.BUILDINGEFFECTS.ASSIGNEDDUPLICANT, UI.BUILDINGEFFECTS.TOOLTIPS.ASSIGNEDDUPLICANT, Descriptor.DescriptorType.Requirement);
		list.Add(item);
		return list;
	}
}

""";
}
