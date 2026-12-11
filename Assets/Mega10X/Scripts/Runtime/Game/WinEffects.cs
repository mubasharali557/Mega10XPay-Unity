using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// A big "×3" / "×10" / … slammed over the reels when 10X / 3X wilds multiply a win (port of
    /// WinEffects.ts MultiplierStamp): flies in from 2.6x scale, holds with a soft pulse, fades out.
    /// </summary>
    public sealed class MultiplierStamp
    {
        private const float InSec = 0.28f, HoldSec = 0.9f, OutSec = 0.3f;

        private readonly RectTransform _view;
        private readonly CanvasGroup _group;
        private readonly Text _text;
        private int _playId;
        private bool _playing, _landed;
        private float _start;

        /// <summary>The state of one play(): Landed once the slam hits, Done once it's gone (or cut short).</summary>
        public sealed class Handle
        {
            private readonly MultiplierStamp _stamp;
            private readonly int _id;
            public Handle(MultiplierStamp stamp, int id) { _stamp = stamp; _id = id; }
            public bool Landed { get { return _stamp._playId != _id || _stamp._landed || !_stamp._playing; } }
            public bool Done { get { return _stamp._playId != _id || !_stamp._playing; } }
        }

        public MultiplierStamp(Transform parent, float centerX, float centerY)
        {
            _view = Ui.Rect("MultiplierStamp", parent).PlaceCentered(centerX, centerY, 600, 260);
            _group = _view.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;

            // Orange drop-shadow glow (blur 18) behind the digits.
            Ui.Image("Glow", _view, ProcSprites.SoftEllipse(), Ui.Hex(0xff7a00, 0.75f)).rectTransform.Stretch(40, 10, 40, 10);

            _text = Ui.Text("Value", _view, "", 150, Ui.Hex(0xffd84a), TextAnchor.MiddleCenter, FontStyle.Bold);
            _text.rectTransform.Stretch();
            // Thick dark-brown stroke (width 12): two outline passes approximate a round join.
            var o1 = _text.gameObject.AddComponent<Outline>();
            o1.effectColor = Ui.Hex(0x6a1f00);
            o1.effectDistance = new Vector2(5, 5);
            var o2 = _text.gameObject.AddComponent<Outline>();
            o2.effectColor = Ui.Hex(0x6a1f00);
            o2.effectDistance = new Vector2(6, 0);
            var o3 = _text.gameObject.AddComponent<Outline>();
            o3.effectColor = Ui.Hex(0x6a1f00);
            o3.effectDistance = new Vector2(0, 6);

            _view.gameObject.SetActive(false);
        }

        private static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1;
            return 1 + c3 * Mathf.Pow(t - 1, 3) + c1 * Mathf.Pow(t - 1, 2);
        }

        public Handle Play(int multiplier)
        {
            Clear();
            _playId++;
            _text.text = "×" + multiplier;
            _group.alpha = 0;
            _view.localScale = Vector3.one * 2.6f;
            _view.gameObject.SetActive(true);
            _playing = true;
            _landed = false;
            _start = Time.unscaledTime;
            return new Handle(this, _playId);
        }

        public void Tick(float now)
        {
            if (!_playing) return;
            float t = now - _start;
            if (t < InSec)
            {
                float k = t / InSec;
                _view.localScale = Vector3.one * (2.6f - 1.6f * EaseOutBack(k));
                _group.alpha = Mathf.Min(1, k * 1.6f);
            }
            else if (t < InSec + HoldSec)
            {
                _landed = true;
                float pulse = Mathf.Sin((t - InSec) / 0.3f * Mathf.PI);
                _view.localScale = Vector3.one * (1 + 0.05f * Mathf.Abs(pulse));
                _group.alpha = 1;
            }
            else if (t < InSec + HoldSec + OutSec)
            {
                float k = (t - InSec - HoldSec) / OutSec;
                _view.localScale = Vector3.one * (1 + 0.25f * k);
                _group.alpha = 1 - k;
            }
            else
            {
                Clear();
            }
        }

        public void Clear()
        {
            _playing = false;
            _view.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Gold coins pouring down over the machine on big wins (port of WinEffects.ts CoinShower):
    /// gravity, one bounce on the readout bar, tumbling flip, fade. A fixed pool of 70 coin Images
    /// sharing one texture — nothing is created or destroyed while it plays.
    /// </summary>
    public sealed class CoinShower
    {
        private const float CoinSize = 48f;
        private const int PoolSize = 70;
        private const float Gravity = 1500f; // px/s²
        private const float EmitSec = 1.1f;
        private static readonly Color BackTint = Ui.Hex(0xffe08a);

        private struct Coin
        {
            public bool Alive, Bounced;
            public float X, Y, Vx, Vy, Spin, Phase, Size, Fade;
        }

        private readonly RectTransform _view;
        private readonly Image[] _images = new Image[PoolSize];
        private readonly Coin[] _coins = new Coin[PoolSize];
        private readonly float _width, _floorY;
        private bool _playing;
        private int _total, _emitted;
        private float _start;

        public bool IsPlaying { get { return _playing; } }

        public CoinShower(Transform parent, float width, float height, float floorY)
        {
            _width = width;
            _floorY = floorY;
            _view = Ui.Rect("CoinShower", parent).Place(0, 0, width, height);
            Sprite coin = ProcSprites.Coin();
            for (int i = 0; i < PoolSize; i++)
            {
                var img = Ui.Image("Coin" + i, _view, coin, Color.white);
                img.rectTransform.PlaceCentered(0, 0, CoinSize, CoinSize);
                img.enabled = false;
                _images[i] = img;
            }
        }

        /// <summary>Pours count coins (capped at the pool) down over the machine.</summary>
        public void Play(float count)
        {
            Stop();
            _total = Mathf.Min(PoolSize, Mathf.Max(1, Mathf.RoundToInt(count)));
            _emitted = 0;
            _start = Time.unscaledTime;
            _playing = true;
        }

        public void Tick(float now, float deltaTime)
        {
            if (!_playing) return;
            float dt = Mathf.Min(0.05f, deltaTime);

            // spread the spawns evenly over EmitSec
            int due = Mathf.Min(_total, Mathf.CeilToInt((now - _start) / EmitSec * _total));
            for (int i = 0; i < PoolSize && _emitted < due; i++)
            {
                if (_coins[i].Alive) continue;
                Spawn(i);
                _emitted++;
            }

            bool anyAlive = false;
            for (int i = 0; i < PoolSize; i++)
            {
                if (!_coins[i].Alive) continue;
                Coin c = _coins[i];
                c.Vy += Gravity * dt;
                c.X += c.Vx * dt;
                c.Y += c.Vy * dt;
                c.Phase += c.Spin * dt;
                if (!c.Bounced && c.Y >= _floorY)
                {
                    c.Y = _floorY;
                    c.Vy = -c.Vy * (0.35f + Random.value * 0.2f);
                    c.Vx *= 0.7f;
                    c.Bounced = true;
                }
                if (c.Bounced) c.Fade -= dt * 1.4f;
                var img = _images[i];
                if (c.Fade <= 0 || c.Y > _floorY + 80 || c.X < -60 || c.X > _width + 60)
                {
                    c.Alive = false;
                    img.enabled = false;
                    _coins[i] = c;
                    continue;
                }
                anyAlive = true;
                _coins[i] = c;
                img.rectTransform.anchoredPosition = new Vector2(c.X, -c.Y);
                // a coin tumbling end over end: squash its width with the flip
                float cos = Mathf.Cos(c.Phase);
                img.rectTransform.localScale = new Vector3(c.Size * Mathf.Max(0.12f, Mathf.Abs(cos)), c.Size, 1);
                Color tint = cos > 0 ? Color.white : BackTint;
                tint.a = Mathf.Min(1, c.Fade);
                img.color = tint;
            }

            if (!anyAlive && _emitted >= _total) Stop();
        }

        private void Spawn(int i)
        {
            _coins[i] = new Coin
            {
                Alive = true,
                Bounced = false,
                Fade = 1,
                X = Random.value * _width,
                Y = -CoinSize - Random.value * 60,
                Vx = (Random.value - 0.5f) * 240,
                Vy = 150 + Random.value * 350,
                Spin = 6 + Random.value * 8,
                Phase = Random.value * Mathf.PI * 2,
                Size = 0.75f + Random.value * 0.55f,
            };
            _images[i].enabled = true;
        }

        public void Stop()
        {
            _playing = false;
            for (int i = 0; i < PoolSize; i++)
            {
                _coins[i].Alive = false;
                if (_images[i] != null) _images[i].enabled = false;
            }
        }
    }
}
