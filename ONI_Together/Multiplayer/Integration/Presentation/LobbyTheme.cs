using PeterHan.PLib.UI;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>
    /// The lobby's palette and sprite lookup, in one place.
    /// </summary>
    /// <remarks>
    /// Colour in ONI's UI is semantic, not decorative: Klei pink means "this
    /// is the action you came here to take". The first pass of this dialog
    /// spent pink on nine list rows and on both Steam buttons, so the two
    /// controls that actually start a session were the greyest things on
    /// screen. These styles exist so that intent is chosen once here rather
    /// than guessed at each call site.
    /// </remarks>
    internal static class LobbyTheme
    {
        private static ColorStyleSetting _row;
        private static ColorStyleSetting _rowSelected;
        private static ColorStyleSetting _quiet;

        /// <summary>A save row: parchment, readable, and visually silent.</summary>
        internal static ColorStyleSetting Row => _row ??= Build(
            new Color32(226, 219, 201, 255),
            new Color32(242, 237, 224, 255),
            new Color32(206, 198, 178, 255));

        /// <summary>The chosen save. Tinted, not shouting.</summary>
        internal static ColorStyleSetting RowSelected => _rowSelected ??= Build(
            new Color32(196, 122, 148, 255),
            new Color32(214, 140, 166, 255),
            new Color32(176, 104, 130, 255));

        /// <summary>Secondary actions and anything destructive but rare.</summary>
        internal static ColorStyleSetting Quiet => _quiet ??= Build(
            new Color32(58, 66, 88, 255),
            new Color32(76, 86, 112, 255),
            new Color32(46, 53, 71, 255));

        private static ColorStyleSetting Build(Color inactive, Color hover, Color active)
        {
            ColorStyleSetting style =
                ScriptableObject.CreateInstance<ColorStyleSetting>();
            style.inactiveColor = inactive;
            style.hoverColor = hover;
            style.activeColor = active;
            style.disabledColor = new Color32(48, 52, 64, 255);
            style.disabledActiveColor = style.disabledColor;
            style.disabledhoverColor = style.disabledColor;
            return style;
        }

        /// <summary>Save row fill: parchment, readable, visually silent.</summary>
        internal static Color RowFill => new Color32(226, 219, 201, 255);

        /// <summary>The chosen save. Tinted, not shouting.</summary>
        internal static Color RowFillSelected => new Color32(214, 168, 186, 255);

        /// <summary>
        /// A save the current DLC configuration cannot open. Same parchment,
        /// drained, so the row still reads as a colony that exists.
        /// </summary>
        internal static Color RowFillBlocked => new Color32(186, 182, 172, 255);

        /// <summary>Panel fill for an inset box.</summary>
        internal static Color Inset => new Color32(30, 35, 48, 255);

        /// <summary>Fill behind a card: a shade off the dialog, not a box in a box.</summary>
        internal static Color CardFill => new Color32(42, 48, 64, 255);

        /// <summary>The invite banner: tinted toward Klei pink so it reads as the
        /// one thing on the page that arrived for you.</summary>
        internal static Color InviteFill => new Color32(96, 48, 66, 255);

        /// <summary>Fill behind a section's heading tag.</summary>
        internal static Color HeadingTag => new Color32(150, 60, 92, 255);

        internal static Color OnlineDot => new Color32(120, 214, 122, 255);
        internal static Color OfflineDot => new Color32(128, 136, 152, 255);

        /// <summary>
        /// First sprite of <paramref name="candidates"/> that this build of the
        /// game actually has, or null.
        /// </summary>
        /// <remarks>
        /// Sprite names are not part of any contract and are not greppable out
        /// of the assembly, so a hard-coded name is a guess that would throw or
        /// draw nothing on a version that renamed it. Missing icons degrade to
        /// a label with no icon, which is plain rather than broken.
        /// </remarks>
        internal static Sprite Icon(params string[] candidates)
        {
            if (candidates == null) return null;
            foreach (string name in candidates)
            {
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    Sprite sprite = Assets.GetSprite(name);
                    if (sprite != null) return sprite;
                }
                catch (System.Exception)
                {
                    // Assets.GetSprite throws on some names rather than
                    // returning null; either way this candidate is unusable.
                }
            }
            return null;
        }
    }
}
