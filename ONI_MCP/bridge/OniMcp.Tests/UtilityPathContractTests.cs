using OniAgentMcp;

internal static class UtilityPathContractTests
{
    public static (string Name, Action Run)[] Cases => new (string, Action)[] {
        ("Utility paths preserve bends and reverse traversal without diagonal or row-wrap edges", Paths),
        ("Utility path reconnects existing pieces without requiring construction materials", Construction),
    };
    private static void Paths()
    {
        UtilityPathContract.Validate(new[] { 11 }, 10);
        UtilityPathContract.Validate(new[] { 11, 12, 22, 23, 13 }, 10);
        UtilityPathContract.Validate(new[] { 13, 23, 22, 12, 11 }, 10);
        UtilityPathContract.Validate(Enumerable.Range(0, 128).ToArray(), 300);
        foreach (int[] invalid in new[] { Array.Empty<int>(), new[] { 1, 1 }, new[] { 1, 12 }, new[] { 9, 10 }, new[] { 1, 3 }, new[] { -1 }, new[] { 11, 12, 22, 21, 11 }, Enumerable.Range(0, 129).ToArray() })
        {
            try { UtilityPathContract.Validate(invalid, 10); }
            catch (BridgeException error) { if (error.Code == "INVALID_ARGUMENT") continue; throw; }
            throw new Exception("Invalid utility path accepted.");
        }
    }
    private static void Construction()
    {
        if (UtilityPathContract.RequiresConstruction(new[] { true, true, true })) throw new Exception("Reconnecting matching existing cells should not require new resources.");
        if (!UtilityPathContract.RequiresConstruction(new[] { true, false, true })) throw new Exception("A new or different-material piece still requires construction.");
        if (!UtilityPathContract.RequiresConstruction(new[] { false })) throw new Exception("An empty single cell still requires construction.");
    }
}
