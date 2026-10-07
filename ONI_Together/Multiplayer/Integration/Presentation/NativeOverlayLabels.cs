using System.Collections.Generic;
using PeterHan.PLib.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Overlay text uses the same localized SDF font as the game's UI.</summary>
    internal sealed class NativeOverlayLabels
    {
        private sealed class Label
        {
            internal RectTransform Clip;
            internal TextMeshProUGUI Text;
            internal bool Active;
            internal bool Positioned;
            internal Rect VisibleArea;
            internal Rect TextArea;
            internal TMP_FontAsset Font;
            internal int FontSize;
            internal Color Color;
            internal TextAlignmentOptions Alignment;
        }

        private readonly RectTransform _canvas;
        private readonly Dictionary<string, Label> _labels = new Dictionary<string, Label>();
        private readonly HashSet<string> _used = new HashSet<string>();
        private TMP_FontAsset _font;

        internal NativeOverlayLabels(Transform owner)
        {
            var root = new GameObject("LocalizedOverlayText", typeof(RectTransform), typeof(Canvas));
            root.transform.SetParent(owner, false);
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 11;
            _canvas = root.GetComponent<RectTransform>();
            // No GraphicRaycaster: these labels never intercept a game or dialog click.
        }

        internal void BeginFrame()
        {
            _used.Clear();
            // One lookup per repaint, shared by every label. A language change
            // can replace the asset, so do not cache it for the session lifetime.
            _font = Localization.FontAsset ?? PUITuning.Fonts.TextLightStyle.sdfFont;
        }

        internal void Draw(string key, Rect area, string value, Color color,
            int fontSize, Rect? clip = null, bool centered = false)
        {
            Rect visible = area;
            if (clip.HasValue)
            {
                Rect bounds = clip.Value;
                visible = Rect.MinMaxRect(Mathf.Max(area.xMin, bounds.xMin), Mathf.Max(area.yMin, bounds.yMin),
                    Mathf.Min(area.xMax, bounds.xMax), Mathf.Min(area.yMax, bounds.yMax));
                if (visible.width <= 0 || visible.height <= 0) return;
            }
            _used.Add(key);
            if (!_labels.TryGetValue(key, out Label label))
            {
                var mask = new GameObject("LabelClip", typeof(RectTransform), typeof(RectMask2D));
                mask.transform.SetParent(_canvas, false);
                var text = new GameObject("LocalizedText", typeof(RectTransform), typeof(TextMeshProUGUI));
                text.transform.SetParent(mask.transform, false);
                label = new Label { Clip = mask.GetComponent<RectTransform>(), Text = text.GetComponent<TextMeshProUGUI>() };
                Anchor(label.Clip);
                Anchor(label.Text.rectTransform);
                label.Active = true;
                label.Text.richText = false;
                label.Text.raycastTarget = false;
                label.Text.enableAutoSizing = false;
                label.Text.textWrappingMode = TextWrappingModes.Normal;
                label.Text.overflowMode = TextOverflowModes.Ellipsis;
                _labels.Add(key, label);
            }
            SetActive(label, true);
            Rect textArea = new Rect(area.x - visible.x + 8, area.y - visible.y,
                Mathf.Max(1, area.width - 16), area.height);
            if (!label.Positioned || label.VisibleArea != visible)
            {
                Place(label.Clip, visible);
                label.VisibleArea = visible;
            }
            if (!label.Positioned || label.TextArea != textArea)
            {
                Place(label.Text.rectTransform, textArea);
                label.TextArea = textArea;
            }
            label.Positioned = true;
            // Avoid setting Unity/TMP properties on stationary labels: setters
            // may dirty layout/geometry even when the visible result is unchanged.
            if (label.Font != _font) { label.Text.font = _font; label.Font = _font; }
            if (label.FontSize != fontSize) { label.Text.fontSize = fontSize; label.FontSize = fontSize; }
            if (label.Color != color) { label.Text.color = color; label.Color = color; }
            var alignment = centered ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
            if (label.Alignment != alignment) { label.Text.alignment = alignment; label.Alignment = alignment; }
            if (label.Text.text != value) label.Text.text = value;
        }

        internal void EndFrame()
        {
            foreach (var pair in _labels)
                if (!_used.Contains(pair.Key)) SetActive(pair.Value, false);
        }

        internal void Hide()
        {
            foreach (Label label in _labels.Values) SetActive(label, false);
        }

        private static void SetActive(Label label, bool active)
        {
            if (label.Active == active) return;
            label.Clip.gameObject.SetActive(active);
            label.Active = active;
        }

        private static void Anchor(RectTransform transform)
            => transform.anchorMin = transform.anchorMax = transform.pivot = new Vector2(0, 1);

        private static void Place(RectTransform transform, Rect area)
        {
            transform.anchoredPosition = new Vector2(area.x, -area.y);
            transform.sizeDelta = area.size;
        }
    }
}
