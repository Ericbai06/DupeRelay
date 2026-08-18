namespace ONI_Together.Multiplayer.Common.Session
{
    /// <summary>
    /// How a client was admitted. One case: every join is a fresh admission.
    /// </summary>
    /// <remarks>
    /// A Reconnect case existed and was unreachable -- nothing ever built the
    /// ClientReconnect it needed, so the host never issued an admission in that
    /// mode and everything gated on it was dead. The member is gone rather than
    /// retained-and-unused so that a peer on an older build, which does send the
    /// old value, is refused by the Enum.IsDefined check at decode instead of
    /// being admitted into a mode this build no longer implements.
    /// </remarks>
    public enum AdmissionMode
    {
        Fresh = 1
    }

    /// <summary>Where a joining client's world state comes from.</summary>
    /// <remarks>
    /// AppliedCheckpointStore was reachable only on the reconnect branch; see
    /// <see cref="AdmissionMode"/>.
    /// </remarks>
    public enum ClientRestoreSourceKind
    {
        AdmissionSnapshot = 1
    }

    /// <summary>How that state is brought up.</summary>
    /// <remarks>
    /// LiveNativeRebind was reachable only on the reconnect branch; see
    /// <see cref="AdmissionMode"/>.
    /// </remarks>
    public enum ClientRestoreExecutionKind
    {
        ColdNativeSnapshot = 1
    }
}
