using Newtonsoft.Json;
using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.Multiplayer.Integration.Presentation.Lib.Tmp
{
    internal sealed class TmpConverter
    {
        private const string RegularFontName = "NotoSans-Regular";
        private const string GrayStrokeFontName = "GRAYSTROKE REGULAR SDF";
        private const string SettingsDialogDataObjectName = "SettingsDialogData";
        private const string InputTextNodeName = "Text";
        private const string InputPlaceholderNodeName = "Placeholder";
        private const int MinimumColorChannelCount = 3;
        private const int RedChannelIndex = 0;
        private const int GreenChannelIndex = 1;
        private const int BlueChannelIndex = 2;

        private static TMP_FontAsset _regularFont;
        private static TMP_FontAsset _grayStrokeFont;

        internal TmpConverter()
        {
            InitializeFonts();
        }

        internal void ReplaceAllText(
            GameObject parent,
            string prefabAssetPath,
            bool realign = true)
        {
            Component[] textComponents = CollectTextComponents(parent, prefabAssetPath);

            foreach (Component component in textComponents)
                ConvertText(component, prefabAssetPath, realign);

            RehookInputFields(parent, prefabAssetPath);
        }

        private static void ConvertText(
            Component component,
            string prefabAssetPath,
            bool realign)
        {
            Text text = RequireTextComponent(component, prefabAssetPath);
            if (text.gameObject.name == SettingsDialogDataObjectName)
                return;

            string objectName = text.gameObject.name;
            string conversionStage = "read settings";
            try
            {
                TMPSettings settings = ExtractSettings(text.text);
                if (settings == null)
                    return;

                conversionStage = "validate settings";
                ValidateSettings(settings, text, prefabAssetPath);
                GameObject owner = text.gameObject;
                if (owner == null)
                    throw NoOwnerError(prefabAssetPath);
                conversionStage = "remove legacy Text";
                UnityEngine.Object.DestroyImmediate(text);

                conversionStage = "create LocText";
                LocText locText = owner.AddComponent<LocText>();
                conversionStage = "configure LocText";
                ConfigureLocText(locText, settings);

                if (!realign)
                    return;
                conversionStage = "create TMPImportFix";
                TMPImportFix importFix = locText.gameObject
                    .AddComponent<TMPImportFix>();
                conversionStage = "configure TMPImportFix";
                ConfigureImportFix(importFix, settings);
            }
            catch (Exception error)
            {
                throw ConversionError(
                    prefabAssetPath, objectName, conversionStage, error);
            }
        }

        private static void RehookInputFields(
            GameObject parent,
            string prefabAssetPath)
        {
            TMP_InputField[] inputFields = parent
                .GetComponentsInChildren<TMP_InputField>(true);
            foreach (TMP_InputField inputField in inputFields)
            {
                if (inputField == null)
                    throw InputFieldError(
                        prefabAssetPath, "<null>", "component is missing");
                if (inputField.textViewport == null)
                    throw InputFieldError(
                        prefabAssetPath, inputField.name, "textViewport is missing");

                inputField.textComponent = RequireInputText(
                    inputField, InputTextNodeName, prefabAssetPath);
                inputField.placeholder = RequireInputText(
                    inputField, InputPlaceholderNodeName, prefabAssetPath);
            }
        }

        private static LocText RequireInputText(
            TMP_InputField inputField,
            string nodeName,
            string prefabAssetPath)
        {
            Transform node = inputField.textViewport.transform.Find(nodeName);
            if (node == null)
                throw InputFieldError(
                    prefabAssetPath,
                    inputField.name,
                    "textViewport/" + nodeName + " is missing");
            LocText text = node.GetComponent<LocText>();
            if (text == null)
                throw InputFieldError(
                    prefabAssetPath,
                    inputField.name,
                    "textViewport/" + nodeName + " has no converted LocText");
            return text;
        }

        private static InvalidDataException InputFieldError(
            string prefabAssetPath,
            string inputName,
            string detail)
            => new InvalidDataException(
                "Invalid TMP input in " + prefabAssetPath
                + " for object '" + inputName + "': " + detail);

        private static Component[] CollectTextComponents(
            GameObject parent,
            string prefabAssetPath)
        {
            Component[] textComponents;
            try
            {
                if (parent == null)
                    throw new InvalidDataException(
                        "Presentation prefab reference is null");
                textComponents = parent.GetComponentsInChildren(
                    typeof(Text), true);
            }
            catch (Exception error)
            {
                throw new InvalidDataException(
                    "Could not collect legacy Text components from "
                    + prefabAssetPath
                    + ": "
                    + error.GetBaseException().Message,
                    error);
            }
            if (textComponents == null)
                throw new InvalidDataException(
                    "Unity returned no legacy Text component array for "
                    + prefabAssetPath);
            return textComponents;
        }

        private static Text RequireTextComponent(
            Component component,
            string prefabAssetPath)
        {
            if (component == null)
                throw new InvalidDataException(
                    "Unity returned a null legacy Text component for "
                    + prefabAssetPath);
            Text text = component as Text;
            if (text == null)
                throw new InvalidDataException(
                    "Unity returned a non-Text component for "
                    + prefabAssetPath);
            return text;
        }

        private static InvalidDataException NoOwnerError(string prefabAssetPath)
            => new InvalidDataException(
                "Legacy Text component has no GameObject owner for "
                + prefabAssetPath);

        private static InvalidDataException ConversionError(
            string prefabAssetPath,
            string objectName,
            string conversionStage,
            Exception error)
            => new InvalidDataException(
                "TMP conversion failed in "
                + prefabAssetPath
                + " for object '"
                + objectName
                + "' at "
                + conversionStage
                + ": "
                + error.GetBaseException().Message,
                error);

        private static void ConfigureLocText(LocText locText, TMPSettings settings)
        {
            locText.font = settings.Font.Contains("GRAYSTROKE")
                ? _grayStrokeFont
                : _regularFont;
            locText.fontStyle = settings.FontStyle;
            locText.fontSize = settings.FontSize;
            locText.maxVisibleLines = settings.MaxVisibleLines;
            locText.textWrappingMode = settings.EnableWordWrapping
                ? TextWrappingModes.Normal
                : TextWrappingModes.NoWrap;
            locText.text = string.Empty;
            locText.overflowMode = settings.Overflow;
            locText.color = new Color(
                settings.Color[RedChannelIndex],
                settings.Color[GreenChannelIndex],
                settings.Color[BlueChannelIndex]);
            locText.fontSizeMin = settings.VariableFontSizeMinimum;
            locText.fontSizeMax = settings.VariableFontSizeMaximum;
            locText.key = settings.Content.Replace(" ", string.Empty);
        }

        private static void ConfigureImportFix(
            TMPImportFix importFix,
            TMPSettings settings)
        {
            importFix.alignment = settings.Alignment;
            importFix.textOverflow = settings.Overflow;
            importFix.fontSizeMin = settings.VariableFontSizeMinimum;
            importFix.fontSizeMax = settings.VariableFontSizeMaximum;
            importFix.autoResize = settings.VariableFontSize;
        }

        private static void InitializeFonts()
        {
            TMP_FontAsset[] availableFonts = Resources
                .FindObjectsOfTypeAll<TMP_FontAsset>();
            _regularFont = FindFont(availableFonts, RegularFontName);
            _grayStrokeFont = FindFont(availableFonts, GrayStrokeFontName);
            if (_regularFont == null)
                throw new InvalidDataException(
                    "Required TMP font is not loaded: " + RegularFontName);
            if (_grayStrokeFont == null)
                throw new InvalidDataException(
                    "Required TMP font is not loaded: " + GrayStrokeFontName);
        }

        private static TMP_FontAsset FindFont(
            TMP_FontAsset[] availableFonts,
            string requiredFontName)
        {
            foreach (TMP_FontAsset font in availableFonts)
            {
                if (font != null && string.Equals(
                        font.name,
                        requiredFontName,
                        StringComparison.Ordinal))
                    return font;
            }
            return null;
        }

        private static TMPSettings ExtractSettings(string serializedText)
        {
            if (!IsJsonObject(serializedText))
                return null;

            try
            {
                TMPSettings settings = JsonConvert.DeserializeObject<TMPSettings>(
                    serializedText);
                return settings;
            }
            catch (JsonReaderException error)
            {
                Debug.LogWarning("Invalid TMP settings JSON: " + error.Message);
                return null;
            }
        }

        private static bool IsJsonObject(string value)
            => !string.IsNullOrWhiteSpace(value)
               && value.StartsWith("{", StringComparison.Ordinal)
               && value.EndsWith("}", StringComparison.Ordinal);

        private static void ValidateSettings(
            TMPSettings settings,
            Text text,
            string prefabAssetPath)
        {
            if (settings == null)
                throw InvalidSettings(text, prefabAssetPath, "JSON produced no settings object");
            if (string.IsNullOrWhiteSpace(settings.Font))
                throw InvalidSettings(text, prefabAssetPath, "Font is missing");
            if (settings.Color == null
                || settings.Color.Length < MinimumColorChannelCount)
            {
                throw InvalidSettings(
                    text,
                    prefabAssetPath,
                    "Color must contain at least red, green, and blue channels");
            }
            if (settings.Content == null)
                throw InvalidSettings(text, prefabAssetPath, "Content is missing");
        }

        private static InvalidDataException InvalidSettings(
            Text text,
            string prefabAssetPath,
            string detail)
            => new InvalidDataException(
                "Invalid TMP settings in "
                + prefabAssetPath
                + " for object '"
                + text.gameObject.name
                + "': "
                + detail);
    }
}
