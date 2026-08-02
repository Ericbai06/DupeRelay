using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using Shared.Profiling;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utils = ONI_Together.Misc.Utils;

namespace ONI_Together.UI
{
	public partial class ChatScreen
	{
		public struct PendingMessage
		{
			public ulong sequence;
			public long timestamp;
			public string message;
		}

		public static ChatScreen Instance;
		private static readonly List<PendingMessage> PendingMessages = [];
		private static readonly List<PendingMessage> ChatHistory = [];

		private readonly List<TextMeshProUGUI> messages = [];
		private readonly HashSet<ulong> renderedSequences = [];
		private RectTransform messageContainer;

		public static void Show()
		{
			using var _ = Profiler.Scope();
			if (Instance != null || GameScreenManager.Instance == null)
				return;
			var gameObject = new GameObject("ChatScreen", typeof(RectTransform));
			Instance = gameObject.AddComponent<ChatScreen>();
			gameObject.transform.SetParent(
				GameScreenManager.Instance.ssOverlayCanvas.transform, false);
			RectTransform transform = gameObject.GetComponent<RectTransform>();
			transform.anchorMin = new Vector2(0.5f, 0.5f);
			transform.anchorMax = new Vector2(0.5f, 0.5f);
			transform.pivot = new Vector2(0.5f, 0.5f);
			transform.sizeDelta = Vector2.zero;
			transform.anchoredPosition = Vector2.zero;
			Instance.SetupUI();
		}

		public static void QueueMessage(PendingMessage message)
		{
			using var _ = Profiler.Scope();
			if (string.IsNullOrEmpty(message.message))
				return;
			if (message.sequence != 0)
			{
				ApplyAuthoritativeLive(message);
				return;
			}
			if (Instance != null)
				Instance.AddMessage(message);
			else
				PendingMessages.Add(message);
		}

		internal static bool ApplyAuthoritativeLive(PendingMessage message)
		{
			if (message.sequence == 0
			    || ChatHistory.Count > 0 && message.sequence <= ChatHistory[^1].sequence)
				return false;
			ChatHistory.Add(message);
			Instance?.AddMessage(message);
			return true;
		}

		public static bool IsFocused()
			=> Instance != null && Instance.inputField != null && Instance.inputField.isFocused;

		private void Update()
		{
			bool sessionLive = MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				out RuntimeSessionStatus status) && status.IsLive;
			header.SetActive(sessionLive);
			chatbox.SetActive(sessionLive && expanded);
			resizeHandles.SetActive(sessionLive && expanded);
			if (!sessionLive)
				return;
			if (!inputField.isFocused && Input.GetKeyDown(KeyCode.Return))
				inputField.ActivateInputField();
			else if (inputField.isFocused && Input.GetKeyDown(KeyCode.Escape))
				inputField.DeactivateInputField();
			if (!inputField.isFocused && Input.GetKeyDown(KeyCode.R)
			    && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
				ResetChatWindowState();
		}

		public void ProcessMessageQueue()
		{
			foreach (PendingMessage pending in PendingMessages)
				AddMessage(pending);
			PendingMessages.Clear();
			foreach (PendingMessage message in ChatHistory)
				AddMessage(message);
		}

		public void ClearMessages()
		{
			foreach (TextMeshProUGUI message in messages)
				Destroy(message.gameObject);
			messages.Clear();
			renderedSequences.Clear();
		}

		public void AddMessage(long timestamp, string text)
			=> AddMessage(new PendingMessage { timestamp = timestamp, message = text });

		private void AddMessage(PendingMessage message)
		{
			if (message.sequence != 0 && !renderedSequences.Add(message.sequence))
				return;
			if (messageContainer == null)
			{
				ProductionLog.LogWarning("[Chatbox] messageContainer was null");
				return;
			}
			GameObject gameObject = new("Message", typeof(RectTransform), typeof(TextMeshProUGUI));
			gameObject.transform.SetParent(messageContainer, false);
			RectTransform transform = gameObject.GetComponent<RectTransform>();
			transform.anchorMin = new Vector2(0, 1);
			transform.anchorMax = new Vector2(1, 1);
			transform.pivot = new Vector2(0, 1);
			transform.offsetMin = Vector2.zero;
			transform.offsetMax = Vector2.zero;
			TextMeshProUGUI text = gameObject.GetComponent<TextMeshProUGUI>();
			text.text = message.message;
			text.font = Utils.GetDefaultTMPFont();
			text.fontSize = 18;
			text.textWrappingMode = TextWrappingModes.Normal;
			text.richText = true;
			text.alignment = TextAlignmentOptions.TopLeft;
			text.color = new Color(0.9f, 0.9f, 0.9f, 1f);
			text.margin = new Vector4(6, 2, 6, 2);
			ContentSizeFitter fitter = gameObject.AddComponent<ContentSizeFitter>();
			fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
			fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
			messages.Add(text);
			LayoutRebuilder.ForceRebuildLayoutImmediate(messageContainer);
			ScrollRect scroll = messageContainer.GetComponentInParent<ScrollRect>();
			if (scroll != null)
				scroll.verticalNormalizedPosition = 0f;
		}

		private void RenderAuthoritativeHistory()
		{
			ClearMessages();
			AddMessage(GeneratePendingMessage(STRINGS.UI.MP_CHATWINDOW.CHAT_INITIALIZED));
			foreach (PendingMessage message in ChatHistory)
				AddMessage(message);
		}

		public static PendingMessage GeneratePendingMessage(string message)
			=> new()
			{
				timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
				message = message
			};

		public static void ResetSessionState()
		{
			ChatScreen screen = Instance;
			Instance = null;
			if (screen != null)
			{
				screen.ClearMessages();
				Destroy(screen.gameObject);
			}
			PendingMessages.Clear();
			ChatHistory.Clear();
		}

		private new void OnDestroy()
		{
			SaveChatWindowState();
			if (ReferenceEquals(Instance, this))
				Instance = null;
		}

		internal static int HistoryCountForTests => ChatHistory.Count;
		internal static IReadOnlyList<PendingMessage> HistorySnapshotForTests
			=> ChatHistory.ToArray();
		internal static int PendingMessageCountForTests => PendingMessages.Count;
	}
}
