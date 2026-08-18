using System;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public enum MultiplayerRuntimeRole
    {
        Host = 1,
        Client = 2
    }

    internal sealed class RuntimeRoleSlot
    {
        private readonly object _gate = new object();
        private MultiplayerRuntimeRole? _role;

        internal bool TryGet(out MultiplayerRuntimeRole role)
        {
            lock (_gate)
            {
                role = _role.GetValueOrDefault();
                return _role.HasValue;
            }
        }

        internal void Bind(MultiplayerRuntimeRole role)
        {
            lock (_gate)
            {
                if (!Enum.IsDefined(typeof(MultiplayerRuntimeRole), role))
                    throw new ArgumentOutOfRangeException(nameof(role));
                if (_role.HasValue)
                    throw new InvalidOperationException(
                        "A multiplayer session role is already bound.");
                _role = role;
                // Every log line is stamped with this. A two-machine log is
                // unreadable without knowing which side wrote which line.
                Diagnostics.ProductionLog.NoteRole(
                    role.ToString().ToLowerInvariant());
            }
        }

        internal void Reset()
        {
            lock (_gate)
            {
                _role = null;
                // And the stamp with it. A process that has been a client and
                // is now hosting wrote every line of its host activation under
                // "[client t22770]" -- a role it no longer had and a tick from a
                // session that had ended -- which reads as the host having taken
                // the joiner's branch. Two people lost an afternoon to that.
                Diagnostics.ProductionLog.ForgetRoleAndTick();
            }
        }
    }
}
