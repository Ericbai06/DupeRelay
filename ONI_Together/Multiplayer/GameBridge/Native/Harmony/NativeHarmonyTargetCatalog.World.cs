using System;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyTargetCatalog
    {
        partial void RegisterWorldTargets()
        {
            Register("world.assignment.change", Signature<AssignableSideScreen>(
                "ChangeAssignment", typeof(void), false, typeof(IAssignableIdentity)));
            Register("world.assignment.assign-default", Signature<Assignable>(
                nameof(Assignable.Assign), typeof(void), false,
                typeof(IAssignableIdentity)));
            Register("world.assignment.assign-slot", Signature<Assignable>(
                nameof(Assignable.Assign), typeof(void), false,
                typeof(IAssignableIdentity), typeof(AssignableSlotInstance)));
            Register("world.assignment.unassign", Signature<Assignable>(
                nameof(Assignable.Unassign), typeof(void), false));
            Register("world.name.minion-set", Signature<MinionIdentity>(
                nameof(MinionIdentity.SetName), typeof(void), false, typeof(string)));
            Register("world.name.user-set", Signature<UserNameable>(
                nameof(UserNameable.SetName), typeof(void), false, typeof(string)));
            Register("world.research.click", Signature<ResearchEntry>(
                "OnResearchClicked", typeof(void), false));
            Register("world.research.set-active", Signature<Research>(
                nameof(Research.SetActiveResearch), typeof(void), false,
                typeof(Tech), typeof(bool)));
            Register("world.research.next-tech", Signature<Research>(
                "GetNextTech", typeof(void), false));
            Register("world.research.deserialize", Signature<Research>(
                "OnDeserialized", typeof(void), false));
            Register("world.red-alert.click", Signature<MeterScreen>(
                "OnRedAlertClick", typeof(void), false));
            Register("world.speed.set", Signature<SpeedControlScreen>(
                nameof(SpeedControlScreen.SetSpeed), typeof(void), false, typeof(int)));
            Register("world.speed.toggle-pause", Signature<SpeedControlScreen>(
                nameof(SpeedControlScreen.TogglePause), typeof(void), false,
                typeof(bool)));
            Register("world.speed.unpause", Signature<SpeedControlScreen>(
                nameof(SpeedControlScreen.Unpause), typeof(void), false,
                typeof(bool)));
            Register("world.speed.pause", Signature<SpeedControlScreen>(
                nameof(SpeedControlScreen.Pause), typeof(void), false,
                typeof(bool), typeof(bool)));
            // StateMachine.Instance.GoTo is unpatchable on Mono either way: the root
            // declaration is abstract (token 0x060092f1, rva 0) and the only concrete
            // override lives on StateMachine`4.GenericInstance, whose native code is
            // shared across every reference-type instantiation.
            //
            // IncubationMonitor.InitializeStates IL shows the real seams:
            //   hatching_pre.Transition(..., IsReadyToHatch, ...)
            //   hatching_pst.Enter(SpawnBaby)
            // Entering hatching_pst *is* SpawnBaby, which world.incubation.spawn-baby
            // already observes as Complete, so the old GoTo(hatching_pst) target was
            // redundant. The transition IsReadyToHatch gates is the actual Start, and
            // it is static, non-generic and concrete.
            Register("world.incubation.go-to", Signature<IncubationMonitor>(
                nameof(IncubationMonitor.IsReadyToHatch), typeof(bool), true,
                typeof(IncubationMonitor.Instance)));
            Register("world.incubation.spawn-baby", Signature<IncubationMonitor>(
                "SpawnBaby", typeof(void), true, typeof(IncubationMonitor.Instance)));
            RegisterBuildingConfigurationTargets();
        }

        private void RegisterBuildingConfigurationTargets()
        {
            Register("world.config.filter-click", Signature<FilterSideScreen>(nameof(FilterSideScreen.ItemRowClicked), typeof(void), false, typeof(SingleItemSelectionRow)));
            Register("world.config.filter-set", Signature<Filterable>("set_SelectedTag", typeof(void), false, typeof(Tag)).AsPropertySetter());
            Register("world.config.mask-initial-request", Signature<SuitLockerSideScreen>("<SetTarget>b__11_0", typeof(void), false));
            Register("world.config.mask-initial-none", Signature<SuitLockerSideScreen>("<SetTarget>b__11_1", typeof(void), false));
            Register("world.config.mask-regular-request", Signature<SuitLockerSideScreen>("<SetTarget>b__11_2", typeof(void), false));
            Register("world.config.mask-request", Signature<SuitLocker>(nameof(SuitLocker.ConfigRequestSuit), typeof(void), false));
            Register("world.config.mask-cancel", Signature<SuitLocker>(nameof(SuitLocker.ConfigNoSuit), typeof(void), false));
            Register("world.config.slider-set", Signature<SliderSet>(
                "SetValue", typeof(void), false, typeof(float)));
            Register("world.config.capacity", Signature<CapacityControlSideScreen>(
                nameof(CapacityControlSideScreen.UpdateMaxCapacity),
                typeof(void), false, typeof(float)));
            Register("world.config.threshold", Signature<ThresholdSwitchSideScreen>(
                nameof(ThresholdSwitchSideScreen.UpdateThresholdValue),
                typeof(void), false, typeof(float)));
            Register("world.config.threshold-direction", Signature<ThresholdSwitchSideScreen>(
                nameof(ThresholdSwitchSideScreen.OnConditionButtonClicked),
                typeof(void), false, typeof(bool)));
            Register("world.config.massage-activate", Signature<MassageTable>(
                "set_ActivateValue", typeof(void), false, typeof(float))
                .AsPropertySetter());
            Register("world.config.massage-deactivate", Signature<MassageTable>(
                "set_DeactivateValue", typeof(void), false, typeof(float))
                .AsPropertySetter());
            Register("world.config.battery-activate", Signature<BatterySmart>(
                "set_ActivateValue", typeof(void), false, typeof(float))
                .AsPropertySetter());
            Register("world.config.battery-deactivate", Signature<BatterySmart>(
                "set_DeactivateValue", typeof(void), false, typeof(float))
                .AsPropertySetter());
            Register("world.config.reservoir-activate", Signature<SmartReservoir>(
                "set_ActivateValue", typeof(void), false, typeof(float))
                .AsPropertySetter());
            Register("world.config.reservoir-deactivate", Signature<SmartReservoir>(
                "set_DeactivateValue", typeof(void), false, typeof(float))
                .AsPropertySetter());
            Register("world.config.timer", Signature<TimerSideScreen>(
                nameof(TimerSideScreen.ChangeSetting), typeof(void), false));
            Register("world.config.time-range", Signature<TimeRangeSideScreen>(
                nameof(TimeRangeSideScreen.ChangeSetting), typeof(void), false));
            Register("world.config.storage-sweep", Signature<Storage>(
                nameof(Storage.SetOnlyFetchMarkedItems), typeof(void), false, typeof(bool)));
            Register("world.config.queue-toggle", Signature<BuildingEnabledButton>(
                "OnMenuToggle", typeof(void), false));
            Register("world.config.receptacle-order", Signature<SingleEntityReceptacle>(
                nameof(SingleEntityReceptacle.CreateOrder), typeof(void), false,
                typeof(Tag), typeof(Tag)));
            Register("world.config.plantable-order", Signature<PlantablePlot>(
                nameof(PlantablePlot.CreateOrder), typeof(void), false, typeof(Tag), typeof(Tag)));
            Register("world.config.receptacle-cancel", Signature<SingleEntityReceptacle>(
                nameof(SingleEntityReceptacle.CancelActiveRequest), typeof(void), false));
            Register("world.config.door-unseal", Signature<Door>(
                nameof(Door.OrderUnseal), typeof(void), false));
            Register("world.config.uproot-cancel", Signature<Uprootable>("OnClickCancelUproot", typeof(void), false));
            Register("world.config.uproot", Signature<Uprootable>(
                nameof(Uprootable.MarkForUproot), typeof(void), false, typeof(bool)));
            Register("world.config.recipe-increment", Signature<ComplexFabricator>(
                nameof(ComplexFabricator.IncrementRecipeQueueCount), typeof(void), false, typeof(ComplexRecipe)));
            Register("world.config.recipe-decrement", Signature<ComplexFabricator>(
                nameof(ComplexFabricator.DecrementRecipeQueueCount), typeof(void), false, typeof(ComplexRecipe), typeof(bool)));
            Register("world.config.recipe-queue", Signature<ComplexFabricator>(
                nameof(ComplexFabricator.SetRecipeQueueCount), typeof(void), false,
                typeof(ComplexRecipe), typeof(int)));
        }
    }
}
