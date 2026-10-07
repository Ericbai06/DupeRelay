using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeWorldLoadOperationSlot :
        INativeWorldLoadPort,
        IFreshHostNativeWorldLoadPort
    {
        private readonly object _gate = new();
        private readonly NativeTargetHandlePort _nativeTargets;
        private NativeWorldLoadRequest _armed;
        private NativeWorldLoadOperationAttachment _active;
        private static SessionWorldDirectoryRetirement _retirement;

        public NativeWorldLoadOperationSlot(NativeTargetHandlePort nativeTargets)
        {
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public void ArmFreshHost(WorldLoadCapability capability)
            => Arm(new NativeWorldLoadRequest(
                capability,
                NativeWorldLoadKind.GeneratedWorld));

        public NativeWorldLoadResult Load(
            NativeWorldLoadRequest request,
            ISnapshotArtifactReadPort artifacts)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (request.Kind == NativeWorldLoadKind.SnapshotArtifact
                && artifacts == null)
            {
                throw new ArgumentNullException(nameof(artifacts));
            }
            Arm(request);
            bool succeeded;
            try
            {
                succeeded = InvokeNativeLoad(request, artifacts);
            }
            catch
            {
                Abandon(request);
                throw;
            }
            if (!succeeded)
            {
                Abandon(request);
                return NativeWorldLoadResult.Failure(
                    $"Native {request.Kind} native load returned false.");
            }
            if (request.Kind == NativeWorldLoadKind.GeneratedWorld)
                RequireCompletedLoad(request);
            return NativeWorldLoadResult.Success;
        }

        internal NativeWorldLoadOperationAttachment AttachNativeLoad(
            NativeWorldLoadKind kind)
        {
            lock (_gate)
            {
                if (_active != null)
                {
                    throw new InvalidOperationException(
                        "A generation-bound native world load is already active.");
                }
                if (_armed == null)
                    return null;
                if (_armed.Kind != kind)
                {
                    _armed = null;
                    throw new InvalidOperationException(
                        "Native world-load entrypoint conflicts with the armed operation.");
                }
                var attachment = new NativeWorldLoadOperationAttachment(_armed);
                _armed = null;
                _active = attachment;
                try
                {
                    _nativeTargets.ResetForWorldLoad();
                    return attachment;
                }
                catch (Exception exception)
                {
                    attachment.RecordTerminalFailure(exception);
                    _active = null;
                    throw;
                }
            }
        }

        internal void RecordLoadResult(
            NativeWorldLoadOperationAttachment attachment,
            bool succeeded)
        {
            if (attachment == null)
                return;
            lock (_gate)
            {
                RequireActiveAttachment(attachment);
                attachment.RecordResult(succeeded);
                Diagnostics.ProductionLog.Log("[session-loading] native-deserialize elapsedMs="
                    + attachment.ElapsedMilliseconds + " succeeded=" + succeeded);
                if (!succeeded)
                    _active = null;
            }
        }

        internal NativeWorldLoadCompletion CompleteNativeSpawn()
        {
            lock (_gate)
            {
                NativeWorldLoadOperationAttachment attachment = _active;
                if (attachment == null) return null;
                if (!attachment.LoadSucceeded)
                {
                    throw new InvalidOperationException(
                        "World spawn arrived before its native load completed.");
                }
                var completion = new NativeWorldLoadCompletion(attachment.Request);
                _active = null;
                _retirement?.MarkLoaded();
                return completion;
            }
        }

        internal bool TryAbandonNativeLoad(
            NativeWorldLoadOperationAttachment attachment,
            Exception exception)
        {
            if (attachment == null) return false;
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));
            lock (_gate)
            {
                if (!ReferenceEquals(_active, attachment)) return false;
                attachment.RecordTerminalFailure(exception);
                _active = null;
                return true;
            }
        }

        private void Arm(NativeWorldLoadRequest request)
        {
            lock (_gate)
            {
                if (_armed != null || _active != null)
                {
                    throw new InvalidOperationException(
                        "A generation-bound native world load is already active.");
                }
                _armed = request;
            }
        }

        private static bool InvokeNativeLoad(
            NativeWorldLoadRequest request,
            ISnapshotArtifactReadPort artifacts)
            => request.Kind switch
            {
                NativeWorldLoadKind.GeneratedWorld =>
                    SaveLoader.Instance.LoadFromWorldGen(),
                NativeWorldLoadKind.SnapshotArtifact =>
                    LoadSnapshotArtifact(request, artifacts),
                _ => throw new ArgumentOutOfRangeException(nameof(request))
            };

        private static bool LoadSnapshotArtifact(
            NativeWorldLoadRequest request,
            ISnapshotArtifactReadPort artifacts)
        {
            SessionLoadingProgress.SetStage(SessionLoadingStage.PreparingWorld);
            byte[] bytes = artifacts.ReadAllBytes(request.Artifact);
            string path = ResolveSessionSavePath();
            // This whole method returns true the moment the overlay is handed
            // the callback -- the world load itself happens later, off a Unity
            // coroutine -- so a joiner that never leaves the main menu leaves
            // no other trace. Say what was written and that the overlay was
            // asked to run it.
            Diagnostics.ProductionLog.Log(
                "[native-world-load] writing " + bytes.Length
                + " snapshot bytes to " + path + " and handing the scene load"
                + " to LoadingOverlay.");
            File.WriteAllBytes(path, bytes);
            SaveLoader.SetActiveSaveFilePath(path);
            SessionLoadingProgress.SetStage(SessionLoadingStage.LoadingWorld);
            LoadingOverlay.Load(LoadSnapshotWorld);
            Diagnostics.ProductionLog.Log(
                "[native-world-load] LoadingOverlay.Load returned; awaiting the"
                + " scene load callback.");
            return true;
        }

        /// <summary>
        /// The colony a multiplayer session runs in. Sessions get their own
        /// world, in a folder the mod owns, so that neither role loses a
        /// colony to the other and neither role files a session world among
        /// the player's own colonies.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This used to write the session world straight onto
        /// <c>GetActiveSaveFilePath()</c>. For a host that silently rewrote
        /// the very colony it had just been asked to open; for a joiner it
        /// dropped somebody else's world onto whichever save the joiner had
        /// last played, with no copy left behind. Nothing in the load needs
        /// the player's own file -- the bytes are already in hand -- so the
        /// session writes to a folder it owns.
        /// </para>
        /// <para>
        /// That folder then lived under the game's cloud-save prefix, i.e.
        /// <c>cloud_save_files/&lt;user&gt;/</c>: the player's colonies sit
        /// beside it and <c>steam_autocloud.vdf</c> sits with them, so every
        /// join dropped a 2 MB world into the save library and let Steam
        /// replicate it -- and the game's own autosave loop kept following it
        /// there, ten more copies plus timelapse previews per session. Only
        /// the literal name "ONI Together Session" kept it off a real colony;
        /// a player who named a colony that lost it to the next join.
        /// </para>
        /// <para>
        /// A session world is a transient materialisation of the host's
        /// Global Cut, not a member of the player's save library, so it goes
        /// where the mod's other session-scoped state already goes:
        /// <c>&lt;persistentDataPath&gt;/ONI_Together/</c>, alongside
        /// <c>Desyncs</c> and <c>ConnectionLogs</c>. That root is outside
        /// both <c>cloud_save_files</c> and <c>save_files</c>, so Steam never
        /// replicates it and <c>SaveLoader.GetAllFiles</c> -- the load screen
        /// and this mod's own save catalog -- never enumerates it. Each load
        /// gets a fresh subdirectory, so a collision is not improbable but
        /// impossible.
        /// </para>
        /// </remarks>
        private const string SessionColonyName = "ONI Together Session";

        /// <summary>The mod-owned subtree of the game's persistent data.</summary>
        private const string ModOwnedFolderName = "ONI_Together";

        /// <summary>Where session worlds are materialised, one per load.</summary>
        private const string SessionWorldsFolderName = "SessionWorlds";

        private const string SessionWorldFolderPrefix = "session-";

        /// <summary>
        /// The two roots that make up the player's save library. The first is
        /// the one Steam cloud-syncs; the second is the local one the load
        /// screen still lists. A session world belongs in neither.
        /// </summary>
        private static readonly string[] SaveLibraryFolderNames =
        {
            "cloud_save_files", "save_files"
        };

        private static string ResolveSessionSavePath()
        {
            string root = ResolveSessionWorldsRoot();
            RequireOutsideTheSaveLibrary(root);
            RetireEarlierSessionWorlds(root);
            string folder = Path.Combine(
                root, SessionWorldFolderPrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            _retirement?.ProtectPending(folder);
            return Path.Combine(folder, SessionColonyName + ".sav");
        }

        private static string ResolveSessionWorldsRoot()
        {
            string persistentDataPath = UnityEngine.Application.persistentDataPath;
            if (string.IsNullOrWhiteSpace(persistentDataPath))
            {
                throw new InvalidOperationException(
                    "Native snapshot loading has no session folder to write into.");
            }
            return Path.Combine(
                persistentDataPath, ModOwnedFolderName, SessionWorldsFolderName);
        }

        /// <summary>
        /// Fails the load rather than write a session world anywhere inside
        /// the player's save library.
        /// </summary>
        /// <remarks>
        /// The anchor above is a mod-owned folder today, but the thing that
        /// must never happen again is a session world landing among the
        /// player's colonies -- so state that as its own check on the
        /// resolved path instead of trusting whoever edits the anchor next.
        /// </remarks>
        private static void RequireOutsideTheSaveLibrary(string root)
        {
            string resolved = Path.GetFullPath(root);
            string[] segments = resolved.Split(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string segment in segments)
            {
                foreach (string library in SaveLibraryFolderNames)
                {
                    if (!string.Equals(
                            segment, library, StringComparison.OrdinalIgnoreCase))
                        continue;
                    throw new InvalidOperationException(
                        "A session world may not be written inside the player's"
                        + " save library (" + library + "): " + resolved);
                }
            }
        }

        /// <summary>
        /// Drops the session worlds earlier loads left behind, so the mod's
        /// folder retains the loaded world and any pending replacement, rather
        /// than accumulating one full save family per join.
        /// </summary>
        /// <remarks>
        /// A session world is ~2 MB and the game's autosave loop adds ten more
        /// beside it, with a timelapse preview each -- around 70 MB per
        /// session. Nothing reads a session world once its load is over, so
        /// the next load is the moment to drop the last one. Only folders this
        /// method's own naming produced are removed: the sweep must never be
        /// able to reach something it did not write.
        /// </remarks>
        private static void RetireEarlierSessionWorlds(string root)
        {
            if (_retirement == null)
            {
                SynchronizationContext gameThread = SynchronizationContext.Current;
                _retirement = new SessionWorldDirectoryRetirement(
                    work =>
                    {
                        // Unity provides a game-thread context. In a runtime
                        // without it retain synchronous cleanup, so logging
                        // never calls a Unity API from the worker.
                        if (gameThread == null) work();
                        else ThreadPool.QueueUserWorkItem(_ => work());
                    },
                    warning =>
                    {
                        if (gameThread == null) Diagnostics.ProductionLog.LogWarning(warning);
                        else gameThread.Post(_ => Diagnostics.ProductionLog.LogWarning(warning), null);
                    });
            }
            if (!Directory.Exists(root)) return;
            var retired = new List<string>();
            foreach (string folder in Directory.GetDirectories(root))
                if (IsSessionWorldFolder(folder)) retired.Add(folder);
            _retirement.Queue(retired);
        }

        private static bool IsSessionWorldFolder(string folder)
        {
            string name = Path.GetFileName(
                folder.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return !string.IsNullOrEmpty(name)
                && name.StartsWith(
                    SessionWorldFolderPrefix, StringComparison.Ordinal);
        }

        private static void LoadSnapshotWorld()
        {
            Diagnostics.ProductionLog.Log(
                "[native-world-load] scene load callback entered; opening the"
                + " reload window.");
            NativeWorldReloadWindow.Enter();
            SaveLoader.LoadScene();
        }

        private void RequireCompletedLoad(NativeWorldLoadRequest request)
        {
            lock (_gate)
            {
                if (_active == null
                    || !ReferenceEquals(_active.Request, request)
                    || !_active.LoadSucceeded)
                {
                    Clear(request);
                    throw new InvalidOperationException(
                        "Native world load did not complete through the Native lifecycle hooks.");
                }
            }
        }

        private void Abandon(NativeWorldLoadRequest request)
        {
            lock (_gate)
                Clear(request);
        }

        private void Clear(NativeWorldLoadRequest request)
        {
            if (ReferenceEquals(_armed, request))
                _armed = null;
            if (_active != null && ReferenceEquals(_active.Request, request))
                _active = null;
        }

        private void RequireActiveAttachment(
            NativeWorldLoadOperationAttachment attachment)
        {
            if (!ReferenceEquals(_active, attachment))
            {
                throw new InvalidOperationException(
                    "Native world-load callback does not match the active operation.");
            }
        }
    }

    internal sealed class NativeWorldLoadOperationAttachment
    {
        internal NativeWorldLoadRequest Request { get; }
        internal bool LoadSucceeded { get; private set; }
        internal Exception TerminalFailure { get; private set; }
        private bool _resultRecorded;
        private readonly System.Diagnostics.Stopwatch _elapsed =
            System.Diagnostics.Stopwatch.StartNew();
        internal long ElapsedMilliseconds => _elapsed.ElapsedMilliseconds;

        internal NativeWorldLoadOperationAttachment(NativeWorldLoadRequest request)
        {
            Request = request ?? throw new ArgumentNullException(nameof(request));
        }

        internal void RecordResult(bool succeeded)
        {
            if (_resultRecorded)
            {
                throw new InvalidOperationException(
                    "Native world-load result was recorded more than once.");
            }
            _resultRecorded = true;
            LoadSucceeded = succeeded;
        }

        internal void RecordTerminalFailure(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));
            TerminalFailure = exception;
            LoadSucceeded = false;
        }
    }
}
