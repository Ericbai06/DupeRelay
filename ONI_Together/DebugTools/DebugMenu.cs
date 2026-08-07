using System.Collections;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.DebugTools
{
#if DEBUG
	internal readonly struct DebugCommandOutcome
	{
		internal string Command { get; }
		internal bool Success { get; }
		internal string Reason { get; }

		private DebugCommandOutcome(string command, bool success, string reason)
		{
			Command = command;
			Success = success;
			Reason = reason;
		}

		internal static DebugCommandOutcome Ok(string command, string reason)
			=> new DebugCommandOutcome(command, true, reason);

		internal static DebugCommandOutcome Fail(string command, string reason)
			=> new DebugCommandOutcome(command, false, reason);

		internal string ToLogLine()
		{
			string prefix = $"[DebugCommand][{(Success ? "OK" : "FAIL")}] command={Command}";
			return prefix + "reason=" + Reason.Replace('\r', ' ').Replace('\n', ' ');
		}
	}
#endif

	public partial class DebugMenu : MonoBehaviour
	{
		private static DebugMenu _instance;

#if DEBUG
		private bool showMenu = true;
		private Rect windowRect = new Rect(520, 10, 360, 280);
#else
		private bool showMenu;
		private Rect windowRect = new Rect(10, 10, 360, 280);
#endif
		private Vector2 scrollPosition = Vector2.zero;

		internal static bool TryStartPersistentCoroutine(IEnumerator routine)
		{
			if (routine == null || _instance == null)
				return false;
			_instance.StartCoroutine(routine);
			return true;
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		public static void Init()
		{
			using var _ = Profiler.Scope();
			Debug.Log("[U8-probe] DebugMenu.Init entered.");
			if (_instance != null)
				return;

			GameObject gameObject = new GameObject("ONI_Together_DebugMenu");
			DontDestroyOnLoad(gameObject);
			_instance = gameObject.AddComponent<DebugMenu>();
			Debug.Log("[U8-probe] DebugMenu.Init created component.");
		}

		private void Awake()
		{
			using var _ = Profiler.Scope();
			Debug.Log("[U8-probe] DebugMenu.Awake entered.");
			gameObject.AddComponent<HierarchyViewer>();
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			bool shiftDown = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
			if (Input.GetKeyDown(KeyCode.F2) && shiftDown)
				showMenu = !showMenu;
#if DEBUG
			PollAgentControl();
#endif
		}

		private void OnGUI()
		{
			using var _ = Profiler.Scope();
			if (!showMenu)
				return;

			Matrix4x4 previousMatrix = GUI.matrix;
			try
			{
				GUI.matrix = ComposeUiScaleMatrix(previousMatrix, GetGameUiScale());
				GUIStyle windowStyle = new GUIStyle(GUI.skin.window)
				{
					padding = new RectOffset(10, 10, 20, 20),
				};
				windowRect = GUI.ModalWindow(
					888, windowRect, DrawMenuContents, "DEBUG MENU", windowStyle);
			}
			finally
			{
				GUI.matrix = previousMatrix;
			}
		}

		internal static float GetGameUiScale()
		{
			var scaler = UnityEngine.Object.FindAnyObjectByType<KCanvasScaler>();
			return scaler != null ? scaler.GetCanvasScale() : 1f;
		}

		internal static Matrix4x4 ComposeUiScaleMatrix(
			Matrix4x4 currentMatrix, float uiScale)
			=> currentMatrix * Matrix4x4.Scale(new Vector3(uiScale, uiScale, 1f));

		private void DrawMenuContents(int windowId)
		{
			using var _ = Profiler.Scope();
			scrollPosition = GUILayout.BeginScrollView(
				scrollPosition,
				false,
				true,
				GUILayout.Width(windowRect.width - 20),
				GUILayout.Height(windowRect.height - 40));
#if DEBUG
			DebugCommandOutcome status = GetIntegrationStatus();
			GUILayout.Label("Runtime", GUI.skin.box);
			GUILayout.Label(status.ToLogLine());
			GUILayout.Label(
				"AgentBridge exposes typed query/action ingress; "
				+ "CLI session host/join/terminate and process controls are available.");
#else
			GUILayout.Label("Debug controls are disabled in this build.");
#endif
			GUILayout.EndScrollView();
			GUI.DragWindow();
		}
	}
}
