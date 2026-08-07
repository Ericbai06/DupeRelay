using System;
using System.Globalization;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeSocialProposalIngress
    {
        private static readonly SocialProposalCodec<ScheduleRowProposal> Codec = new();
        private static long _nextCausalSequence;

        internal static bool ShiftTimetablePrefix(
            Schedule __instance,
            bool up,
            int timetableToShiftIdx,
            ref bool __result)
        {
            if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
                    out SocialHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            int scheduleIndex = ResolveScheduleIndex(__instance);
            if (scheduleIndex < 0 || timetableToShiftIdx < 0)
            {
                __result = false;
                return false;
            }
            HarmonyCallDisposition disposition = bridge.Enter(
                bindings.ScheduleShift,
                () => Capture(scheduleIndex, up, timetableToShiftIdx));
            if (disposition == HarmonyCallDisposition.SkipOriginal)
                __result = true;
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        private static int ResolveScheduleIndex(Schedule schedule)
        {
            if (schedule == null || ScheduleManager.Instance?.schedules == null)
                return -1;
            return ScheduleManager.Instance.schedules.IndexOf(schedule);
        }

        private static NativeProposal Capture(
            int scheduleIndex,
            bool up,
            int timetableToShiftIdx)
        {
            var proposal = new ScheduleRowProposal(
                scheduleIndex,
                up ? ScheduleRowAction.ShiftUp : ScheduleRowAction.ShiftDown,
                timetableToShiftIdx);
            return new NativeProposal(
                SocialContractIds.ScheduleRowProposal,
                NextCausalKey(),
                Codec.Encode(proposal));
        }

        private static string NextCausalKey()
        {
            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException(
                    "Native schedule shift proposal sequence overflowed.");
            return SocialContractIds.ScheduleRowProposal.Value + ":"
                + sequence.ToString(CultureInfo.InvariantCulture);
        }
    }
}
