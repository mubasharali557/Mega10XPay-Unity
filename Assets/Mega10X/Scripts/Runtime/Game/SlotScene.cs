using System;
using System.Collections;
using System.Collections.Generic;
using Mega10X.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// The slot machine itself (port of Mega10XPayScene.ts): bg art, 3 masked reel windows, the
    /// per-reel frame glow, the payline, the BET/WIN readouts baked into the art's dark box, the
    /// multiplier stamp and the coin shower. All positions are the original's, measured off bg.webp
    /// in the 1322×605 design space.
    /// </summary>
    public class SlotScene : MonoBehaviour
    {
        public const float CanvasWidth = 1322f;
        public const float CanvasHeight = 605f;
        private const int ReelCount = 3;
        private const int VisibleRows = 3;

        private const float WindowLeft = 258f;
        private const float WindowRight = 1089f;
        private const float ColumnGap = 30f;
        private const float PaylineY = 273f;
        private const float WindowWidth = WindowRight - WindowLeft;
        public const float CellWidth = (WindowWidth - (ReelCount - 1) * ColumnGap) / ReelCount;
        public const float CellHeight = (480f - 95f) / VisibleRows;
        private const float WindowHeight = VisibleRows * CellHeight;
        private const float WindowTop = PaylineY - 1.5f * CellHeight;

        private const float ReadoutLeft = 187f, ReadoutRight = 1169f, ReadoutTop = 468f, ReadoutBottom = 524f;
        private const string BetGhostPattern = "00000.00";
        private const string WinGhostPattern = "00000.00";
        private const int DigitFontSize = 42;
        private const float DigitPanelPadX = 12f, DigitPanelHeightFrac = 0.74f, DigitPanelOffsetY = 3f;

        private const float FrameGlowPulsePeriod = 1.2f;
        private static readonly Color PaylineIdle = new Color(0, 0, 0, 0.85f);
        private static readonly Color PaylineWin = Ui.Hex(0x2ea3ff, 0.85f);

        private readonly List<ReelView> _reels = new List<ReelView>();
        private readonly Image[] _frameBackdrops = new Image[ReelCount];
        private readonly Image[] _frameBorders = new Image[ReelCount];
        private readonly bool[] _frameLit = new bool[ReelCount];
        private bool _frameGlowActive;
        private float _frameGlowStart;
        private Image _payline, _paylineGlow;
        private Text _betValue, _winValue;
        private MultiplierStamp _stamp;
        private CoinShower _coins;

        public static SlotScene Create(RectTransform parent, Sprite background, Dictionary<Sym, Sprite> symbols)
        {
            var root = Ui.Rect("SlotScene", parent).Place(0, 0, CanvasWidth, CanvasHeight);
            var scene = root.gameObject.AddComponent<SlotScene>();
            scene.Build(root, background, symbols);
            return scene;
        }

        private void Build(RectTransform root, Sprite background, Dictionary<Sym, Sprite> symbols)
        {
            // bg.webp stretched to the full design canvas (the original's 1024×468 art → 1322×605).
            Ui.Image("Background", root, background, Color.white).rectTransform.Place(0, 0, CanvasWidth, CanvasHeight);

            var idle = new[] { Sym.SEVEN, Sym.SINGLE_BAR, Sym.DOUBLE_BAR };
            for (int i = 0; i < ReelCount; i++)
            {
                float left = WindowLeft + i * (CellWidth + ColumnGap);
                // Each reel window is its own canvas, so a spinning reel only rebuilds its own mesh.
                var window = Ui.Rect("Reel" + i, root).Place(left, WindowTop, CellWidth, WindowHeight);
                var sub = window.gameObject.AddComponent<Canvas>();
                sub.overrideSorting = false;
                var mask = Ui.Rect("Mask", window).Stretch();
                mask.gameObject.AddComponent<RectMask2D>();
                var reel = new ReelView(mask, symbols, CellWidth, CellHeight, WindowHeight);
                reel.ShowStatic(idle);
                _reels.Add(reel);
            }

            // Frame glow per reel (hidden until a win): soft blurred border + crisp pulsing stroke.
            const float ringSigma = 10f; // Pixi BlurFilter strength 20
            float ringPad = ProcSprites.SoftPad(ringSigma);
            for (int i = 0; i < ReelCount; i++)
            {
                float left = WindowLeft + i * (CellWidth + ColumnGap);
                _frameBackdrops[i] = Ui.Image("FrameGlow" + i, root, ProcSprites.GlowRing(ringSigma), Ui.Hex(0xffb300, 0.7f));
                _frameBackdrops[i].rectTransform.Place(left - ringPad, WindowTop - ringPad, CellWidth + ringPad * 2, WindowHeight + ringPad * 2);
                _frameBackdrops[i].enabled = false;

                _frameBorders[i] = Ui.Image("FrameBorder" + i, root, ProcSprites.HollowRect(8), Ui.Hex(0xffd700, 0.9f));
                _frameBorders[i].fillCenter = false;
                _frameBorders[i].rectTransform.Place(left - 4, WindowTop - 4, CellWidth + 8, WindowHeight + 8);
                _frameBorders[i].enabled = false;
            }

            // The payline: black at rest, blue (with a soft glow) while a win sits on it.
            const float lineSigma = 3f; // Pixi BlurFilter strength 6
            float linePad = ProcSprites.SoftPad(lineSigma);
            _paylineGlow = Ui.Image("PaylineGlow", root, ProcSprites.SoftLine(18, lineSigma), Ui.Hex(0x2ea3ff, 0.7f));
            _paylineGlow.rectTransform.Place(WindowLeft - linePad, PaylineY - 9 - linePad, WindowWidth + linePad * 2, 18 + linePad * 2);
            _paylineGlow.enabled = false;
            _payline = Ui.Image("Payline", root, ProcSprites.White, PaylineIdle);
            _payline.rectTransform.Place(WindowLeft, PaylineY - 2.5f, WindowWidth, 5);

            BuildReadouts(root);

            // Win celebrations, on top of everything.
            _stamp = new MultiplierStamp(root, WindowLeft + WindowWidth / 2, PaylineY);
            _coins = new CoinShower(root, CanvasWidth, CanvasHeight, ReadoutTop);
        }

        /// <summary>BET / WIN in the dark box below the reels: a label, then a dim "00000.00" ghost with
        /// the bright value right-aligned over it, on a black LED panel.</summary>
        private void BuildReadouts(RectTransform root)
        {
            float boxWidth = ReadoutRight - ReadoutLeft;
            float centerY = (ReadoutTop + ReadoutBottom) / 2;
            float barHeight = ReadoutBottom - ReadoutTop;

            Label(root, "BET", ReadoutLeft + boxWidth * 0.06f, centerY);
            _betValue = Digits(root, "Bet", ReadoutLeft + boxWidth * 0.42f, centerY, barHeight, BetGhostPattern, Ui.Hex(0xf4f4f5));
            Label(root, "WIN", ReadoutLeft + boxWidth * 0.53f, centerY);
            _winValue = Digits(root, "Win", ReadoutLeft + boxWidth * 0.91f, centerY, barHeight, WinGhostPattern, Ui.Hex(0xef4444));
        }

        private static void Label(RectTransform root, string text, float x, float centerY)
        {
            var t = Ui.Text(text + "Label", root, text, 24, Ui.Hex(0xe4e4e7), TextAnchor.MiddleLeft, FontStyle.Bold);
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0, 1);
            t.rectTransform.pivot = new Vector2(0, 0.5f);
            t.rectTransform.anchoredPosition = new Vector2(x, -centerY);
            t.rectTransform.sizeDelta = new Vector2(120, 40);
        }

        private static Text Digits(RectTransform root, string name, float rightEdge, float centerY, float barHeight, string ghostPattern, Color valueColor)
        {
            var panel = Ui.Image(name + "Panel", root, ProcSprites.RoundedBox(6, Color.black, Ui.Hex(0x52525b), 1.5f), Color.white);
            var ghost = MakeDigitText(root, name + "Ghost", ghostPattern, Ui.Hex(0x2e2e33), rightEdge, centerY);
            float w = ghost.preferredWidth + DigitPanelPadX * 2;
            float h = barHeight * DigitPanelHeightFrac;
            panel.rectTransform.Place(rightEdge + DigitPanelPadX - w, centerY + DigitPanelOffsetY - h / 2, w, h);
            ghost.transform.SetAsLastSibling();
            return MakeDigitText(root, name + "Value", "0.00", valueColor, rightEdge, centerY);
        }

        private static Text MakeDigitText(RectTransform root, string name, string text, Color color, float rightEdge, float centerY)
        {
            var t = Ui.Text(name, root, text, DigitFontSize, color, TextAnchor.MiddleRight, FontStyle.Normal, Ui.DigitalFont);
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0, 1);
            t.rectTransform.pivot = new Vector2(1, 0.5f);
            t.rectTransform.anchoredPosition = new Vector2(rightEdge, -centerY);
            t.rectTransform.sizeDelta = new Vector2(320, 56);
            return t;
        }

        public void UpdateReadouts(double betAmount, double winAmount)
        {
            string bet = betAmount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            string win = winAmount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            if (_betValue.text != bet) _betValue.text = bet;
            if (_winValue.text != win) _winValue.text = win;
        }

        /// <summary>Spins all reels and lands on the result; reel i stops after 0.9 + 0.35·i seconds.
        /// onReelLand fires as each one stops.</summary>
        public IEnumerator Spin(Sym[][] reels, bool[] halfStopReels, Action<int> onReelLand)
        {
            for (int i = 0; i < _reels.Count; i++)
                _reels[i].SpinTo(reels[i], 0.9f + i * 0.35f, halfStopReels[i]);
            var landed = new bool[_reels.Count];
            int remaining = _reels.Count;
            while (remaining > 0)
            {
                for (int i = 0; i < _reels.Count; i++)
                {
                    if (landed[i] || _reels[i].IsSpinning) continue;
                    landed[i] = true;
                    remaining--;
                    if (onReelLand != null) onReelLand(i);
                }
                if (remaining > 0) yield return null;
            }
        }

        /// <summary>Glow + pulse on the winning payline symbols and their reel frames; turning it off
        /// also clears a multiplier stamp still showing.</summary>
        public void SetWinGlow(bool active, bool[] winningReels = null)
        {
            for (int i = 0; i < _reels.Count; i++)
            {
                bool lit = active && (winningReels == null || winningReels[i]);
                if (lit) _reels[i].StartWinGlow(); else _reels[i].StopWinGlow();
                _frameLit[i] = lit;
                _frameBackdrops[i].enabled = lit;
                _frameBorders[i].enabled = lit;
            }
            _payline.color = active ? PaylineWin : PaylineIdle;
            _paylineGlow.enabled = active;
            _frameGlowActive = active;
            _frameGlowStart = Time.unscaledTime;
            if (!active) _stamp.Clear();
        }

        public MultiplierStamp.Handle PlayMultiplierStamp(int multiplier) { return _stamp.Play(multiplier); }

        public void PlayCoinShower(float count) { _coins.Play(count); }

        public bool CoinShowerPlaying { get { return _coins.IsPlaying; } }

        private void Update()
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < _reels.Count; i++) _reels[i].Tick(now);

            if (_frameGlowActive)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin((now - _frameGlowStart) / FrameGlowPulsePeriod * Mathf.PI * 2);
                for (int i = 0; i < ReelCount; i++)
                {
                    if (!_frameLit[i]) continue;
                    var c = _frameBackdrops[i].color;
                    c.a = 0.5f + pulse * 0.4f;
                    _frameBackdrops[i].color = c;
                }
            }

            _stamp.Tick(now);
            _coins.Tick(now, Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            if (_coins != null) _coins.Stop();
        }
    }
}
