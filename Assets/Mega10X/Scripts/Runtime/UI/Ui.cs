using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// uGUI construction helpers. Layout uses the PixiJS build's own design coordinates: (x, y) is
    /// a top-left corner in pixels, y growing downward from the parent's top-left, so every
    /// position measured off the original art carries over unchanged.
    /// </summary>
    public static class Ui
    {
        public const int UILayer = 5;

        private static Font _font;
        private static Font _digital;

        /// <summary>Unity's built-in UI font (Arial-like).</summary>
        public static Font Font
        {
            get
            {
                if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return _font;
            }
        }

        /// <summary>The LCD font of the BET/WIN readouts. Drop Digital-7 as
        /// Resources/Mega10X/Fonts/Digital-7.ttf to use it; falls back to the built-in font.</summary>
        public static Font DigitalFont
        {
            get
            {
                if (_digital == null)
                {
                    _digital = Resources.Load<Font>("Mega10X/Fonts/Digital-7");
                    if (_digital == null) _digital = Font;
                }
                return _digital;
            }
        }

        public static Color Hex(uint rgb, float alpha = 1f)
        {
            return new Color(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f, alpha);
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = UILayer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>Top-left placement in design pixels (y down).</summary>
        public static RectTransform Place(this RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>Centre placement in design pixels (y down from the parent's top).</summary>
        public static RectTransform PlaceCentered(this RectTransform rt, float cx, float cy, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(cx, -cy);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>Fills the parent, inset by the given margins.</summary>
        public static RectTransform Stretch(this RectTransform rt, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static Image Image(string name, Transform parent, Sprite sprite, Color color, bool raycast = false)
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycast;
            if (sprite != null && sprite.border != Vector4.zero) img.type = UnityEngine.UI.Image.Type.Sliced;
            return img;
        }

        public static Text Text(string name, Transform parent, string text, int size, Color color,
            TextAnchor anchor = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Bold, Font font = null)
        {
            var rt = Rect(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = font != null ? font : Font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = anchor;
            t.text = text;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>A Text that wraps inside its rect (for layout groups).</summary>
        public static Text WrappingText(string name, Transform parent, string text, int size, Color color,
            TextAnchor anchor = TextAnchor.UpperLeft, FontStyle style = FontStyle.Normal)
        {
            var t = Text(name, parent, text, size, color, anchor, style);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.lineSpacing = 1.15f;
            return t;
        }

        public static LayoutElement Layout(Component c, float prefW = -1, float prefH = -1, float flexW = -1, float flexH = -1, float minW = -1, float minH = -1)
        {
            var le = c.gameObject.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = prefW;
            le.preferredHeight = prefH;
            le.flexibleWidth = flexW;
            le.flexibleHeight = flexH;
            le.minWidth = minW;
            le.minHeight = minH;
            return le;
        }

        public static string Money(double amount)
        {
            return amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
        }

        public static string ColorTag(uint rgb)
        {
            return "#" + rgb.ToString("x6");
        }
    }
}
