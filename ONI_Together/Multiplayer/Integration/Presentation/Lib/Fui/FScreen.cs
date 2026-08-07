using Newtonsoft.Json;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.Multiplayer.Integration.Presentation.Lib.Fui
{
	public class FScreen : KScreen
	{
		private const float ScreenSortKey = 300f;

#pragma warning disable IDE0051 // Remove unused private members
		new bool ConsumeMouseScroll = true; // do not remove!!!!
#pragma warning restore IDE0051 // Remove unused private members
		private bool isShown;
		public bool pausesGame = true;
		public bool locksCamera = true;

		public override void OnPrefabInit()
		{
			activateOnSpawn = true;
			gameObject.SetActive(true);
		}


		public virtual void ShowDialog()
		{
			if (transform.parent.GetComponent<Canvas>() == null && transform.parent.parent != null)
			{
				transform.SetParent(transform.parent.parent);
			}
			transform.SetAsLastSibling();
		}

		public virtual void OnClickCancel()
		{
			ProductionLog.Log("cancel");
			Reset();
			Deactivate();
		}

		public virtual void Reset()
		{
		}

		public virtual void OnClickApply()
		{
		}

		#region generic kscreen behaviour
		public override void OnCmpEnable()
		{
			base.OnCmpEnable();
			if (locksCamera && CameraController.Instance != null)
			{
				CameraController.Instance.DisableUserCameraControl = true;
			}
		}

		public override void OnCmpDisable()
		{
			base.OnCmpDisable();
			if (locksCamera && CameraController.Instance != null)
			{
				CameraController.Instance.DisableUserCameraControl = false;
			}
		}

		public override bool IsModal()
		{
			return true;
		}

		public override float GetSortKey()
		{
			return ScreenSortKey;
		}

		public override void OnShow(bool show)
		{
			base.OnShow(show);
			bool sessionLive = MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				out RuntimeSessionStatus status) && status.IsLive;
			if (pausesGame && !sessionLive
			    && SpeedControlScreen.Instance != null)
			{
				if (show && !isShown)
				{
					SpeedControlScreen.Instance.Pause(false);
				}
				else
				{
					if (!show && isShown)
					{
						SpeedControlScreen.Instance.Unpause(false);
					}
				}
				isShown = show;
			}
		}

		public override void OnActivate()
		{
			OnShow(true);
		}

		public override void OnDeactivate()
		{
			OnShow(false);
		}


		public override void OnKeyUp(KButtonEvent e)
		{
			if (!e.Consumed)
			{
				KScrollRect scrollRect = GetComponentInChildren<KScrollRect>();
				if (scrollRect != null)
				{
					scrollRect.OnKeyUp(e);
				}
			}
			e.Consumed = true;
		}
		#endregion

	}
}
