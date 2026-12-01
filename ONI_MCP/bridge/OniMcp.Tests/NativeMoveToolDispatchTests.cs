using OniAgentMcp;

internal static class NativeMoveToolDispatchTests
{
    public static (string Name, Action Run)[] Cases => new (string, Action)[] {
        ("Move uses the native command boundary and restores prior UI context", Normal),
        ("Canonical move capture is asynchronous and retains exact actor/cell after context restoration", Canonical),
        ("Native move failure restores both target fields", Failure),
        ("Move rejects an unverified native module", Module),
    };
    private static NativeMoveToolDispatch.Binding Binding() => NativeMoveToolDispatch.Discover(typeof(MoveToLocationTool).Module.ModuleVersionId);
    private static void Normal()
    {
        var originalNavigator = new Navigator(); var originalMovable = new Movable();
        var tool = new MoveToLocationTool(originalNavigator, originalMovable);
        var navigator = new Navigator(); var movable = new Movable();
        Binding().Invoke(tool, navigator, null, 93548);
        Check(tool.Calls == 1 && navigator.Monitor.TargetCell == 93548 && originalNavigator.Monitor.TargetCell == -1, "Wrong monitor target.");
        Check(tool.ContextIs(originalNavigator, originalMovable), "Native UI context changed.");
        Binding().Invoke(tool, null, movable, 234);
        Check(tool.Calls == 2 && movable.TargetCell == 234 && originalMovable.TargetCell == -1, "Wrong hauling target.");
        Check(tool.ContextIs(originalNavigator, originalMovable) && tool.Activations == 0, "Dispatch activated a UI tool.");
    }
    private static void Canonical()
    {
        var original = new Navigator(); var tool = new MoveToLocationTool(original, null) { CanonicalCapture = true };
        var navigator = new Navigator(); var movable = new Movable();
        Binding().Invoke(tool, navigator, null, 93548);
        Check(tool.Calls == 1 && navigator.Monitor.TargetCell == -1, "Capture mutated the local monitor before canonical execution.");
        Check(tool.CapturedNavigator == navigator && tool.CapturedCell == 93548 && tool.ContextIs(original, null), "Capture lost exact target or cell.");
        tool.ExecuteCaptured();
        Check(navigator.Monitor.TargetCell == 93548 && original.Monitor.TargetCell == -1, "Canonical execution used restored UI selection.");
        Binding().Invoke(tool, null, movable, 77);
        Check(movable.TargetCell == -1 && tool.CapturedMovable == movable && tool.CapturedCell == 77, "Hauling capture mutated or lost target.");
        tool.ExecuteCaptured(); Check(movable.TargetCell == 77 && tool.ContextIs(original, null), "Hauling canonical execution lost context.");
    }
    private static void Failure()
    {
        var originalNavigator = new Navigator(); var originalMovable = new Movable();
        var tool = new MoveToLocationTool(originalNavigator, originalMovable) { Throw = true };
        try { Binding().Invoke(tool, new Navigator(), null, 1); }
        catch (BridgeException error)
        {
            Check(error.Code == "native_action_failed" && tool.ContextIs(originalNavigator, originalMovable), "Failure changed UI context.");
            return;
        }
        throw new Exception("Native failure was hidden.");
    }
    private static void Module()
    {
        try { NativeMoveToolDispatch.Discover(Guid.Empty); }
        catch (BridgeException error) { Check(error.Code == "unsupported_game_version", "Wrong ABI error."); return; }
        throw new Exception("Unverified game ABI accepted.");
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}

// The linked production binding calls these native tool shapes. The setter
// emulates the stock branch and a Harmony prefix that captures before it runs.
public sealed class Navigator { public Monitor Monitor = new(); }
public sealed class Monitor { public int TargetCell = -1; public void MoveToLocation(int cell) => TargetCell = cell; }
public sealed class Movable { public int TargetCell = -1; public void MoveToLocation(int cell) => TargetCell = cell; }
public sealed class MoveToLocationTool
{
    private Navigator targetNavigator;
    private Movable targetMovable;
    public int Calls, Activations, CapturedCell;
    public bool Throw, CanonicalCapture;
    public Navigator CapturedNavigator;
    public Movable CapturedMovable;
    public MoveToLocationTool(Navigator navigator, Movable movable) { targetNavigator = navigator; targetMovable = movable; }
    public bool ContextIs(Navigator navigator, Movable movable) => ReferenceEquals(targetNavigator, navigator) && ReferenceEquals(targetMovable, movable);
    private void SetMoveToLocation(int cell)
    {
        Calls++;
        if (Throw) throw new InvalidOperationException("test native callback exception");
        if (CanonicalCapture) { CapturedNavigator = targetNavigator; CapturedMovable = targetMovable; CapturedCell = cell; return; }
        if (targetNavigator != null) targetNavigator.Monitor.MoveToLocation(cell);
        else if (targetMovable != null) targetMovable.MoveToLocation(cell);
    }
    public void ExecuteCaptured()
    {
        if (CapturedNavigator != null) CapturedNavigator.Monitor.MoveToLocation(CapturedCell);
        else CapturedMovable.MoveToLocation(CapturedCell);
    }
}
