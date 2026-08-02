using System;
using System.Reflection;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.U59.Harmony
{
    internal sealed class U59NativeProducerCallbackState
    {
        internal U59NativeProducerCallbackState(
            MethodInfo target,
            StateMachineUpdater updater,
            UpdateRate rate,
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
            Updater = updater ?? throw new ArgumentNullException(nameof(updater));
            Bucket = bucket ?? throw new ArgumentNullException(nameof(bucket));
            Rate = rate;
        }

        internal MethodInfo Target { get; }
        internal StateMachineUpdater Updater { get; }
        internal UpdateRate Rate { get; }
        internal StateMachineUpdater.BaseUpdateBucket Bucket { get; }
        internal bool Observed { get; set; }
    }

    internal static class U59NativeProducerCallbacks
    {
        internal static void AddBucketPrefix(
            StateMachineUpdater __instance,
            UpdateRate update_rate,
            StateMachineUpdater.BaseUpdateBucket bucket,
            out U59NativeProducerCallbackState __state)
            => __state = new U59NativeProducerCallbackState(
                U59HarmonyBootstrap.RequireNativeProducerTarget(),
                __instance,
                update_rate,
                bucket);

        internal static void AddBucketPostfix(
            U59NativeProducerCallbackState __state)
        {
            if (__state == null)
                throw new ArgumentNullException(nameof(__state));
            U59HarmonyBootstrap.RequireNativeProducerIngress()
                .ObserveBucketRegistration(
                    __state.Target,
                    __state.Updater,
                    __state.Rate,
                    __state.Bucket);
            __state.Observed = true;
        }

        internal static Exception AddBucketFinalizer(
            Exception __exception,
            U59NativeProducerCallbackState __state)
        {
            if (__exception == null || __state == null || __state.Observed)
                return __exception;
            U59HarmonyBootstrap.RequireNativeProducerIngress()
                .AbortBucketRegistration(
                    __state.Target,
                    __state.Updater,
                    __state.Rate,
                    __state.Bucket,
                    __exception);
            return __exception;
        }
    }
}
