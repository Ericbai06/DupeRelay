using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59WorldLoadOperationSlot :
        INativeWorldLoadPort,
        IFreshHostNativeWorldLoadPort
    {
        private readonly object _gate = new();
        private readonly U59NativeTargetHandlePort _nativeTargets;
        private NativeWorldLoadRequest _armed;
        private U59WorldLoadOperationAttachment _active;

        public U59WorldLoadOperationSlot(U59NativeTargetHandlePort nativeTargets)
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
                    $"U59 {request.Kind} native load returned false.");
            }
            RequireCompletedLoad(request);
            return NativeWorldLoadResult.Success;
        }

        internal U59WorldLoadOperationAttachment AttachNativeLoad(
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
                var attachment = new U59WorldLoadOperationAttachment(_armed);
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
            U59WorldLoadOperationAttachment attachment,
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
                U59WorldLoadOperationAttachment attachment = _active;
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
            U59WorldLoadOperationAttachment attachment,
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
                    SaveLoader.Instance.Load(
                        new FastReader(artifacts.ReadAllBytes(request.Artifact))),
                _ => throw new ArgumentOutOfRangeException(nameof(request))
            };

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
                        "Native world load did not complete through the U59 lifecycle hooks.");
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
            U59WorldLoadOperationAttachment attachment)
        {
            if (!ReferenceEquals(_active, attachment))
            {
                throw new InvalidOperationException(
                    "Native world-load callback does not match the active operation.");
            }
        }
    }

    internal sealed class U59WorldLoadOperationAttachment
    {
        internal NativeWorldLoadRequest Request { get; }
        internal bool LoadSucceeded { get; private set; }
        internal Exception TerminalFailure { get; private set; }
        private bool _resultRecorded;

        internal U59WorldLoadOperationAttachment(NativeWorldLoadRequest request)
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
