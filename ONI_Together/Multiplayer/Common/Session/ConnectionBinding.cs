using System;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class ConnectionBinding : IEquatable<ConnectionBinding>
    {
        public string ConnectionId { get; }
        public string BindingId { get; }
        public ConnectionGeneration ConnectionGeneration { get; }
        public string AuthenticatedSenderId { get; }

        public ConnectionBinding(
            string connectionId,
            string bindingId,
            ConnectionGeneration connectionGeneration,
            string authenticatedSenderId)
        {
            ConnectionId = Require(connectionId, nameof(connectionId));
            BindingId = Require(bindingId, nameof(bindingId));
            if (connectionGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(connectionGeneration));
            ConnectionGeneration = connectionGeneration;
            AuthenticatedSenderId = Require(authenticatedSenderId, nameof(authenticatedSenderId));
        }

        public bool Equals(ConnectionBinding other)
            => other != null
                && ConnectionGeneration == other.ConnectionGeneration
                && string.Equals(ConnectionId, other.ConnectionId, StringComparison.Ordinal)
                && string.Equals(BindingId, other.BindingId, StringComparison.Ordinal)
                && string.Equals(AuthenticatedSenderId, other.AuthenticatedSenderId, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as ConnectionBinding);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(ConnectionId);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(BindingId);
                hash = (hash * 397) ^ ConnectionGeneration.GetHashCode();
                return (hash * 397) ^ StringComparer.Ordinal.GetHashCode(AuthenticatedSenderId);
            }
        }

        private static string Require(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("A connection binding identity is required.", parameterName);
            return value;
        }
    }
}
