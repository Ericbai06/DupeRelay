using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using Shared;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeFilterDockProposalIngress
    {
        private static readonly WorldProposalCodec<BuildingConfigurationProposal> Codec = new();
        private static readonly FieldInfo FilterTarget = AccessTools.Field(typeof(FilterSideScreen), "targetFilterable");
        private static readonly FieldInfo DockTarget = AccessTools.Field(typeof(SuitLockerSideScreen), "suitLocker");
        private static readonly MethodInfo FilterRefresh = AccessTools.Method(typeof(FilterSideScreen), "RefreshUI", Type.EmptyTypes);
        private static readonly FieldInfo FilterNoneRow = AccessTools.Field(typeof(FilterSideScreen), "voidRow");
        private static readonly MethodInfo SelectFilterRow = AccessTools.Method(typeof(FilterSideScreen), "SetSelectedItem", new[] { typeof(SingleItemSelectionRow) });
        private static readonly ConditionalWeakTable<Filterable, WeakReference<FilterSideScreen>> Screens = new();
        [ThreadStatic] private static GameObject _effectTarget;
        [ThreadStatic] private static string _effectId;
        [ThreadStatic] private static bool _effectEntered;

        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            Validate(catalog);
            MethodInfo prefix0 = AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(FilterClickPrefix));
            harmony.Patch(catalog.Get("world.config.filter-click"), prefix: new HarmonyMethod(prefix0));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, catalog.Get("world.config.filter-click"), prefix0);
            MethodInfo prefix1 = AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(InitialRequestPrefix));
            harmony.Patch(catalog.Get("world.config.mask-initial-request"), prefix: new HarmonyMethod(prefix1));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, catalog.Get("world.config.mask-initial-request"), prefix1);
            MethodInfo prefix2 = AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(InitialNonePrefix));
            harmony.Patch(catalog.Get("world.config.mask-initial-none"), prefix: new HarmonyMethod(prefix2));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, catalog.Get("world.config.mask-initial-none"), prefix2);
            MethodInfo prefix3 = AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(RegularRequestPrefix));
            harmony.Patch(catalog.Get("world.config.mask-regular-request"), prefix: new HarmonyMethod(prefix3));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, catalog.Get("world.config.mask-regular-request"), prefix3);
            harmony.Patch(catalog.Get("world.config.filter-set"), prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(FilterEffectPrefix))), postfix: new HarmonyMethod(AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(FilterPresentationPostfix))));
            harmony.Patch(catalog.Get("world.config.mask-request"), prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(RequestEffectPrefix))));
            harmony.Patch(catalog.Get("world.config.mask-cancel"), prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeFilterDockProposalIngress), nameof(CancelEffectPrefix))));
        }
        private static void Validate(NativeHarmonyTargetCatalog catalog)
        {
            RequireCalls(catalog.Get("world.config.filter-click"), typeof(FilterSideScreen), "SetFilterTag", 1);
            RequireCalls(catalog.Get("world.config.mask-initial-request"), typeof(SuitLocker), nameof(SuitLocker.ConfigRequestSuit), 1);
            RequireCalls(catalog.Get("world.config.mask-initial-none"), typeof(SuitLocker), nameof(SuitLocker.ConfigNoSuit), 1);
            RequireCalls(catalog.Get("world.config.mask-regular-request"), typeof(SuitLocker), nameof(SuitLocker.ConfigRequestSuit), 1);
            RequireCalls(catalog.Get("world.config.mask-regular-request"), typeof(SuitLocker), nameof(SuitLocker.ConfigNoSuit), 1);
            if (FilterTarget == null || FilterTarget.FieldType != typeof(Filterable) || DockTarget == null || DockTarget.FieldType != typeof(SuitLocker)
                || FilterRefresh == null || FilterRefresh.IsStatic || FilterRefresh.ReturnType != typeof(void))
                throw new InvalidOperationException("Native filter/dock side screen target fields changed.");
        }
        private static void RequireCalls(MethodInfo target, Type owner, string name, int count)
        {
            if (target == null || target.IsStatic || target.ReturnType != typeof(void)
                || PatchProcessor.GetOriginalInstructions(target).Count(i => i.operand is MethodInfo m && m.DeclaringType == owner && m.Name == name) != count)
                throw new InvalidOperationException("Native filter/dock UI boundary changed: " + name);
        }
        internal static bool FilterClickPrefix(FilterSideScreen __instance, SingleItemSelectionRow __0)
            => Enter("world.config.filter-click", () => CaptureFilter(__instance, __0));
        internal static bool InitialRequestPrefix(SuitLockerSideScreen __instance)
            => Enter("world.config.mask-initial-request", () => CaptureDock(__instance, true));
        internal static bool InitialNonePrefix(SuitLockerSideScreen __instance)
            => Enter("world.config.mask-initial-none", () => CaptureDock(__instance, false));
        internal static bool RegularRequestPrefix(SuitLockerSideScreen __instance)
            => Enter("world.config.mask-regular-request", () => CaptureDock(__instance, !Waiting(ReadDock(__instance))));
        private static bool Enter(string id, Func<NativeProposal> capture)
        {
            if (NativeHarmonyBootstrap.TerminalWorldBlocksSimulation()) return false;
            if (!CanonicalSessionWindow.IsOpen) return true;
            if (NativeWorldReloadWindow.IsOpen || NativeHarmonyBootstrap.IsExecutingCanonicalTick
                || !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge)) return false;
            return bridge.Enter(bindings.Require(id), capture) == HarmonyCallDisposition.RunOriginal;
        }
        private static SuitLocker ReadDock(SuitLockerSideScreen screen)
            => screen == null ? null : DockTarget.GetValue(screen) as SuitLocker;
        private static NativeProposal CaptureFilter(FilterSideScreen screen, SingleItemSelectionRow row)
        {
            Filterable filter = screen == null ? null : FilterTarget.GetValue(screen) as Filterable;
            if (filter == null || row == null || !ReferenceEquals(filter, filter.gameObject.GetComponent<Filterable>()))
                throw new InvalidOperationException("Filter UI has no exact native target/leaf.");
            NativeProposal proposal = Capture(filter.gameObject, "GasFilterTag", BuildingConfigurationKind.String, 0f, row.tag.Name);
            Screens.Remove(filter);
            Screens.Add(filter, new WeakReference<FilterSideScreen>(screen));
            return proposal;
        }
        private static NativeProposal CaptureDock(SuitLockerSideScreen screen, bool request)
        {
            SuitLocker locker = ReadDock(screen);
            if (locker == null || !ReferenceEquals(locker, locker.gameObject.GetComponent<SuitLocker>()))
                throw new InvalidOperationException("Mask dock UI has no exact native target.");
            return Capture(locker.gameObject, "MaskDockRequest", BuildingConfigurationKind.Boolean, request ? 1f : 0f, string.Empty);
        }
        private static NativeProposal Capture(GameObject value, string key, BuildingConfigurationKind kind, float number, string text)
        {
            if (value.GetComponent<EntityPreview>() != null || DebugHandler.InstantBuildMode
                || !NativeWorldProposalTargetCapture.TryCapture(value, CommandScope.Building, out SyncTargetId target))
                throw new InvalidOperationException("Filter/dock intent has no exact normal live target.");
            var proposal = new BuildingConfigurationProposal(target, Grid.PosToCell(value), NetworkingHash.ForConfigKey(key), kind, 0, number, text, string.Empty, null);
            RequireSupported(value, proposal);
            return new NativeProposal(WorldContractIds.BuildingConfigProposal, NativeProposalCausalKeys.Next(WorldContractIds.BuildingConfigProposal), Codec.Encode(proposal));
        }
        internal static bool IsConfiguration(int id)
            => id == NetworkingHash.ForConfigKey("GasFilterTag") || id == NetworkingHash.ForConfigKey("MaskDockRequest");
        internal static void RequireSupported(GameObject target, BuildingConfigurationProposal proposal)
            => RequireValue(target, proposal.Cell, proposal.ConfigurationId, proposal.Kind, proposal.SliderIndex,
                proposal.NumberValue, proposal.TextValue, proposal.SecondaryTextValue, proposal.ReferenceTarget);
        private static void RequireValue(GameObject target, int cell, int id, BuildingConfigurationKind kind,
            int index, float number, string text, string secondary, SyncTargetId reference)
        {
            if (target == null || cell != Grid.PosToCell(target) || index != 0 || secondary != string.Empty || reference != null)
                throw new InvalidOperationException("Filter/dock configuration target or fields changed.");
            if (id == NetworkingHash.ForConfigKey("GasFilterTag"))
            {
                Filterable filter = target.GetComponent<Filterable>();
                ElementFilter conduit = target.GetComponent<ElementFilter>();
                if (filter == null || conduit == null || !conduit.HasSecondaryConduitType(ConduitType.Gas)
                    || filter.filterElementState != Filterable.ElementState.Gas || kind != BuildingConfigurationKind.String || number != 0f)
                    throw new InvalidOperationException("Only the native gas element filter is supported.");
                Tag tag = new(text);
                if (tag != GameTags.Void && !ElementLoader.elements.Any(e => !e.disabled && e.IsGas && GameTagExtensions.Create(e.id) == tag))
                    throw new InvalidOperationException("Gas filter selection is not a supported native gas leaf or none.");
            }
            else if (id == NetworkingHash.ForConfigKey("MaskDockRequest"))
            {
                SuitLocker locker = target.GetComponent<SuitLocker>();
                if (locker == null || locker.smi == null || locker.OutfitTags == null || locker.OutfitTags.Length != 1
                    || locker.OutfitTags[0] != GameTags.OxygenMask || kind != BuildingConfigurationKind.Boolean
                    || number != 0f && number != 1f || text != string.Empty)
                    throw new InvalidOperationException("Only an initialized native oxygen mask dock request is supported.");
            }
            else throw new InvalidOperationException("Unknown filter/dock configuration.");
        }
        private static bool Waiting(SuitLocker target)
        {
            if (target == null || target.smi == null) throw new InvalidOperationException("Mask dock state is unavailable.");
            return target.smi.sm.isWaitingForSuit.Get(target.smi);
        }
        internal static string ExecutionTarget(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireValue(target, commit.Cell, commit.ConfigurationId, commit.Kind, commit.SliderIndex,
                commit.NumberValue, commit.TextValue, commit.SecondaryTextValue, commit.ReferenceTarget);
            if (commit.ConfigurationId == NetworkingHash.ForConfigKey("GasFilterTag"))
                return target.GetComponent<Filterable>().SelectedTag == new Tag(commit.TextValue) ? null : "world.config.filter-set";
            SuitLocker locker = target.GetComponent<SuitLocker>();
            bool request = commit.NumberValue == 1f;
            // A filled dock cannot create a delivery request; native UI disables that button.
            if (request && locker.GetStoredOutfit() != null) return null;
            if (locker.smi.sm.isConfigured.Get(locker.smi) && Waiting(locker) == request) return null;
            return request ? "world.config.mask-request" : "world.config.mask-cancel";
        }
        internal static void Apply(GameObject target, BuildingConfigurationCommit commit, string executionId)
        {
            GameObject previous = _effectTarget; string previousId = _effectId; bool previousEntered = _effectEntered;
            _effectTarget = target; _effectId = executionId; _effectEntered = false;
            try
            {
                if (executionId == "world.config.filter-set") target.GetComponent<Filterable>().SelectedTag = new Tag(commit.TextValue);
                else if (executionId == "world.config.mask-request") target.GetComponent<SuitLocker>().ConfigRequestSuit();
                else if (executionId == "world.config.mask-cancel") target.GetComponent<SuitLocker>().ConfigNoSuit();
                else throw new InvalidOperationException("Unknown filter/dock execution root.");
            }
            finally { _effectTarget = previous; _effectId = previousId; _effectEntered = previousEntered; }
        }
        internal static void FilterPresentationPostfix(Filterable __instance, bool __runOriginal)
        {
            // RefreshUI changes only the displayed selection/label, never the filter setter.
            try
            {
                if (!__runOriginal || !CanonicalSessionWindow.IsOpen || __instance == null
                    || !Screens.TryGetValue(__instance, out var reference) || !reference.TryGetTarget(out var screen)
                    || screen == null || !ReferenceEquals(FilterTarget.GetValue(screen), __instance)) return;
                FilterRefresh.Invoke(screen, null);
                // Void is a prohibited category; the native tag overload cannot select this special row.
                if (__instance.SelectedTag == GameTags.Void && FilterNoneRow?.GetValue(screen) is SingleItemSelectionRow none)
                    SelectFilterRow.Invoke(screen, new object[] { none });
            }
            catch (Exception error)
            {
                Diagnostics.ProductionLog.WarnEverySeconds("filter.presentation", 5.0,
                    () => "Filter selection display refresh deferred: " + error.Message);
            }
        }
        internal static bool FilterEffectPrefix(Filterable __instance) => EnterEffect(__instance.gameObject, "world.config.filter-set");
        internal static bool RequestEffectPrefix(SuitLocker __instance) => EnterEffect(__instance.gameObject, "world.config.mask-request");
        internal static bool CancelEffectPrefix(SuitLocker __instance) => EnterEffect(__instance.gameObject, "world.config.mask-cancel");
        private static bool EnterEffect(GameObject target, string id)
        {
            if (!ReferenceEquals(target, _effectTarget) || id != _effectId || _effectEntered) return true;
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge)
                || !bridge.IsExecutingRegistration(WorldContractIds.BuildingConfigCommit) || !bridge.HasExecutionPermitForIngress(id))
                throw new InvalidOperationException("Filter/dock canonical effect has no exact execution permit.");
            _effectEntered = true;
            return bridge.EnterStrict(bindings.Require(id), () => throw new InvalidOperationException("Filter/dock effects cannot become player proposals.")) == HarmonyCallDisposition.RunOriginal;
        }
    }
}
