using HarmonyLib;
using ONI_Together;
using ONI_Together.Misc;
using ONI_Together.Networking;
using Steamworks;
using System;
using Shared.Profiling;
using UnityEngine;
using UnityEngine.UI;

[HarmonyPatch(typeof(MainMenu), "OnPrefabInit")]
internal static class MainMenuPatch
{
	private static GameObject staticBgGO;

	public static void Postfix(MainMenu __instance)
	{
		using var _ = Profiler.Scope();

		//UpdatePromos();
		//UpdateDLC();
		//UpdateBuildNumber();
		AddSocials(__instance);

		UpdateLogo();
	}

	private static void UpdateLogo()
	{
		using var _ = Profiler.Scope();

		// Attempt to find and replace the logo
		GameObject logoObj = GameObject.Find("Logo");
		if (logoObj != null)
		{
			var image = logoObj.GetComponent<UnityEngine.UI.Image>();
			if (image != null)
			{
				Texture2D tex = ResourceLoader.LoadEmbeddedTexture("ONI_Together.oni_together_logo.png");
				if (tex != null)
				{
					Sprite newSprite = Sprite.Create(
							tex,
							new Rect(0, 0, tex.width, tex.height),
							new Vector2(0.5f, 0.5f)
					);
					image.sprite = newSprite;
				}
			}
		}

	}

    // Rework this to add a vertical layout group on the bottom left side of the screen
    private static void AddSocials(MainMenu menu)
    {
        using var _ = Profiler.Scope();

        GameObject socialsContainer = new GameObject("ONI_Together_SocialsContainer", typeof(RectTransform));
        socialsContainer.transform.SetParent(menu.transform, false);

        RectTransform socialsRect = socialsContainer.GetComponent<RectTransform>();
        socialsRect.anchorMin = new Vector2(0f, 0f);
        socialsRect.anchorMax = new Vector2(0f, 0f);
        socialsRect.pivot = new Vector2(0f, 0f);
        socialsRect.anchoredPosition = new Vector2(20f, 20f);

        var layout = socialsContainer.AddComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.LowerLeft;
        layout.spacing = 10f;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = false;
        layout.childControlHeight = false;
        layout.childControlWidth = false;

        var discordSprite = ResourceLoader.LoadEmbeddedTexture("ONI_Together.discord.png");
        AddSocialButton(socialsContainer.transform, ONI_Together.STRINGS.UI.MAINMENU.DISCORD_INFO, "https://discord.gg/jpxveK6mmY", discordSprite);

        int buttonCount = socialsContainer.transform.childCount;
        float buttonHeight = 96f;
        float totalHeight = buttonCount * buttonHeight + (buttonCount - 1) * layout.spacing;
        socialsRect.sizeDelta = new Vector2(100f, totalHeight);
    }

    private static void AddSocialButton(Transform parent, string tooltip, string url, Texture2D spriteSheet)
	{
		using var _ = Profiler.Scope();

		if (spriteSheet == null)
			return;

		GameObject buttonGO = new GameObject($"SocialButton_{tooltip}", typeof(RectTransform));
		buttonGO.transform.SetParent(parent, false);

		var buttonImage = buttonGO.AddComponent<Image>();

		var button = buttonGO.AddComponent<Button>();

		var rectTransform = button.GetComponent<RectTransform>();
		rectTransform.sizeDelta = new Vector2(96f, 96f);

		// slice the spritesheet (3 frames horizontally)
		Sprite normalSprite = Sprite.Create(spriteSheet, new Rect(0, 0, 512, 512), new Vector2(0.5f, 0.5f));
		Sprite highlightedSprite = Sprite.Create(spriteSheet, new Rect(512, 0, 512, 512), new Vector2(0.5f, 0.5f));
		Sprite pressedSprite = Sprite.Create(spriteSheet, new Rect(1024, 0, 512, 512), new Vector2(0.5f, 0.5f));

		buttonImage.sprite = normalSprite;

		var spriteState = new SpriteState
		{
			highlightedSprite = highlightedSprite,
			pressedSprite = pressedSprite
		};
		button.spriteState = spriteState;
		button.transition = Selectable.Transition.SpriteSwap;

		var tooltipComp = buttonGO.AddComponent<ToolTip>();
		tooltipComp.toolTip = tooltip;

		button.onClick.AddListener(() =>
		{
			Application.OpenURL(url);
		});
	}
}
