using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public interface IU59NativeLayoutProducerIngress
    {
        void ObserveBucketRegistration(
            MethodInfo target,
            StateMachineUpdater updater,
            UpdateRate rate,
            StateMachineUpdater.BaseUpdateBucket bucket);

        void AbortBucketRegistration(
            MethodInfo target,
            StateMachineUpdater updater,
            UpdateRate rate,
            StateMachineUpdater.BaseUpdateBucket bucket,
            Exception failure);
    }

    public sealed class U59NativeLayoutProducerIngress
        : IU59NativeLayoutProducerIngress
    {
        private readonly U59NativeLayoutProductionSession _session;
        private readonly FieldInfo _bucketGroups;
        private readonly FieldInfo _simBucketGroups;
        private readonly FieldInfo _renderBucketGroups;
        private readonly FieldInfo _renderEveryTickBucketGroups;
        private readonly FieldInfo _bucketFrames;
        private readonly FieldInfo _bucketFrame;
        private readonly FieldInfo _bucketName;

        public U59NativeLayoutProducerIngress(
            U59NativeLayoutProductionSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _bucketGroups = RequireField(typeof(StateMachineUpdater), "bucketGroups");
            _simBucketGroups = RequireField(typeof(StateMachineUpdater), "simBucketGroups");
            _renderBucketGroups = RequireField(
                typeof(StateMachineUpdater), "renderBucketGroups");
            _renderEveryTickBucketGroups = RequireField(
                typeof(StateMachineUpdater), "renderEveryTickBucketGroups");
            _bucketFrames = RequireField(
                typeof(StateMachineUpdater.BucketGroup), "bucketFrames");
            _bucketFrame = RequireField(
                typeof(StateMachineUpdater.BaseUpdateBucket), "frame");
            _bucketName = RequireField(
                typeof(StateMachineUpdater.BaseUpdateBucket),
                "<name>k__BackingField");
        }

        public U59NativeLayoutProductionSession Session => _session;

        public void ObserveBucketRegistration(
            MethodInfo target,
            StateMachineUpdater updater,
            UpdateRate rate,
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            // Outside a collection window this is not a producer callback at all.
            // ONI keeps creating state machines lazily for the whole session
            // (StateMachineManager.CreateStateMachine on the first Telepad, and so on
            // for every building type), so post-seal AddBucket calls are ordinary
            // gameplay, not a terminal fault.
            if (!_session.IsCollecting)
                return;
            try
            {
                // SimAndRenderScheduler drives sim and render updaters through the
                // same AddBucket call. Render buckets are presentation state and are
                // excluded from the canonical layout by design, so they are skipped
                // rather than faulted; only a group belonging to no known array is a
                // real ABI fault.
                if (!TryCapture(updater, rate, bucket,
                        out BucketRegistrationFacts facts))
                    return;
                _session.RequireActiveGeneration();
                _session.RequireRegisteredTarget(
                    target, U59NativeLayoutObservationKind.BucketRegistration);
                U59NativeLayoutProducerContext context = _session.Targets
                    .CreateBucketContext(
                        target,
                        bucket.GetType(),
                        facts.Name,
                        (int)rate);
                _session.RecordBucketRegistration(
                    context,
                    facts.GroupIndex,
                    facts.Frame,
                    facts.FrameLocalSlot);
            }
            catch (Exception error)
            {
                if (_session.State != U59NativeLayoutProductionSessionState.Terminal)
                    _session.MarkRecoveryRequired(error);
                throw;
            }
        }

        public void AbortBucketRegistration(
            MethodInfo target,
            StateMachineUpdater updater,
            UpdateRate rate,
            StateMachineUpdater.BaseUpdateBucket bucket,
            Exception failure)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (updater == null) throw new ArgumentNullException(nameof(updater));
            if (bucket == null) throw new ArgumentNullException(nameof(bucket));
            _session.MarkRecoveryRequired(
                failure ?? throw new ArgumentNullException(nameof(failure)));
        }

        private bool TryCapture(
            StateMachineUpdater updater,
            UpdateRate rate,
            StateMachineUpdater.BaseUpdateBucket bucket,
            out BucketRegistrationFacts facts)
        {
            facts = null;
            if (updater == null) throw new ArgumentNullException(nameof(updater));
            if (bucket == null) throw new ArgumentNullException(nameof(bucket));
            if (!(_bucketGroups.GetValue(updater) is IList allGroups)
                || !(_simBucketGroups.GetValue(updater) is IList simGroups)
                || !(_renderBucketGroups.GetValue(updater) is IList renderGroups)
                || !(_renderEveryTickBucketGroups.GetValue(updater)
                    is IList renderEveryTickGroups))
                throw new InvalidOperationException(
                    "U59 state-machine bucket group ABI is unavailable.");
            int rateIndex = (int)rate;
            if (rateIndex < 0 || rateIndex >= allGroups.Count)
                throw new InvalidOperationException(
                    "U59 state-machine update rate has no bucket group.");
            object group = allGroups[rateIndex];
            int groupIndex = IndexOfReference(simGroups, group);
            if (groupIndex < 0)
            {
                if (IndexOfReference(renderGroups, group) >= 0
                    || IndexOfReference(renderEveryTickGroups, group) >= 0)
                    return false;
                throw new InvalidOperationException(
                    "U59 bucket group belongs to no known state-machine group array "
                    + "and cannot be classified for canonical layout.");
            }
            if (!(_bucketFrames.GetValue(group) is IList frames))
                throw new InvalidOperationException(
                    "U59 simulation bucket group exposes no frame layout.");
            int frame = Convert.ToInt32(_bucketFrame.GetValue(bucket));
            if (frame < 0 || frame >= frames.Count || !(frames[frame] is IList frameItems))
                throw new InvalidOperationException(
                    "U59 bucket frame is outside the exact native layout.");
            int frameLocalSlot = IndexOfReference(frameItems, bucket);
            string name = _bucketName.GetValue(bucket) as string;
            if (frameLocalSlot < 0 || string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException(
                    "U59 bucket registration identity is unavailable.");
            facts = new BucketRegistrationFacts(
                name, groupIndex, frame, frameLocalSlot);
            return true;
        }

        private static int IndexOfReference(IList values, object target)
        {
            for (int index = 0; index < values.Count; index++)
                if (ReferenceEquals(values[index], target))
                    return index;
            return -1;
        }

        private static FieldInfo RequireField(Type type, string name)
            => AccessTools.Field(type, name)
                ?? throw new MissingFieldException(type.FullName, name);

        private sealed class BucketRegistrationFacts
        {
            internal string Name { get; }
            internal int GroupIndex { get; }
            internal int Frame { get; }
            internal int FrameLocalSlot { get; }

            internal BucketRegistrationFacts(
                string name,
                int groupIndex,
                int frame,
                int frameLocalSlot)
            {
                Name = name;
                GroupIndex = groupIndex;
                Frame = frame;
                FrameLocalSlot = frameLocalSlot;
            }
        }
    }
}
