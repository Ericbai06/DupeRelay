namespace ONI_Together.HeadlessTests;
internal static partial class NativeFilterDockProposalIngressRegressionTests
{
// Selected native 744825 method/property snapshots, preserving original bodies.
private const string NativeFilterSideScreen = """
public class FilterSideScreen
{
public override void ItemRowClicked(SingleItemSelectionRow rowClicked)
	{
		SetFilterTag(rowClicked.tag);
		base.ItemRowClicked(rowClicked);
	}

private void SetFilterTag(Tag tag)
	{
		if (!(targetFilterable == null))
		{
			if (tag.IsValid)
			{
				targetFilterable.SelectedTag = tag;
			}
			RefreshUI();
		}
	}
}
""";
private const string NativeFilterable = """
public class Filterable
{
public Tag SelectedTag
	{
		get
		{
			return selectedTag;
		}
		set
		{
			selectedTag = value;
			OnFilterChanged();
		}
	}

private void OnCopySettings(object data)
	{
		Filterable component = ((GameObject)data).GetComponent<Filterable>();
		if (component != null)
		{
			SelectedTag = component.SelectedTag;
		}
	}

private void OnFilterChanged()
	{
		if (this.onFilterChanged != null)
		{
			this.onFilterChanged(selectedTag);
		}
		Operational component = GetComponent<Operational>();
		if (component != null)
		{
			component.SetFlag(filterSelected, selectedTag.IsValid);
		}
	}
}
""";
private const string NativeSuitLocker = """
public class SuitLocker
{
public void ConfigRequestSuit()
	{
		base.smi.sm.isConfigured.Set(value: true, base.smi);
		base.smi.sm.isWaitingForSuit.Set(value: true, base.smi);
	}

public void ConfigNoSuit()
	{
		base.smi.sm.isConfigured.Set(value: true, base.smi);
		base.smi.sm.isWaitingForSuit.Set(value: false, base.smi);
	}

public void UnequipFrom(Equipment equipment)
	{
		Assignable assignable = equipment.GetAssignable(Db.Get().AssignableSlots.Suit);
		assignable.Unassign();
		Durability component = assignable.GetComponent<Durability>();
		if (component != null && component.IsWornOut())
		{
			ConfigRequestSuit();
		}
		else
		{
			GetComponent<Storage>().Store(assignable.gameObject);
		}
	}
}
""";
private const string NativeSuitLockerSideScreen = """
public class SuitLockerSideScreen
{
public override void SetTarget(GameObject target)
	{
		suitLocker = target.GetComponent<SuitLocker>();
		initialConfigRequestSuitButton.GetComponentInChildren<ToolTip>().SetSimpleTooltip(UI.UISIDESCREENS.SUIT_SIDE_SCREEN.CONFIG_REQUEST_SUIT_TOOLTIP);
		initialConfigNoSuitButton.GetComponentInChildren<ToolTip>().SetSimpleTooltip(UI.UISIDESCREENS.SUIT_SIDE_SCREEN.CONFIG_NO_SUIT_TOOLTIP);
		initialConfigRequestSuitButton.ClearOnClick();
		initialConfigRequestSuitButton.onClick += delegate
		{
			suitLocker.ConfigRequestSuit();
		};
		initialConfigNoSuitButton.ClearOnClick();
		initialConfigNoSuitButton.onClick += delegate
		{
			suitLocker.ConfigNoSuit();
		};
		regularConfigRequestSuitButton.ClearOnClick();
		regularConfigRequestSuitButton.onClick += delegate
		{
			if (suitLocker.smi.sm.isWaitingForSuit.Get(suitLocker.smi))
			{
				suitLocker.ConfigNoSuit();
			}
			else
			{
				suitLocker.ConfigRequestSuit();
			}
		};
		regularConfigDropSuitButton.ClearOnClick();
		regularConfigDropSuitButton.onClick += delegate
		{
			suitLocker.DropSuit();
		};
	}
}
""";
}
