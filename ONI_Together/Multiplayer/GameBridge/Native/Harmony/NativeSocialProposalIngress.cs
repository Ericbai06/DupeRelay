using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Social;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeSocialProposalIngress
    {
        private static readonly SocialProposalCodec<ScheduleAddProposal>
            ScheduleAddCodec = new();
        private static readonly SocialProposalCodec<ScheduleDeleteProposal>
            ScheduleDeleteCodec = new();
        private static readonly SocialProposalCodec<ScheduleBlockProposal>
            ScheduleBlockCodec = new();
        private static readonly SocialProposalCodec<ScheduleDetailsProposal>
            ScheduleDetailsCodec = new();
        private static readonly SocialProposalCodec<ScheduleRowProposal>
            ScheduleRowCodec = new();
        private static readonly SocialProposalCodec<ScheduleAssignmentProposal>
            ScheduleAssignmentCodec = new();
        private static readonly SocialProposalCodec<ConsumableDefaultProposal>
            ConsumableDefaultCodec = new();
        private static readonly SocialProposalCodec<ConsumableMinionProposal>
            ConsumableMinionCodec = new();
        private static readonly SocialProposalCodec<MinionOutfitProposal>
            MinionOutfitCodec = new();
        private static readonly SocialProposalCodec<OutfitTemplateWriteProposal>
            OutfitTemplateWriteCodec = new();
        private static readonly SocialProposalCodec<OutfitTemplateMutationProposal>
            OutfitTemplateMutationCodec = new();
        private static long _nextCausalSequence;

        internal static bool AddSchedulePrefix(ScheduleScreen __instance)
        {
            _ = __instance;
            return Enter(
                SocialIngress(binding => binding.ScheduleAdd),
                () => Encode(
                    SocialContractIds.ScheduleAddProposal,
                    ScheduleAddCodec,
                    new ScheduleAddProposal(false, 0)));
        }

        internal static bool ChangeAssignmentPrefix(
            ScheduleMinionWidget __instance,
            Schedule __0,
            Schedulable __1)
        {
            _ = __instance;
            return Enter(
                SocialIngress(binding => binding.ScheduleAssignment),
                () => EncodeAssignment(RequireScheduleIndex(__0), __1));
        }

        internal static bool ShiftTimetablePrefix(
            Schedule __instance,
            bool up,
            int timetableToShiftIdx,
            ref bool __result)
        {
            if (!TryGetSocialRuntime(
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
                () => Encode(
                    SocialContractIds.ScheduleRowProposal,
                    ScheduleRowCodec,
                    new ScheduleRowProposal(
                        scheduleIndex,
                        up ? ScheduleRowAction.ShiftUp : ScheduleRowAction.ShiftDown,
                        timetableToShiftIdx)));
            if (disposition == HarmonyCallDisposition.SkipOriginal)
                __result = true;
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        internal static bool RotateBlocksPrefix(
            Schedule __instance,
            bool directionLeft,
            int timetableToRotateIdx)
        {
            return Enter(
                SocialIngress(binding => binding.ScheduleRotate),
                () => Encode(
                    SocialContractIds.ScheduleRowProposal,
                    ScheduleRowCodec,
                    new ScheduleRowProposal(
                        RequireScheduleIndex(__instance),
                        directionLeft
                            ? ScheduleRowAction.RotateLeft
                            : ScheduleRowAction.RotateRight,
                        timetableToRotateIdx)));
        }

        internal static bool DuplicateSchedulePrefix(ScheduleScreenEntry __instance)
            => EnterScheduleEntry(
                __instance,
                binding => binding.ScheduleDuplicate,
                () => new ScheduleAddProposal(
                    true,
                    RequireScheduleIndex(__instance.schedule)));

        internal static bool DeleteSchedulePrefix(ScheduleScreenEntry __instance)
            => EnterScheduleEntry(
                __instance,
                binding => binding.ScheduleDelete,
                () => new ScheduleDeleteProposal(
                    RequireScheduleIndex(__instance.schedule)));

        internal static bool DeleteClickedPrefix(ScheduleScreenEntry __instance)
            => EnterScheduleEntry(
                __instance,
                binding => binding.ScheduleDeleteClick,
                () => new ScheduleDeleteProposal(
                    RequireScheduleIndex(__instance.schedule)));

        internal static bool DuplicateTimetableRowPrefix(
            ScheduleScreenEntry __instance,
            int sourceTimetableIdx)
            => EnterScheduleEntry(
                __instance,
                binding => binding.ScheduleDuplicateRow,
                () => new ScheduleRowProposal(
                    RequireScheduleIndex(__instance.schedule),
                    ScheduleRowAction.Duplicate,
                    sourceTimetableIdx));

        internal static bool RemoveTimetableRowPrefix(
            ScheduleScreenEntry __instance,
            GameObject __0,
            List<GameObject> ___timetableRows)
            => EnterScheduleEntry(
                __instance,
                binding => binding.ScheduleRemoveRow,
                () => new ScheduleRowProposal(
                    RequireScheduleIndex(__instance.schedule),
                    ScheduleRowAction.Delete,
                    RequireRowIndex(___timetableRows, __0)));

        internal static bool NameChangedPrefix(
            ScheduleScreenEntry __instance,
            string __0)
        {
            return Enter(
                SocialIngress(binding => binding.ScheduleName),
                () => Encode(
                    SocialContractIds.ScheduleDetailsProposal,
                    ScheduleDetailsCodec,
                    new ScheduleDetailsProposal(
                        RequireScheduleIndex(RequireSchedule(__instance)),
                        ScheduleDetailsKind.Name,
                        __0,
                        RequireSchedule(__instance).alarmActivated)));
        }

        internal static bool AlarmClickedPrefix(ScheduleScreenEntry __instance)
        {
            return Enter(
                SocialIngress(binding => binding.ScheduleAlarm),
                () => Encode(
                    SocialContractIds.ScheduleDetailsProposal,
                    ScheduleDetailsCodec,
                    new ScheduleDetailsProposal(
                        RequireScheduleIndex(RequireSchedule(__instance)),
                        ScheduleDetailsKind.AlarmState,
                        RequireSchedule(__instance).name,
                        !RequireSchedule(__instance).alarmActivated)));
        }

        internal static bool PaintBlockPrefix(
            ScheduleScreenEntry __instance,
            ScheduleBlockButton __0,
            ref bool __result,
            List<GameObject> ___timetableRows,
            Dictionary<GameObject, List<ScheduleBlockButton>>
                ___blockButtonsByTimetableRow)
        {
            if (!TryGetSocialRuntime(
                    out SocialHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            Schedule schedule = RequireSchedule(__instance);
            int scheduleIndex = RequireScheduleIndex(schedule);
            (int blockIndex, string groupId) = ResolvePaintBlock(
                __0,
                ___timetableRows,
                ___blockButtonsByTimetableRow);
            HarmonyCallDisposition disposition = bridge.Enter(
                bindings.SchedulePaint,
                () => Encode(
                    SocialContractIds.ScheduleBlockProposal,
                    ScheduleBlockCodec,
                    new ScheduleBlockProposal(scheduleIndex, blockIndex, groupId)));
            if (disposition == HarmonyCallDisposition.SkipOriginal)
                __result = false;
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        internal static bool ResetClickedPrefix(ScheduleScreenEntry __instance)
            => EnterScheduleEntry(
                __instance,
                binding => binding.ScheduleReset,
                () => new ScheduleRowProposal(
                    RequireScheduleIndex(__instance.schedule),
                    ScheduleRowAction.ResetDefault,
                    0));

        internal static bool SetConsumableInfoPrefix(
            ConsumablesTableScreen __instance,
            GameObject __0,
            TableScreen.ResultValues __1)
        {
            if (!TryGetSocialRuntime(
                    out SocialHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            if (__instance == null)
                throw new InvalidOperationException(
                    "Native consumable ingress received no table screen.");
            TableRow row = __instance.GetWidgetRow(__0)
                ?? throw new InvalidOperationException(
                    "Native consumable ingress could not resolve its table row.");
            ConsumableInfoTableColumn column = __instance.GetWidgetColumn(__0)
                as ConsumableInfoTableColumn
                ?? throw new InvalidOperationException(
                    "Native consumable ingress could not resolve its table column.");
            string consumableId = column.consumable_info?.ConsumableId?.ToString();
            if (row.rowType == TableRow.RowType.Default)
            {
                ConsumablePermissionValue value = __1 == TableScreen.ResultValues.True
                    ? ConsumablePermissionValue.Permitted
                    : ConsumablePermissionValue.Forbidden;
                HarmonyCallDisposition disposition = bridge.Enter(
                    bindings.ConsumablePolicy,
                    () => Encode(
                        SocialContractIds.ConsumableDefaultProposal,
                        ConsumableDefaultCodec,
                        new ConsumableDefaultProposal(consumableId, value)));
                return disposition == HarmonyCallDisposition.RunOriginal;
            }
            if (row.rowType != TableRow.RowType.Minion)
                throw new InvalidOperationException(
                    "Native consumable ingress only supports default and minion rows.");
            MinionIdentity minion = row.GetIdentity() as MinionIdentity
                ?? throw new InvalidOperationException(
                    "Native consumable ingress could not resolve its minion row.");
            if (!NativeWorldProposalTargetCapture.TryCapture(
                    minion.gameObject,
                    CommandScope.Entity,
                    out SyncTargetId target))
                throw new InvalidOperationException(
                    "Native consumable ingress could not capture its minion target.");
            ConsumablePermissionValue minionValue = __1 == TableScreen.ResultValues.True
                || __1 == TableScreen.ResultValues.ConditionalGroup
                ? ConsumablePermissionValue.Permitted
                : ConsumablePermissionValue.Forbidden;
            HarmonyCallDisposition minionDisposition = bridge.Enter(
                bindings.ConsumablePolicy,
                () => Encode(
                    SocialContractIds.ConsumableMinionProposal,
                    ConsumableMinionCodec,
                    new ConsumableMinionProposal(target, consumableId, minionValue)));
            return minionDisposition == HarmonyCallDisposition.RunOriginal;
        }

        internal static bool WriteOutfitItemsPrefix(
            ClothingOutfitTarget __instance,
            ClothingOutfitUtility.OutfitType __0,
            string[] __1)
            => Enter(
                SocialIngress(binding => binding.OutfitItems),
                () => CaptureOutfitItems(__instance, __0, __1));

        internal static bool WriteOutfitNamePrefix(
            ClothingOutfitTarget __instance,
            string __0)
        {
            if (!TryGetSocialRuntime(
                    out SocialHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            if (__instance.OutfitId == __0)
                return true;
            if (!__instance.Is<ClothingOutfitTarget.UserAuthoredTemplate>())
                throw new InvalidOperationException(
                    "Native outfit name ingress requires a user-authored template.");
            HarmonyCallDisposition disposition = bridge.Enter(
                bindings.OutfitName,
                () => Encode(
                        SocialContractIds.OutfitTemplateMutationProposal,
                        OutfitTemplateMutationCodec,
                        new OutfitTemplateMutationProposal(
                            OutfitTemplateMutationKind.Rename,
                            __instance.OutfitType.ToString(),
                            __instance.OutfitId,
                            __0)));
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        internal static bool DeleteOutfitPrefix(ClothingOutfitTarget __instance)
        {
            if (!TryGetSocialRuntime(
                    out SocialHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            if (!__instance.Is<ClothingOutfitTarget.UserAuthoredTemplate>())
                throw new InvalidOperationException(
                    "Native outfit delete ingress requires a user-authored template.");
            HarmonyCallDisposition disposition = bridge.Enter(
                bindings.OutfitDelete,
                () => Encode(
                        SocialContractIds.OutfitTemplateMutationProposal,
                        OutfitTemplateMutationCodec,
                        new OutfitTemplateMutationProposal(
                            OutfitTemplateMutationKind.Delete,
                            __instance.OutfitType.ToString(),
                            __instance.OutfitId,
                            string.Empty)));
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal CaptureOutfitItems(
            ClothingOutfitTarget target,
            ClothingOutfitUtility.OutfitType outfitType,
            string[] items)
        {
            var outfit = new OutfitStateValue(outfitType.ToString(), items);
            if (target.Is<ClothingOutfitTarget.MinionInstance>(
                    out ClothingOutfitTarget.MinionInstance minion))
            {
                if (!NativeWorldProposalTargetCapture.TryCapture(
                        minion.minionInstance,
                        CommandScope.Entity,
                        out SyncTargetId minionTarget))
                    throw new InvalidOperationException(
                        "Native outfit ingress could not capture its minion target.");
                return Encode(
                    SocialContractIds.MinionOutfitProposal,
                    MinionOutfitCodec,
                    new MinionOutfitProposal(minionTarget, outfit));
            }
            if (target.Is<ClothingOutfitTarget.UserAuthoredTemplate>())
                return Encode(
                    SocialContractIds.OutfitTemplateWriteProposal,
                    OutfitTemplateWriteCodec,
                    new OutfitTemplateWriteProposal(target.OutfitId, outfit));
            throw new InvalidOperationException(
                "Native outfit ingress only supports minion and user-authored targets.");
        }

        private static NativeProposal Encode<TProposal>(
            ProposalRegistryId proposalId,
            SocialProposalCodec<TProposal> codec,
            TProposal proposal)
            where TProposal : ICommandProposal
            => new(
                proposalId,
                NextCausalKey(proposalId),
                codec.Encode(proposal));

        private static NativeProposal EncodeAssignment(
            int scheduleIndex,
            Schedulable schedulable)
        {
            if (schedulable == null)
                throw new InvalidOperationException(
                    "Native schedule assignment ingress received no schedulable target.");
            if (!NativeWorldProposalTargetCapture.TryCapture(
                    schedulable.gameObject,
                    CommandScope.Entity,
                    out SyncTargetId target))
                throw new InvalidOperationException(
                    "Native schedule assignment ingress could not capture its minion target.");
            return Encode(
                SocialContractIds.ScheduleAssignmentProposal,
                ScheduleAssignmentCodec,
                new ScheduleAssignmentProposal(target, scheduleIndex));
        }

        private static bool EnterScheduleEntry<TProposal>(
            ScheduleScreenEntry entry,
            Func<SocialHarmonyIngressBindings, HarmonyIngressBinding> select,
            Func<TProposal> proposal)
            where TProposal : ICommandProposal
        {
            if (entry == null)
                throw new InvalidOperationException(
                    "Native schedule ingress received no schedule entry.");
            if (!TryGetSocialRuntime(
                    out SocialHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            TProposal value = proposal();
            ProposalRegistryId proposalId = value switch
            {
                ScheduleAddProposal => SocialContractIds.ScheduleAddProposal,
                ScheduleDeleteProposal => SocialContractIds.ScheduleDeleteProposal,
                ScheduleRowProposal => SocialContractIds.ScheduleRowProposal,
                _ => throw new InvalidOperationException(
                    "Unknown schedule proposal type at native ingress.")
            };
            HarmonyCallDisposition disposition = bridge.Enter(
                select(bindings),
                () => EncodeScheduleProposal(proposalId, value));
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal EncodeScheduleProposal<TProposal>(
            ProposalRegistryId proposalId,
            TProposal proposal)
            where TProposal : ICommandProposal
        {
            if (proposal is ScheduleAddProposal add)
                return Encode(proposalId, ScheduleAddCodec, add);
            if (proposal is ScheduleDeleteProposal delete)
                return Encode(proposalId, ScheduleDeleteCodec, delete);
            if (proposal is ScheduleRowProposal row)
                return Encode(proposalId, ScheduleRowCodec, row);
            throw new InvalidOperationException(
                "Unknown schedule proposal type at native ingress.");
        }

        private static bool Enter(
            Func<SocialHarmonyIngressBindings, HarmonyIngressBinding> select,
            Func<NativeProposal> capture)
        {
            if (!TryGetSocialRuntime(
                    out SocialHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(select(bindings), capture)
                == HarmonyCallDisposition.RunOriginal;
        }

        private static Func<SocialHarmonyIngressBindings, HarmonyIngressBinding>
            SocialIngress(
                Func<SocialHarmonyIngressBindings, HarmonyIngressBinding> selector)
            => selector;

        private static bool TryGetSocialRuntime(
            out SocialHarmonyIngressBindings bindings,
            out HarmonySyncBridge bridge)
            => NativeHarmonyBootstrap.TryGetSocialIngressBindings(
                out bindings,
                out bridge);

        private static Schedule RequireSchedule(ScheduleScreenEntry entry)
            => entry?.schedule ?? throw new InvalidOperationException(
                "Native schedule ingress received an entry without a schedule.");

        private static int RequireScheduleIndex(Schedule schedule)
        {
            int index = ResolveScheduleIndex(schedule);
            if (index < 0)
                throw new InvalidOperationException(
                    "Native schedule ingress could not resolve its schedule index.");
            return index;
        }

        private static int ResolveScheduleIndex(Schedule schedule)
        {
            if (schedule == null || ScheduleManager.Instance?.schedules == null)
                return -1;
            return ScheduleManager.Instance.schedules.IndexOf(schedule);
        }

        private static int RequireRowIndex(
            IList<GameObject> rows,
            GameObject row)
        {
            int index = rows?.IndexOf(row) ?? -1;
            if (index < 0)
                throw new InvalidOperationException(
                    "Native schedule ingress could not resolve its timetable row.");
            return index;
        }

        private static (int BlockIndex, string GroupId) ResolvePaintBlock(
            ScheduleBlockButton button,
            IList<GameObject> rows,
            IReadOnlyDictionary<GameObject, List<ScheduleBlockButton>> buttons)
        {
            if (button == null || rows == null || buttons == null)
                throw new InvalidOperationException(
                    "Native schedule paint ingress has incomplete row state.");
            foreach (KeyValuePair<GameObject, List<ScheduleBlockButton>> pair in buttons)
            {
                int rowIndex = rows.IndexOf(pair.Key);
                int buttonIndex = pair.Value?.IndexOf(button) ?? -1;
                if (rowIndex < 0 || buttonIndex < 0)
                    continue;
                string groupId = ScheduleScreen.Instance?.SelectedPaint;
                if (string.IsNullOrWhiteSpace(groupId))
                    throw new InvalidOperationException(
                        "Native schedule paint ingress has no selected group.");
                ScheduleGroup group = Db.Get().ScheduleGroups.Get(groupId);
                if (group == null)
                    throw new InvalidOperationException(
                        "Native schedule paint ingress has an unknown group.");
                return (checked(rowIndex * 24 + buttonIndex), group.Id);
            }
            throw new InvalidOperationException(
                "Native schedule paint ingress could not resolve its block button.");
        }

        private static string NextCausalKey(ProposalRegistryId proposalId)
        {
            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException(
                    "Native social proposal sequence overflowed.");
            return proposalId.Value + ":"
                + sequence.ToString(CultureInfo.InvariantCulture);
        }
    }
}
