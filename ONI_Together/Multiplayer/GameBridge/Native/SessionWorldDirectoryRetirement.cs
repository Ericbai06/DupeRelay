using System;
using System.Collections.Generic;
using System.IO;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    /// <summary>Reclaims an explicit snapshot of old session folders off the game thread.</summary>
    internal sealed class SessionWorldDirectoryRetirement
    {
        private readonly object _gate = new object();
        private readonly System.Action<System.Action> _schedule;
        private readonly System.Action<string> _warning;
        private string _loaded;
        private string _pending;

        internal SessionWorldDirectoryRetirement(System.Action<System.Action> schedule,
            System.Action<string> warning)
        {
            _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
            _warning = warning ?? throw new ArgumentNullException(nameof(warning));
        }

        internal void ProtectPending(string folder)
        {
            lock (_gate) _pending = Path.GetFullPath(folder);
        }

        internal void MarkLoaded()
        {
            lock (_gate)
            {
                if (_pending == null) return;
                _loaded = _pending;
                _pending = null;
            }
        }

        internal void Queue(IReadOnlyList<string> folders)
        {
            // Enumerate on the caller, never when the delayed worker starts:
            // a later load's new directory must not enter an earlier sweep.
            var captured = new string[folders.Count];
            for (int index = 0; index < folders.Count; index++)
                captured[index] = Path.GetFullPath(folders[index]);
            if (captured.Length != 0) _schedule(() => Retire(captured));
        }

        private void Retire(string[] folders)
        {
            foreach (string folder in folders)
            {
                try
                {
                    string retired;
                    lock (_gate)
                    {
                        if (string.Equals(folder, _loaded, StringComparison.Ordinal)
                            || string.Equals(folder, _pending, StringComparison.Ordinal)
                            || !Directory.Exists(folder)) continue;
                        // Only the rename is protected. Recursive deletion can
                        // take seconds and must not hold a lock the next load
                        // needs. A fresh GUID also keeps simultaneous sweeps
                        // from deleting a newly created folder at an old path.
                        retired = Path.Combine(Path.GetDirectoryName(folder),
                            "session-retired-" + Guid.NewGuid().ToString("N"));
                        Directory.Move(folder, retired);
                    }
                    Directory.Delete(retired, recursive: true);
                }
                catch (Exception error)
                {
                    _warning("[native-world-load] an earlier session world could not"
                        + " be retired: " + folder + ": " + error.GetBaseException().Message);
                }
            }
        }
    }
}
