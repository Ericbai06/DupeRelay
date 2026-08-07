namespace ONI_Together.Multiplayer.GameBridge.Native.Abi
{
    public enum NativeAssemblyRole
    {
        Game = 1,
        FirstPass = 2,
        UnityCore = 3
    }

    public enum NativeAbiTargetInventory
    {
        ProtocolSurface = 1,
        RuntimeInfrastructure = 2
    }

    public enum NativeMethodMemberKind
    {
        Method = 1,
        PropertyGetter = 2,
        PropertySetter = 3
    }
}
