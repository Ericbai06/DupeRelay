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

		// Closed by default in every configuration. It used to open itself in
		// DEBUG builds, and an open IMGUI window is not free: OnGUI runs at
		// least twice a frame (Layout and Repaint) in the render phase, and
		// each pass rebuilt a GUIStyle, recomposed the status string and swept
		// the scene for a KCanvasScaler. That was 104ms of a 122ms frame --
		// the whole reason a Debug session ran at 8fps. Shift+F2 opens it.
		private bool showMenu;
#if DEBUG
		private Rect windowRect = new Rect(520, 10, 360, 280);
#else
		private Rect windowRect = new Rect(10, 10, 360, 280);
#endif
		private Vector2 scrollPosition = Vector2.zero;
		private static GUIStyle _windowStyle;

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
				// Built once: OnGUI runs at least twice per frame, and a style
				// plus a RectOffset per pass is pure garbage for the collector.
				GUIStyle windowStyle = _windowStyle ??= new GUIStyle(GUI.skin.window)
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

		private static KCanvasScaler _cachedScaler;

		/// <summary>
		/// The scaler is found once and kept. FindAnyObjectByType walks every
		/// loaded object, and this is called from OnGUI -- twice a frame or
		/// more -- so on a mature colony the sweep alone cost more than the
		/// entire frame budget. The reference is refreshed only when Unity
		/// reports it destroyed, which is what a scene change does to it.
		/// </summary>
		internal static float GetGameUiScale()
		{
			if (_cachedScaler == null)
				_cachedScaler = UnityEngine.Object.FindAnyObjectByType<KCanvasScaler>();
			return _cachedScaler != null ? _cachedScaler.GetCanvasScale() : 1f;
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
