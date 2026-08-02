namespace ONI_Together.Multiplayer.Common.Session
{
    public enum P13AdmissionMode
    {
        Fresh = 1,
        Reconnect = 2
    }

    public enum ClientRestoreSourceKind
    {
        AdmissionSnapshot = 1,
        AppliedCheckpointStore = 2
    }

    public enum ClientRestoreExecutionKind
    {
        ColdNativeSnapshot = 1,
        LiveNativeRebind = 2
    }
}
