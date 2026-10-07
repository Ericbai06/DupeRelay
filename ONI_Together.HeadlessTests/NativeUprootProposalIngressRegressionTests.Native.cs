namespace ONI_Together.HeadlessTests;

internal static partial class NativeUprootProposalIngressRegressionTests
{
    private const string NativeDigDrag = """
protected override void OnDragTool(int cell, int distFromOrigin)
	{
		if (IsActiveLayer(ToolParameterMenu.FILTERLAYERS.UPROOTPLANTS))
		{
			InterfaceTool.ActiveConfig.DigAction.Uproot(cell);
		}
		InterfaceTool.ActiveConfig.DigAction.Dig(cell, distFromOrigin);
	}
""";
    private const string NativeMarkForDigBody = """
MarkForUproot(instantOnDebug);
""";
    private const string NativeDigAction = """
using Klei.Actions;
using UnityEngine;

namespace Klei.Input;

[ActionType("InterfaceTool", "Dig", true)]
public abstract class DigAction
{
	public void Uproot(int cell)
	{
		if (Grid.ObjectLayers[1].ContainsKey(cell))
		{
			GameObject gameObject = Grid.ObjectLayers[1][cell];
			if (!(gameObject == null))
			{
				IDigActionEntity component = gameObject.GetComponent<IDigActionEntity>();
				EntityDig(component);
			}
		}
		else if (Grid.ObjectLayers[5].ContainsKey(cell))
		{
			GameObject gameObject2 = Grid.ObjectLayers[5][cell];
			if (!(gameObject2 == null))
			{
				IDigActionEntity component2 = gameObject2.GetComponent<IDigActionEntity>();
				EntityDig(component2);
			}
		}
	}

	public abstract void Dig(int cell, int distFromOrigin);

	protected abstract void EntityDig(IDigActionEntity digAction);
}
""";
    private const string NativeMarkAction = """
using Klei.Actions;
using UnityEngine;

namespace Klei.Input;

[Action("Mark Cell")]
public class MarkCellDigAction : DigAction
{
	public override void Dig(int cell, int distFromOrigin)
	{
		GameObject gameObject = DigTool.PlaceDig(cell, distFromOrigin);
		if (gameObject != null)
		{
			Prioritizable component = gameObject.GetComponent<Prioritizable>();
			if (component != null)
			{
				component.SetMasterPriority(ToolMenu.Instance.PriorityScreen.GetLastSelectedPriority());
			}
		}
	}

	protected override void EntityDig(IDigActionEntity digActionEntity)
	{
		digActionEntity?.MarkForDig();
	}
}
""";
}
