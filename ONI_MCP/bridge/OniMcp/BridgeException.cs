using System;

namespace OniAgentMcp
{
    public sealed class BridgeException : Exception
    {
        public string Code { get; }
        public bool? Retryable { get; }
        public bool? OutcomeMayHaveChanged { get; }
        public BridgeException(string code, string message, bool retryable, bool outcomeMayHaveChanged) : base(message)
        { Code = code; Retryable = retryable; OutcomeMayHaveChanged = outcomeMayHaveChanged; }
        public BridgeException(string code, string message) : base(message) { Code = code; }
        public BridgeException(string code, string message, Exception inner) : base(message, inner) { Code = code; }
    }
}
