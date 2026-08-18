using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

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
            LoadingOverlay.Load(LoadSnapshotWorld);
            Diagnostics.ProductionLog.Log(
                "[native-world-load] LoadingOverlay.Load returned; awaiting the"
                + " scene load callback.");
            return true;
        }

        /// <summary>
        /// The colony a multiplayer session runs in. Sessions get their own
        /// save so that neither role loses a colony to the other.
        /// </summary>
        /// <remarks>
        /// This used to write the session world straight onto
        /// <c>GetActiveSaveFilePath()</c>. For a host that silently rewrote
        /// the very colony it had just been asked to open; for a joiner it
        /// dropped somebody else's world onto whichever save the joiner had
        /// last played, with no copy left behind. Nothing in the load needs
        /// the player's own file -- the bytes are already in hand -- so the
        /// session writes to a folder it owns.
        /// </remarks>
        private const string SessionColonyName = "ONI Together Session";

        private static string ResolveSessionSavePath()
        {
            string prefix = SaveLoader.GetCloudSavePrefix();
            if (string.IsNullOrWhiteSpace(prefix))
                prefix = SaveLoader.GetSavePrefixAndCreateFolder();
            if (string.IsNullOrWhiteSpace(prefix))
            {
                throw new InvalidOperationException(
                    "Native snapshot loading has no save folder to write into.");
            }
            string folder = Path.Combine(prefix, SessionColonyName);
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, SessionColonyName + ".sav");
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
