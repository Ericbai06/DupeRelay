using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class BuildingOperations
    {
        private static ISliderControl Sliders(GameObject target, out int count)
        {
            IDualSliderControl dual = target.GetComponent<IDualSliderControl>();
            if (dual != null) { count = 2; return dual; }
            count = 0;
            ISingleSliderControl single = Native<ISingleSliderControl>(target);
            KPrefabID prefab = target.GetComponent<KPrefabID>();
            if (single == null || prefab == null || prefab.HasTag(GameTags.DeadReactor)) return null;
            // SingleSliderSideScreen hides these generator implementation controls in normal gameplay.
            string id = prefab.PrefabTag.Name;
            if (id == "HydrogenGenerator" || id == "MethaneGenerator" || id == "PetroleumGenerator" || id == "DevGenerator") return null;
            if (single.GetSliderMin(0) == single.GetSliderMax(0)) return null;
            count = 1;
            return single;
        }

        private static void AddBasicControls(GameObject target, JArray controls)
        {
            ISliderControl sliders = Sliders(target, out int count);
            for (int i = 0; i < count; i++)
                controls.Add(new JObject { ["setting"] = "slider", ["index"] = i, ["titleKey"] = sliders.SliderTitleKey, ["units"] = sliders.SliderUnits,
                    ["min"] = sliders.GetSliderMin(i), ["max"] = sliders.GetSliderMax(i), ["value"] = sliders.GetSliderValue(i), ["decimalPlaces"] = sliders.SliderDecimalPlaces(i) });
            IUserControlledCapacity capacity = Native<IUserControlledCapacity>(target);
            if (capacity != null && capacity.ControlEnabled())
                controls.Add(new JObject { ["setting"] = "capacity", ["units"] = capacity.CapacityUnits.ToString(), ["min"] = capacity.MinCapacity,
                    ["max"] = capacity.MaxCapacity, ["value"] = capacity.UserMaxCapacity, ["amountStored"] = capacity.AmountStored, ["wholeValues"] = capacity.WholeValues });
            IThresholdSwitch threshold = target.GetComponent<IThresholdSwitch>();
            if (threshold != null)
            {
                controls.Add(new JObject { ["setting"] = "threshold", ["units"] = "native internal units", ["displayValue"] = threshold.Format(threshold.Threshold, true),
                    ["min"] = threshold.RangeMin, ["max"] = threshold.RangeMax, ["value"] = threshold.Threshold, ["currentValue"] = threshold.CurrentValue });
                controls.Add(new JObject { ["setting"] = "thresholdDirection", ["value"] = threshold.ActivateAboveThreshold, ["meaning"] = "true activates above threshold; false below" });
            }
            IActivationRangeTarget range = target.GetComponent<IActivationRangeTarget>();
            if (range != null)
            {
                controls.Add(new JObject { ["setting"] = "activationUpper", ["label"] = range.ActivateSliderLabelText, ["min"] = Math.Max(range.MinValue, range.DeactivateValue),
                    ["max"] = range.MaxValue, ["value"] = range.ActivateValue, ["wholeValues"] = range.UseWholeNumbers });
                controls.Add(new JObject { ["setting"] = "activationLower", ["label"] = range.DeactivateSliderLabelText, ["min"] = range.MinValue,
                    ["max"] = Math.Min(range.MaxValue, range.ActivateValue), ["value"] = range.DeactivateValue, ["wholeValues"] = range.UseWholeNumbers });
            }
            BuildingEnabledButton enabled = target.GetComponent<BuildingEnabledButton>();
            if (enabled != null) controls.Add(EnabledState(enabled));
        }

        private static JObject SetSlider(GameObject target, JObject args)
        {
            ISliderControl control = Sliders(target, out int count);
            if (control == null) throw Unsupported("slider");
            int index = args["index"] == null ? 0 : (int)Number(args, "index", 0, count - 1, true);
            float requested = Number(args, "value", control.GetSliderMin(index), control.GetSliderMax(index));
            int decimals = control.SliderDecimalPlaces(index);
            float value = decimals >= 0 ? (float)Math.Round(requested, Math.Min(decimals, 7), MidpointRounding.ToEven) : requested;
            control.SetSliderValue(Mathf.Clamp(value, control.GetSliderMin(index), control.GetSliderMax(index)), index);
            JObject result = ValueResult(requested, control.GetSliderValue(index), Mathf.Approximately(value, control.GetSliderValue(index)));
            result["index"] = index;
            result["normalizedValue"] = value;
            return result;
        }

        private static JObject SetCapacity(GameObject target, JObject args)
        {
            IUserControlledCapacity control = Native<IUserControlledCapacity>(target);
            if (control == null || !control.ControlEnabled()) throw Unsupported("capacity");
            float value = Number(args, "value", control.MinCapacity, control.MaxCapacity, control.WholeValues);
            control.UserMaxCapacity = value;
            return ValueResult(value, control.UserMaxCapacity, Mathf.Approximately(value, control.UserMaxCapacity));
        }

        private static JObject SetThreshold(GameObject target, JObject args, bool direction)
        {
            IThresholdSwitch control = target.GetComponent<IThresholdSwitch>();
            if (control == null) throw Unsupported("threshold");
            if (direction)
            {
                bool above = Boolean(args, "value");
                control.ActivateAboveThreshold = above;
                return ValueResult(above, control.ActivateAboveThreshold, above == control.ActivateAboveThreshold);
            }
            float value = Number(args, "value", control.RangeMin, control.RangeMax);
            control.Threshold = value;
            JObject result = ValueResult(value, control.Threshold, Mathf.Approximately(value, control.Threshold));
            result["displayValue"] = control.Format(control.Threshold, true);
            return result;
        }

        private static JObject SetActivationRange(GameObject target, JObject args, bool upper)
        {
            IActivationRangeTarget range = target.GetComponent<IActivationRangeTarget>();
            if (range == null) throw Unsupported("activation range");
            // ActiveRangeSideScreen always keeps ActivateValue >= DeactivateValue. Names are
            // intentionally positional: BatterySmart reverses the interface's activation labels.
            float min = upper ? Math.Max(range.MinValue, range.DeactivateValue) : range.MinValue;
            float max = upper ? range.MaxValue : Math.Min(range.MaxValue, range.ActivateValue);
            float value = Number(args, "value", min, max, range.UseWholeNumbers);
            if (upper) range.ActivateValue = value; else range.DeactivateValue = value;
            float actual = upper ? range.ActivateValue : range.DeactivateValue;
            JObject result = ValueResult(value, actual, Mathf.Approximately(value, actual));
            result["upper"] = range.ActivateValue;
            result["lower"] = range.DeactivateValue;
            result["label"] = upper ? range.ActivateSliderLabelText : range.DeactivateSliderLabelText;
            return result;
        }


    }
}
