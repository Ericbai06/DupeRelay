namespace ONI_Together.Multiplayer.Host
{
    internal sealed class AuthorityTransactionGate
    {
        internal object SyncRoot { get; } = new object();
    }
}
