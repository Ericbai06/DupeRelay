using System;
using ONI_Together.Diagnostics;
using TMPro;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation.Lib.Fui
{
    public class FInputField : KScreen, IInputHandler
    {
        private const string TextNodeName = "Text";
        private const string PlaceholderNodeName = "Placeholder";

        public TMP_InputField inputField;
        public TMP_InputField.ContentType contentType =
            TMP_InputField.ContentType.Alphanumeric;
        public bool interactable = true;
        public event System.Action OnStartEdit;
        public event System.Action OnEndEdit;
        public event System.Action<string> OnValueChanged;

        new private bool isEditing;
        private bool suppressValueChanged;

        public string Value => inputField?.text ?? string.Empty;

        public override void OnPrefabInit()
        {
            base.OnPrefabInit();
            InitializeInputField();
        }

        public override void OnSpawn()
        {
            base.OnSpawn();
            InitializeInputField();
            RegisterListeners();
            ApplyConfiguration();
            Activate();
        }

        public override void OnShow(bool show)
        {
            base.OnShow(show);
            InitializeInputField();
            if (show && interactable)
            {
                Activate();
                inputField.ActivateInputField();
                return;
            }
            StopEditing(false);
            Deactivate();
        }

        public void Configure(
            TMP_InputField.ContentType inputContentType,
            object defaultValue,
            bool allowInput = true)
        {
            contentType = inputContentType;
            interactable = allowInput;
            InitializeInputField();
            ApplyConfiguration();
            SetDisplayValue(defaultValue);
        }

        public void SetInteractable(bool allowInput)
        {
            interactable = allowInput;
            InitializeInputField();
            inputField.interactable = allowInput;
            if (!allowInput)
                StopEditing(false);
        }

        public override void OnKeyDown(KButtonEvent e)
        {
            if (!isEditing)
            {
                base.OnKeyDown(e);
                return;
            }

            if (e.TryConsume(Action.Escape))
            {
                StopEditing(true);
                e.Consumed = true;
                return;
            }
            if (e.TryConsume(Action.DialogSubmit))
            {
                e.Consumed = true;
                inputField.OnSubmit(null);
                return;
            }
            e.Consumed = true;
        }

        public void SetDisplayValue(object inputValue, bool triggerEdit = false)
        {
            InitializeInputField();
            suppressValueChanged = true;
            inputField.text = inputValue?.ToString() ?? string.Empty;
            suppressValueChanged = false;
            RefreshVisualState();
            if (triggerEdit)
                OnEndEdit?.Invoke();
        }

        private void InitializeInputField()
        {
            if (inputField == null)
                inputField = gameObject.GetComponent<TMP_InputField>();
            if (inputField == null)
                FailConfiguration("TMP_InputField component is missing.");
            if (inputField.textViewport == null)
                FailConfiguration("TMP_InputField textViewport is missing.");

            inputField.textComponent = RequireLocText(TextNodeName);
            inputField.placeholder = RequireLocText(PlaceholderNodeName);
        }

        private LocText RequireLocText(string nodeName)
        {
            Transform node = inputField.textViewport.transform.Find(nodeName);
            if (node == null)
                FailConfiguration("textViewport/" + nodeName + " is missing.");
            LocText text = node.GetComponent<LocText>();
            if (text == null)
                FailConfiguration("textViewport/" + nodeName
                    + " has no converted LocText component.");
            return text;
        }

        private void RegisterListeners()
        {
            inputField.onFocus -= OnEditStart;
            inputField.onFocus += OnEditStart;
            inputField.onEndEdit.RemoveListener(OnEditEnd);
            inputField.onEndEdit.AddListener(OnEditEnd);
            inputField.onValueChanged.RemoveListener(OnChangeValue);
            inputField.onValueChanged.AddListener(OnChangeValue);
        }

        private void ApplyConfiguration()
        {
            inputField.contentType = contentType;
            inputField.interactable = interactable;
            RefreshVisualState();
        }

        private void OnEditStart()
        {
            if (!interactable)
                return;
            if (!isEditing)
            {
                isEditing = true;
                KScreenManager.Instance.RefreshStack();
                OnStartEdit?.Invoke();
            }
            inputField.Select();
            inputField.ActivateInputField();
        }

        private void OnChangeValue(string inputValue)
        {
            RefreshVisualState();
            if (!suppressValueChanged)
                OnValueChanged?.Invoke(inputValue);
        }

        private void OnEditEnd(string inputValue)
            => StopEditing(true);

        private void StopEditing(bool notify)
        {
            bool wasEditing = isEditing;
            isEditing = false;
            inputField?.DeactivateInputField();
            RefreshVisualState();
            if (notify && wasEditing)
                OnEndEdit?.Invoke();
        }

        private void RefreshVisualState()
        {
            if (inputField == null)
                return;
            inputField.ForceLabelUpdate();
            if (inputField.placeholder != null)
                inputField.placeholder.gameObject.SetActive(
                    string.IsNullOrEmpty(inputField.text));
        }

        private void FailConfiguration(string detail)
        {
            string message = "Multiplayer TMP input '" + gameObject.name
                + "' is invalid: " + detail;
            ProductionLog.LogError(message);
            throw new InvalidOperationException(message);
        }
    }
}
