using System;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Social;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>Optional main-thread management API. True means the canonical boundary handled the request, not an execution acknowledgement.</summary>
    public static class NativeDuplicantPolicyApi
    {
        public static int ApiVersion => 1;

        public static bool DispatchSchedule(string action, Schedule schedule, int index,
            string value, bool flag, GameObject minion)
            => NativeSocialProposalIngress.DispatchSchedule(action, schedule, index, value, flag, minion);

        public static bool DispatchConsumable(GameObject minion, string consumableId, bool permitted)
            => NativeSocialProposalIngress.DispatchConsumable(minion, consumableId, permitted);
    }

    internal static partial class NativeSocialProposalIngress
    {
        private static bool RequireExternalRuntime(out SocialHarmonyIngressBindings bindings, out HarmonySyncBridge bridge)
        {
            bindings = null;
            bridge = null;
            if (NativeHarmonyBootstrap.TerminalWorldBlocksSimulation())
                throw new InvalidOperationException("The multiplayer world is stopped after a terminal failure.");
            if (!CanonicalSessionWindow.IsOpen) return false;
            if (!TryGetSocialRuntime(out bindings, out bridge))
                throw new InvalidOperationException("The multiplayer management proposal runtime is unavailable.");
            if (NativeHarmonyBootstrap.IsExecutingCanonicalTick)
                throw new InvalidOperationException("External management requests cannot run inside a canonical simulation mutation.");
            return true;
        }

        internal static bool DispatchSchedule(string action, Schedule schedule, int index,
            string value, bool flag, GameObject minion)
        {
            if (!RequireExternalRuntime(out SocialHarmonyIngressBindings bindings, out HarmonySyncBridge bridge)) return false;
            HarmonyIngressBinding ingress;
            NativeProposal proposal;
            int scheduleIndex = action == "create" ? 0 : RequireScheduleIndex(schedule);
            switch (action)
            {
                case "setBlock":
                    if (index < 0 || index >= schedule.blocks.Count || Db.Get().ScheduleGroups.Get(value) == null)
                        throw new ArgumentException("Unknown schedule block or group.");
                    ingress = bindings.SchedulePaint;
                    proposal = Encode(SocialContractIds.ScheduleBlockProposal, ScheduleBlockCodec,
                        new ScheduleBlockProposal(scheduleIndex, index, value));
                    break;
                case "rename":
                case "alarm":
                    ingress = action == "rename" ? bindings.ScheduleName : bindings.ScheduleAlarm;
                    proposal = Encode(SocialContractIds.ScheduleDetailsProposal, ScheduleDetailsCodec,
                        new ScheduleDetailsProposal(scheduleIndex,
                            action == "rename" ? ScheduleDetailsKind.Name : ScheduleDetailsKind.AlarmState,
                            action == "rename" ? value : schedule.name,
                            action == "alarm" ? flag : schedule.alarmActivated));
                    break;
                case "create":
                    // v1 add uses the native default name and alarm=false. Never chain a local mutation to an unconfirmed new index.
                    if (!string.IsNullOrEmpty(value) || flag)
                        throw new ArgumentException("Multiplayer schedule creation supports the native default name and alarm=false; rename or enable the alarm after reading the confirmed schedule.");
                    ingress = bindings.ScheduleAdd;
                    proposal = Encode(SocialContractIds.ScheduleAddProposal, ScheduleAddCodec, new ScheduleAddProposal(false, 0));
                    break;
                case "duplicate":
                    ingress = bindings.ScheduleDuplicate;
                    proposal = Encode(SocialContractIds.ScheduleAddProposal, ScheduleAddCodec, new ScheduleAddProposal(true, scheduleIndex));
                    break;
                case "delete":
                    if (ScheduleManager.Instance.schedules.Count <= 1) throw new ArgumentException("The last schedule cannot be deleted.");
                    ingress = bindings.ScheduleDelete;
                    proposal = Encode(SocialContractIds.ScheduleDeleteProposal, ScheduleDeleteCodec, new ScheduleDeleteProposal(scheduleIndex));
                    break;
                case "assign":
                    ingress = bindings.ScheduleAssignment;
                    proposal = EncodeAssignment(scheduleIndex, minion?.GetComponent<Schedulable>()
                        ?? throw new ArgumentException("The minion has no schedule component."));
                    break;
                case "rotate":
                case "shift":
                    if (index < 0 || index >= schedule.blocks.Count / 24) throw new ArgumentException("Unknown timetable row.");
                    ingress = action == "rotate" ? bindings.ScheduleRotate : bindings.ScheduleShift;
                    proposal = Encode(SocialContractIds.ScheduleRowProposal, ScheduleRowCodec,
                        new ScheduleRowProposal(scheduleIndex, action == "rotate"
                            ? (flag ? ScheduleRowAction.RotateLeft : ScheduleRowAction.RotateRight)
                            : (flag ? ScheduleRowAction.ShiftUp : ScheduleRowAction.ShiftDown), index));
                    break;
                default: throw new ArgumentException("Unsupported canonical schedule action.");
            }
            if (bridge.Enter(ingress, () => proposal) != HarmonyCallDisposition.SkipOriginal)
                throw new InvalidOperationException("The multiplayer management boundary did not suppress local mutation.");
            return true;
        }

        internal static bool DispatchConsumable(GameObject minion, string consumableId, bool permitted)
        {
            if (!RequireExternalRuntime(out SocialHarmonyIngressBindings bindings, out HarmonySyncBridge bridge)) return false;
            if (!NativeWorldProposalTargetCapture.TryCapture(minion, CommandScope.Entity, out SyncTargetId target))
                throw new InvalidOperationException("The consumable request has no exact live duplicant target.");
            NativeProposal proposal = Encode(SocialContractIds.ConsumableMinionProposal, ConsumableMinionCodec,
                new ConsumableMinionProposal(target, consumableId,
                    permitted ? ConsumablePermissionValue.Permitted : ConsumablePermissionValue.Forbidden));
            if (bridge.Enter(bindings.ConsumablePolicy, () => proposal) != HarmonyCallDisposition.SkipOriginal)
                throw new InvalidOperationException("The multiplayer management boundary did not suppress local mutation.");
            return true;
        }
    }
}
