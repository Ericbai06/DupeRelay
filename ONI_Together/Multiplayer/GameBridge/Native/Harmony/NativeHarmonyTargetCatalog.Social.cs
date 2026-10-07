using System;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyTargetCatalog
    {
        partial void RegisterSocialTargets()
        {
            Register("social.policy.skill-mastery", Signature<MinionResume>(
                nameof(MinionResume.MasterSkill), typeof(void), false, typeof(string)));
            Register("social.policy.duplicant-priority", Signature<ChoreConsumer>(
                nameof(ChoreConsumer.SetPersonalPriority), typeof(void), false,
                typeof(ChoreGroup), typeof(int)));
            Register("social.policy.spawn-default-priorities", Signature<Immigration>(
                nameof(Immigration.ApplyDefaultPersonalPriorities), typeof(void), false,
                typeof(GameObject)));
            Register("social.schedule.add", Signature<ScheduleScreen>(
                "OnAddScheduleClick", typeof(void), false));
            Register("social.schedule.assignment", Signature<ScheduleMinionWidget>(
                "ChangeAssignment", typeof(void), false,
                typeof(Schedule), typeof(Schedulable)));
            Register("social.schedule.shift", Signature<Schedule>(
                nameof(Schedule.ShiftTimetable), typeof(bool), false,
                typeof(bool), typeof(int)));
            Register("social.schedule.rotate", Signature<Schedule>(
                nameof(Schedule.RotateBlocks), typeof(void), false,
                typeof(bool), typeof(int)));
            Register("social.schedule.duplicate", Signature<ScheduleScreenEntry>(
                "DuplicateSchedule", typeof(void), false));
            Register("social.schedule.delete", Signature<ScheduleScreenEntry>(
                "DeleteSchedule", typeof(void), false));
            Register("social.schedule.delete-click", Signature<ScheduleScreenEntry>(
                "OnDeleteClicked", typeof(void), false));
            Register("social.schedule.duplicate-row", Signature<ScheduleScreenEntry>(
                "DuplicateTimetableRow", typeof(void), false, typeof(int)));
            Register("social.schedule.remove-row", Signature<ScheduleScreenEntry>(
                "RemoveTimetableRow", typeof(void), false, typeof(GameObject)));
            Register("social.schedule.name", Signature<ScheduleScreenEntry>(
                "OnNameChanged", typeof(void), false, typeof(string)));
            Register("social.schedule.alarm", Signature<ScheduleScreenEntry>(
                "OnAlarmClicked", typeof(void), false));
            Register("social.schedule.paint", Signature<ScheduleScreenEntry>(
                "PaintBlock", typeof(bool), false,
                typeof(ScheduleBlockButton)));
            Register("social.schedule.reset", Signature<ScheduleScreenEntry>(
                "OnResetClicked", typeof(void), false));
            Register("social.policy.consumable", Signature<ConsumablesTableScreen>(
                "set_value_consumable_info", typeof(void), false,
                typeof(GameObject), typeof(TableScreen.ResultValues)));
            Register("social.policy.outfit-items", Signature<ClothingOutfitTarget>(
                nameof(ClothingOutfitTarget.WriteItems), typeof(void), false,
                typeof(ClothingOutfitUtility.OutfitType), typeof(string[])));
            Register("social.policy.outfit-name", Signature<ClothingOutfitTarget>(
                nameof(ClothingOutfitTarget.WriteName), typeof(void), false,
                typeof(string)));
            Register("social.policy.outfit-delete", Signature<ClothingOutfitTarget>(
                nameof(ClothingOutfitTarget.Delete), typeof(void), false));
        }
    }
}
