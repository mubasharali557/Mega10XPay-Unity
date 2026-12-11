using System.Collections.Generic;
using Mega10X.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// One reel (port of Reel.ts). The reel is a long virtual strip: 75 random filler symbols then
    /// the 3 target symbols, scrolled top-to-bottom with the original easing, timing and spacing.
    /// Instead of creating a sprite per strip symbol each spin (as the PixiJS build did), a pool of
    /// 5 Images is re-pointed every frame at whichever strip symbols are inside the window, so a
    /// spin allocates nothing on the render side.
    /// </summary>
    public sealed class ReelView
    {
        private const int FillerCount = 75;
        /// <summary>Slow breathing glow pulse (seconds per cycle).</summary>
        private const float GlowPulsePeriod = 1.2f;
        /// <summary>The payline symbol renders at this fixed size; neighbours peek in from above/below.</summary>
        private const float SymbolDisplaySize = 210f;
        /// <summary>Extra spacing between consecutive strip positions, on top of the cell height.</summary>
        private const float RowGap = 130f;
        private const int PoolSize = 5;
        private static readonly Color GlowTint = Ui.Hex(0xfff2c0);

        private struct Cell
        {
            public Sym Symbol;
            /// <summary>Strip position in steps (0 = above, 1 = payline, 2 = below when scroll is 0).</summary>
            public float K;
        }

        private readonly Dictionary<Sym, Sprite> _sprites;
        private readonly float _cellWidth, _cellHeight, _windowHeight;
        private readonly List<Cell> _cells = new List<Cell>(FillerCount + 8);
        private readonly List<Cell> _scratch = new List<Cell>(8);
        private readonly Image[] _pool = new Image[PoolSize];
        private readonly Image _glow;
        private readonly float _glowPad;

        /// <summary>The strip's offset in steps (the PixiJS container.y / step).</summary>
        private float _scroll;
        private int _middleCell = 1;

        private bool _spinning;
        private float _spinStart, _spinDuration, _startScroll, _finalScroll;
        private bool _halfStop;
        private int _targetStart, _lastFiller;

        private bool _glowing;
        private float _glowStart;
        private Image _middleImage;

        public bool IsSpinning { get { return _spinning; } }

        private float Step { get { return _cellHeight + RowGap; } }

        public ReelView(RectTransform window, Dictionary<Sym, Sprite> sprites, float cellWidth, float cellHeight, float windowHeight)
        {
            _sprites = sprites;
            _cellWidth = cellWidth;
            _cellHeight = cellHeight;
            _windowHeight = windowHeight;

            // Gold backdrop glow behind the payline symbol (first child = drawn under the symbols).
            const float sigma = 9f; // Pixi BlurFilter strength 18
            _glowPad = ProcSprites.SoftPad(sigma);
            _glow = Ui.Image("WinGlow", window, ProcSprites.SoftRect(12, sigma), Ui.Hex(0xffb300));
            _glow.enabled = false;

            for (int i = 0; i < PoolSize; i++)
            {
                var img = Ui.Image("Symbol" + i, window, null, Color.white);
                img.preserveAspect = true;
                img.rectTransform.PlaceCentered(0, 0, SymbolDisplaySize, SymbolDisplaySize);
                img.enabled = false;
                _pool[i] = img;
            }
        }

        private static float EaseOutBack(float t)
        {
            const float c1 = 0.25f, c3 = c1 + 0.8f;
            float x = t - 1;
            return 1 + c3 * x * x * x + c1 * x * x;
        }

        private Sym RandomSymbol()
        {
            return Mega10xEngine.DisplaySymbols[Random.Range(0, Mega10xEngine.DisplaySymbols.Length)];
        }

        /// <summary>Shows exactly these 3 symbols (above / payline / below), no animation.</summary>
        public void ShowStatic(Sym[] target)
        {
            StopWinGlow();
            _cells.Clear();
            for (int i = 0; i < 3; i++) _cells.Add(new Cell { Symbol = target[i], K = i });
            _scroll = 0;
            _middleCell = 1;
            _spinning = false;
            Render();
        }

        /// <summary>Spins and lands on target. halfStop lands between two symbols (a loss), leaving the
        /// payline spot empty.</summary>
        public void SpinTo(Sym[] target, float duration, bool halfStop)
        {
            StopWinGlow();
            int total = FillerCount + 3;
            for (int i = 0; i < FillerCount; i++) _cells.Add(new Cell { Symbol = RandomSymbol(), K = -(i + 1) });
            _lastFiller = _cells.Count - 1;
            _targetStart = _cells.Count;
            for (int i = 0; i < 3; i++) _cells.Add(new Cell { Symbol = target[i], K = -(total - i) });

            _startScroll = _scroll;
            _finalScroll = _scroll + (halfStop ? total - 0.5f : total);
            _halfStop = halfStop;
            _spinDuration = duration;
            _spinStart = Time.unscaledTime;
            _spinning = true;
        }

        public void Tick(float now)
        {
            if (_spinning)
            {
                float t = Mathf.Clamp01((now - _spinStart) / _spinDuration);
                _scroll = _startScroll + (_finalScroll - _startScroll) * EaseOutBack(t);
                if (t >= 1) Land();
                Render();
            }
            else if (_glowing && _middleImage != null)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin((now - _glowStart) / GlowPulsePeriod * Mathf.PI * 2);
                var c = _glow.color;
                c.a = 0.5f + pulse * 0.5f;
                _glow.color = c;
                float s = 1 + pulse * 0.09f;
                _middleImage.rectTransform.localScale = new Vector3(s, s, 1);
                _middleImage.color = pulse > 0.5f ? GlowTint : Color.white;
            }
        }

        /// <summary>Keeps only what stays on screen and rebases the strip so scroll is 0 again.</summary>
        private void Land()
        {
            _scroll = _finalScroll;
            _scratch.Clear();
            if (_halfStop) _scratch.Add(_cells[_lastFiller]);
            for (int i = 0; i < 3; i++) _scratch.Add(_cells[_targetStart + i]);
            _cells.Clear();
            for (int i = 0; i < _scratch.Count; i++)
            {
                var c = _scratch[i];
                c.K += _scroll;
                _cells.Add(c);
            }
            _middleCell = _halfStop ? 2 : 1; // the target's payline symbol
            _scroll = 0;
            _spinning = false;
        }

        /// <summary>Points the pooled Images at the strip symbols currently inside the window.</summary>
        private void Render()
        {
            int used = 0;
            _middleImage = null;
            float half = SymbolDisplaySize * 0.55f;
            for (int i = 0; i < _cells.Count && used < PoolSize; i++)
            {
                float top = (_cells[i].K + _scroll) * Step - RowGap;
                float cy = top + _cellHeight / 2;
                if (cy + half < 0 || cy - half > _windowHeight) continue;
                var img = _pool[used];
                img.sprite = _sprites[_cells[i].Symbol];
                img.rectTransform.anchoredPosition = new Vector2(_cellWidth / 2, -cy);
                img.rectTransform.localScale = Vector3.one;
                img.color = Color.white;
                if (!img.enabled) img.enabled = true;
                if (i == _middleCell && !_spinning) _middleImage = img;
                used++;
            }
            for (int i = used; i < PoolSize; i++)
                if (_pool[i].enabled) _pool[i].enabled = false;
        }

        /// <summary>Gold backdrop glow + pulse on the payline symbol, until StopWinGlow.</summary>
        public void StartWinGlow()
        {
            StopWinGlow();
            Render();
            if (_middleImage == null || _middleCell >= _cells.Count) return;
            float top = (_cells[_middleCell].K + _scroll) * Step - RowGap;
            _glow.rectTransform.Place(-6 - _glowPad, top - 6 - _glowPad, _cellWidth + 12 + _glowPad * 2, _cellHeight + 12 + _glowPad * 2);
            _glow.enabled = true;
            _glowing = true;
            _glowStart = Time.unscaledTime;
        }

        public void StopWinGlow()
        {
            _glowing = false;
            if (_glow != null) _glow.enabled = false;
            for (int i = 0; i < PoolSize; i++)
            {
                if (_pool[i] == null) continue;
                _pool[i].rectTransform.localScale = Vector3.one;
                _pool[i].color = Color.white;
            }
        }
    }
}
