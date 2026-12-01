using OniAgentMcp;

internal static class NativeInputDispatchTests
{
    public static (string Name, Action Run)[] Cases => new (string, Action)[] {
        ("Input list advertises only current bindings and refreshes after rebinding", Discovery),
        ("An enum allowlisted but unbound action never reads held state or queues input", Unbound),
        ("A live bound shortcut retains exactly one ordered down/up pulse", Bound),
        ("An already held bound shortcut never queues another pulse", Held),
        ("A binding-read failure cannot become a queued input success", BindingFailure),
    };
    private enum Shortcut { BuildCategoryWires, TogglePause, Help }
    private static readonly Dictionary<string, Shortcut> Allowed = new() {
        ["BuildCategoryWires"] = Shortcut.BuildCategoryWires, ["TogglePause"] = Shortcut.TogglePause, ["Help"] = Shortcut.Help
    };
    private static void Discovery()
    {
        var bindings = new HashSet<Shortcut> { Shortcut.TogglePause, Shortcut.Help };
        var first = NativeInputDispatch.Partition(Allowed, bindings.Contains);
        Check(first.Bound.SequenceEqual(new[] { "Help", "TogglePause" }) && first.Unbound.SequenceEqual(new[] { "BuildCategoryWires" }), "Unbound enum advertised as dispatchable.");
        bindings.Clear(); bindings.Add(Shortcut.BuildCategoryWires);
        var changed = NativeInputDispatch.Partition(Allowed, bindings.Contains);
        Check(changed.Bound.SequenceEqual(new[] { "BuildCategoryWires" }) && changed.Unbound.SequenceEqual(new[] { "Help", "TogglePause" }), "Bindings were cached across native rebind.");
        Check(NativeInputDispatch.Partition(Allowed, _ => false).Bound.Count == 0, "Unavailable bindings produced dispatchable actions.");
    }
    private static void Unbound()
    {
        int heldReads = 0, queued = 0;
        try { NativeInputDispatch.Press(Shortcut.BuildCategoryWires, _ => false, _ => { heldReads++; return false; }, (_, _) => queued++); }
        catch (BridgeException error)
        {
            Check(error.Code == "input_unbound" && error.OutcomeMayHaveChanged == false && error.Retryable == false,
                "Unbound refusal did not preserve the explicit unchanged outcome.");
            Check(heldReads == 0 && queued == 0, "Unbound action entered native input state or queue."); return;
        }
        throw new Exception("Unbound enum action was accepted.");
    }
    private static void Bound()
    {
        int checks = 0; var queued = new List<(Shortcut Action, bool Down)>();
        NativeInputDispatch.Press(Shortcut.TogglePause, action => { checks++; return action == Shortcut.TogglePause; }, _ => false,
            (action, down) => queued.Add((action, down)));
        Check(checks == 1 && queued.SequenceEqual(new[] { (Shortcut.TogglePause, true), (Shortcut.TogglePause, false) }), "Native pulse was changed or dispatched twice.");
    }
    private static void Held()
    {
        int queued = 0;
        try { NativeInputDispatch.Press(Shortcut.TogglePause, _ => true, _ => true, (_, _) => queued++); }
        catch (BridgeException error) { Check(error.Code == "input_busy" && queued == 0 && error.OutcomeMayHaveChanged == false, "Held input was queued."); return; }
        throw new Exception("Held shortcut was accepted.");
    }
    private static void BindingFailure()
    {
        var expected = new InvalidOperationException("Binding read failed"); int queued = 0;
        try { NativeInputDispatch.Press(Shortcut.Help, _ => throw expected, _ => false, (_, _) => queued++); }
        catch (InvalidOperationException error) { Check(ReferenceEquals(error, expected) && queued == 0, "Binding-read failure was hidden or queued input."); return; }
        throw new Exception("Binding-read failure was hidden.");
    }
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
}
