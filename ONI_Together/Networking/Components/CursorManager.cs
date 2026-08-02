using ONI_Together.Diagnostics;
using ONI_Together.Networking.States;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
	public class CursorManager : MonoBehaviour
	{
		public static CursorManager Instance { get; private set; }
		public Color color;
		public CursorState cursorState = CursorState.NONE;

		private void Awake()
		{
			using var _ = Profiler.Scope();
			if (Instance != null)
			{
				Destroy(this);
				return;
			}

			Instance = this;
			DontDestroyOnLoad(gameObject);
		}

		private void Start()
		{
			using var _ = Profiler.Scope();
			AssignColor();
		}

		public void ResetColor()
		{
			using var _ = Profiler.Scope();
			color = Color.white;
		}

		public void AssignColor()
		{
			using var _ = Profiler.Scope();
			if (Configuration.GetClientProperty<bool>("UseRandomPlayerColor"))
			{
				color = UnityEngine.Random.ColorHSV(0f, 1f, 0.6f, 1f, 0.8f, 1f);
				ProductionLog.Log(
					"[CursorManager] Setting cursor color to random color " + color);
				return;
			}

			Color32 configuredColor = Configuration.Instance.CursorColor;
			color = configuredColor;
			ProductionLog.Log(
				"[CursorManager] Setting cursor color from config to "
				+ configuredColor + " | " + color);
		}
	}
}
