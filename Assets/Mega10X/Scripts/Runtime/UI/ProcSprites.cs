using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mega10X
{
    /// <summary>
    /// The shapes the PixiJS build drew with Graphics + BlurFilter (glows, payline, panels, coins,
    /// buttons), rendered once into small textures and reused, so nothing is re-drawn per frame.
    /// Crisp shapes are rendered at 2x for HD screens; soft glows at 1x (they're blurry anyway).
    /// </summary>
    public static class ProcSprites
    {
        private const float HD = 2f;
        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

        private delegate Color Shader(float x, float y);

        /// <summary>Renders shader(x, y) (design px, y down, pixel centres) into a sprite.</summary>
        private static Sprite Render(string key, float w, float h, float scale, Vector4 borderDesign, Shader shader)
        {
            Sprite cached;
            if (Cache.TryGetValue(key, out cached) && cached != null) return cached;

            int pw = Mathf.Max(1, Mathf.CeilToInt(w * scale));
            int ph = Mathf.Max(1, Mathf.CeilToInt(h * scale));
            var pixels = new Color32[pw * ph];
            for (int j = 0; j < ph; j++)
            {
                float y = (ph - 1 - j + 0.5f) / scale; // texture rows start at the bottom
                for (int i = 0; i < pw; i++)
                {
                    float x = (i + 0.5f) / scale;
                    pixels[j * pw + i] = shader(x, y);
                }
            }
            var tex = new Texture2D(pw, ph, TextureFormat.RGBA32, false)
            {
                name = "Proc_" + key,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, true); // no CPU copy kept

            var sprite = Sprite.Create(tex, new UnityEngine.Rect(0, 0, pw, ph), new Vector2(0.5f, 0.5f),
                100f * scale, 0, SpriteMeshType.FullRect, borderDesign * scale);
            sprite.name = key;
            Cache[key] = sprite;
            return sprite;
        }

        /// <summary>Signed distance to a rounded rectangle (negative inside).</summary>
        private static float SdRoundRect(float x, float y, float left, float top, float w, float h, float r)
        {
            float cx = left + w / 2, cy = top + h / 2;
            float qx = Mathf.Abs(x - cx) - (w / 2 - r);
            float qy = Mathf.Abs(y - cy) - (h / 2 - r);
            float ox = Mathf.Max(qx, 0), oy = Mathf.Max(qy, 0);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0) - r;
        }

        private static float Coverage(float sd, float scale) { return Mathf.Clamp01(0.5f - sd * scale); }

        private static Color Over(Color top, Color bottom)
        {
            float a = top.a + bottom.a * (1 - top.a);
            if (a <= 0) return new Color(0, 0, 0, 0);
            Color c = (top * top.a + bottom * bottom.a * (1 - top.a)) / a;
            c.a = a;
            return c;
        }

        private static Color Gradient3(Color a, Color b, Color c, float t)
        {
            return t < 0.5f ? Color.Lerp(a, b, t * 2) : Color.Lerp(b, c, (t - 0.5f) * 2);
        }

        // --- Basic -------------------------------------------------------------------------------

        public static Sprite White
        {
            get { return Render("white", 4, 4, 1, Vector4.zero, (x, y) => Color.white); }
        }

        // --- Glows (replacing Pixi BlurFilter) -------------------------------------------------------

        /// <summary>A filled rounded rect blurred by a gaussian of sigma, 9-sliced. Place it over the
        /// shape's rect expanded by <see cref="SoftPad"/> on every side.</summary>
        public static Sprite SoftRect(float radius, float sigma)
        {
            float pad = SoftPad(sigma);
            float size = (pad + radius + 2) * 2;
            float b = pad + radius + 1;
            return Render("soft_" + radius + "_" + sigma, size, size, 1, new Vector4(b, b, b, b), (x, y) =>
            {
                float sd = SdRoundRect(x, y, pad, pad, size - pad * 2, size - pad * 2, radius);
                float a = sd <= 0 ? 1f : Mathf.Exp(-(sd * sd) / (2 * sigma * sigma));
                return new Color(1, 1, 1, a);
            });
        }

        public static float SoftPad(float sigma) { return Mathf.Ceil(sigma * 3); }

        /// <summary>A blurred rectangular outline (the glowing reel-window border), 9-sliced. Place over
        /// the outlined rect expanded by SoftPad(sigma).</summary>
        public static Sprite GlowRing(float sigma)
        {
            float pad = SoftPad(sigma);
            float size = pad * 2 + 6;
            float b = pad + 2;
            return Render("ring_" + sigma, size, size, 1, new Vector4(b, b, b, b), (x, y) =>
            {
                float sd = Mathf.Abs(SdRoundRect(x, y, pad, pad, size - pad * 2, size - pad * 2, 0));
                return new Color(1, 1, 1, Mathf.Exp(-(sd * sd) / (2 * sigma * sigma)));
            });
        }

        /// <summary>A soft horizontal bar (the payline's win glow), 9-sliced horizontally. Its visible
        /// core is `thickness` tall; place it over the bar expanded by SoftPad(sigma).</summary>
        public static Sprite SoftLine(float thickness, float sigma)
        {
            float pad = SoftPad(sigma);
            float h = thickness + pad * 2;
            float w = pad * 2 + 4;
            return Render("line_" + thickness + "_" + sigma, w, h, 1, new Vector4(pad + 1, 0, pad + 1, 0), (x, y) =>
            {
                float sd = SdRoundRect(x, y, pad, pad, w - pad * 2, thickness, 0);
                float a = sd <= 0 ? 1f : Mathf.Exp(-(sd * sd) / (2 * sigma * sigma));
                return new Color(1, 1, 1, a);
            });
        }

        /// <summary>A soft elliptical blob (stamp glow, highlights).</summary>
        public static Sprite SoftEllipse()
        {
            return Render("ellipse", 128, 128, 1, Vector4.zero, (x, y) =>
            {
                float dx = (x - 64) / 64, dy = (y - 64) / 64;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1 - d);
                return new Color(1, 1, 1, a * a * (3 - 2 * a));
            });
        }

        // --- Crisp shapes --------------------------------------------------------------------------

        /// <summary>A hollow rectangle border of `thickness` design px, 9-sliced (fill center off).</summary>
        public static Sprite HollowRect(float thickness)
        {
            float size = thickness * 2 + 4;
            float b = thickness + 1;
            return Render("hollow_" + thickness, size, size, HD, new Vector4(b, b, b, b), (x, y) =>
            {
                bool edge = x < thickness || y < thickness || x > size - thickness || y > size - thickness;
                return new Color(1, 1, 1, edge ? 1 : 0);
            });
        }

        /// <summary>A rounded box with fill + stroke, 9-sliced so it stretches to any size.</summary>
        public static Sprite RoundedBox(float radius, Color fill, Color stroke, float strokeWidth)
        {
            float size = (radius + strokeWidth + 2) * 2;
            float b = radius + strokeWidth + 1;
            string key = "box_" + radius + "_" + ColorUtility.ToHtmlStringRGBA(fill) + "_" + ColorUtility.ToHtmlStringRGBA(stroke) + "_" + strokeWidth;
            return Render(key, size, size, HD, new Vector4(b, b, b, b), (x, y) =>
            {
                float sd = SdRoundRect(x, y, 0, 0, size, size, radius);
                float outer = Coverage(sd, HD);
                if (strokeWidth <= 0) { Color f = fill; f.a *= outer; return f; }
                float inner = Coverage(sd + strokeWidth, HD);
                return Over(new Color(fill.r, fill.g, fill.b, fill.a * inner), new Color(stroke.r, stroke.g, stroke.b, stroke.a * outer));
            });
        }

        /// <summary>An exact-size rounded panel with a 3-stop vertical gradient and a border (buttons,
        /// the control bar, the balance pill).</summary>
        public static Sprite GradientPanel(float w, float h, float radius, Color top, Color mid, Color bottom, Color border, float borderWidth)
        {
            string key = "grad_" + w + "x" + h + "_" + radius + "_" + ColorUtility.ToHtmlStringRGBA(top) + ColorUtility.ToHtmlStringRGBA(mid)
                         + ColorUtility.ToHtmlStringRGBA(bottom) + ColorUtility.ToHtmlStringRGBA(border) + borderWidth;
            return Render(key, w, h, HD, Vector4.zero, (x, y) =>
            {
                float sd = SdRoundRect(x, y, 0, 0, w, h, radius);
                float outer = Coverage(sd, HD);
                Color fill = Gradient3(top, mid, bottom, y / h);
                if (borderWidth > 0)
                {
                    float inner = Coverage(sd + borderWidth, HD);
                    fill = Color.Lerp(border, fill, inner);
                }
                fill.a *= outer;
                return fill;
            });
        }

        /// <summary>A rounded panel filled with a radial gradient (info popup / loading backgrounds).</summary>
        public static Sprite RadialPanel(float w, float h, float radius, Vector2 centerFrac, Color c0, Color c1, Color c2, float reachFrac)
        {
            string key = "radial_" + w + "x" + h + "_" + radius + "_" + centerFrac + reachFrac + ColorUtility.ToHtmlStringRGB(c0) + ColorUtility.ToHtmlStringRGB(c2);
            float scale = Mathf.Min(1f, 640f / Mathf.Max(w, h)); // smooth gradient: low res is fine
            return Render(key, w, h, scale, Vector4.zero, (x, y) =>
            {
                float dx = (x / w - centerFrac.x), dy = (y / h - centerFrac.y);
                float d = Mathf.Sqrt(dx * dx + dy * dy) / reachFrac;
                Color c = Gradient3(c0, c1, c2, Mathf.Clamp01(d));
                c.a = radius > 0 ? Coverage(SdRoundRect(x, y, 0, 0, w, h, radius), scale) : 1;
                return c;
            });
        }

        /// <summary>Horizontal gradient strip (progress-bar fill).</summary>
        public static Sprite HorizontalGradient(Color left, Color right, float radius, float w, float h)
        {
            string key = "hgrad_" + ColorUtility.ToHtmlStringRGBA(left) + ColorUtility.ToHtmlStringRGBA(right) + radius + "_" + w + "x" + h;
            return Render(key, w, h, HD, Vector4.zero, (x, y) =>
            {
                Color c = Color.Lerp(left, right, x / w);
                c.a *= Coverage(SdRoundRect(x, y, 0, 0, w, h, radius), HD);
                return c;
            });
        }

        /// <summary>The logo's shine: a diagonal light band, transparent at both sides.</summary>
        public static Sprite ShineBand()
        {
            return Render("shine", 128, 64, 1, Vector4.zero, (x, y) =>
            {
                // 105deg band: shift x by y slightly, peak at the middle
                float t = (x + (y - 32) * 0.27f) / 128f;
                float a = Mathf.Clamp01(1 - Mathf.Abs(t - 0.5f) / 0.08f);
                return new Color(1, 1, 1, a * 0.85f);
            });
        }

        // --- Coins & icons ------------------------------------------------------------------------------

        /// <summary>The coin shower's gold coin (port of WinEffects.ts makeCoinTexture), at 2x.</summary>
        public static Sprite Coin()
        {
            const float size = 48, r = 24;
            Color rim = Ui.Hex(0xe0a100), rimStroke = Ui.Hex(0x8a5200), face = Ui.Hex(0xffcf3a), faceStroke = Ui.Hex(0xb97800), bar = Ui.Hex(0xc98a00);
            return Render("coin", size, size, HD, Vector4.zero, (x, y) =>
            {
                float d = Mathf.Sqrt((x - r) * (x - r) + (y - r) * (y - r));
                Color c = new Color(0, 0, 0, 0);
                c = Over(new Color(rim.r, rim.g, rim.b, Coverage(d - (r - 1), HD)), c);
                c = Over(new Color(rimStroke.r, rimStroke.g, rimStroke.b, Coverage(Mathf.Abs(d - (r - 1)) - 1.25f, HD)), c);
                c = Over(new Color(face.r, face.g, face.b, Coverage(d - (r - 7), HD)), c);
                c = Over(new Color(faceStroke.r, faceStroke.g, faceStroke.b, Coverage(Mathf.Abs(d - (r - 7)) - 1f, HD)), c);
                float sdBar = SdRoundRect(x, y, r - 3, r - 11, 6, 22, 0);
                c = Over(new Color(bar.r, bar.g, bar.b, Coverage(sdBar, HD)), c);
                float ex = (x - (r - 6)) / 7f, ey = (y - (r - 9)) / 4f;
                float e = Mathf.Sqrt(ex * ex + ey * ey);
                c = Over(new Color(1, 1, 1, 0.55f * Mathf.Clamp01((1 - e) * 4)), c);
                return c;
            });
        }

        /// <summary>The balance pill's small "$" coin (the $ itself is a Text on top).</summary>
        public static Sprite CoinIcon()
        {
            Color fill = Ui.Hex(0xfbbf24), stroke = Ui.Hex(0x92400e);
            return Render("coinicon", 24, 24, 4, Vector4.zero, (x, y) =>
            {
                float d = Mathf.Sqrt((x - 12) * (x - 12) + (y - 12) * (y - 12));
                Color c = new Color(fill.r, fill.g, fill.b, Coverage(d - 9, 4));
                return Over(new Color(stroke.r, stroke.g, stroke.b, Coverage(Mathf.Abs(d - 9) - 0.75f, 4)), c);
            });
        }

        /// <summary>The AUTO button's circular-arrows icon (the SVG of the original), drawn in black.</summary>
        public static Sprite AutoplayIcon()
        {
            return Render("autoicon", 24, 24, 4, Vector4.zero, (x, y) =>
            {
                // Same geometry as the original SVG (24x24 viewBox, stroke 2):
                //   arc r=8 from (4,12) over the top to (18.93,8)    -> angles [-180, -30]
                //   arc r=8 from (20,12) under the bottom to (5.07,16) -> angles [0, 150]
                //   arrowheads "M20 3v5h-5" and "M4 21v-5h5"
                float dx = x - 12, dy = y - 12;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg; // y is down: negative = above centre
                bool onUpper = ang <= -30 || ang >= 179f;
                bool onLower = ang >= 0 && ang <= 150;
                float a = (onUpper || onLower) ? Coverage(Mathf.Abs(d - 8) - 1, 4) : 0;
                a = Mathf.Max(a, Coverage(SdRoundRect(x, y, 19, 2, 2, 7, 1), 4));
                a = Mathf.Max(a, Coverage(SdRoundRect(x, y, 14, 7, 7, 2, 1), 4));
                a = Mathf.Max(a, Coverage(SdRoundRect(x, y, 3, 15, 2, 7, 1), 4));
                a = Mathf.Max(a, Coverage(SdRoundRect(x, y, 3, 15, 7, 2, 1), 4));
                return new Color(0, 0, 0, Mathf.Clamp01(a));
            });
        }

        /// <summary>Frees every generated texture (on full teardown).</summary>
        public static void Clear()
        {
            foreach (var s in Cache.Values)
            {
                if (s == null) continue;
                var tex = s.texture;
                UnityEngine.Object.Destroy(s);
                if (tex != null) UnityEngine.Object.Destroy(tex);
            }
            Cache.Clear();
        }
    }
}
