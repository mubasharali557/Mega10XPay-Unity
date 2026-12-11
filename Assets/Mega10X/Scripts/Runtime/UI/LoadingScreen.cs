using System;
using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// Full-screen loading overlay: the logo over a plum radial backdrop and a gold→pink progress
    /// bar. Once ready it completes the bar, fades out and calls onDone; on a load failure it shows
    /// the error with a Retry button.
    /// </summary>
    public class LoadingScreen : MonoBehaviour
    {
        private const float BarWidth = 360f, BarHeight = 12f;

        private CanvasGroup _group;
        private Image _fill;
        private GameObject _barRoot, _errorRoot;
        private Text _errorText;
        private Action _onDone, _onRetry;
        private float _target, _shown;
        private bool _ready;
        private float _readyAt;
        private bool _doneFired;

        public static LoadingScreen Create(RectTransform parent, Sprite logo, Action onRetry, Action onDone)
        {
            var root = Ui.Rect("LoadingScreen", parent).Stretch();
            var ls = root.gameObject.AddComponent<LoadingScreen>();
            ls._onRetry = onRetry;
            ls._onDone = onDone;
            ls.Build(root, logo);
            return ls;
        }

        private void Build(RectTransform root, Sprite logo)
        {
            _group = root.gameObject.AddComponent<CanvasGroup>();
            var bg = Ui.Image("Backdrop", root, ProcSprites.RadialPanel(512, 512, 0, new Vector2(0.5f, 0.3f), Ui.Hex(0x5b1446), Ui.Hex(0x2f0b25), Ui.Hex(0x12030e), 0.7f), Color.white, true);
            bg.rectTransform.Stretch();

            var center = Ui.Rect("Center", root);
            center.anchorMin = center.anchorMax = new Vector2(0.5f, 0.5f);
            center.pivot = new Vector2(0.5f, 0.5f);
            center.sizeDelta = new Vector2(560, 300);
            center.anchoredPosition = Vector2.zero;

            if (logo != null)
            {
                float w = 520f, h = w * logo.rect.height / logo.rect.width;
                Ui.Image("Logo", center, logo, Color.white).rectTransform.PlaceCentered(280, 100, w, h);
            }

            _barRoot = Ui.Rect("Progress", center).PlaceCentered(280, 250, BarWidth, BarHeight).gameObject;
            Ui.Image("Track", _barRoot.transform, ProcSprites.RoundedBox(6, new Color(1, 1, 1, 0.1f), Color.clear, 0), Color.white).rectTransform.Stretch();
            _fill = Ui.Image("Fill", _barRoot.transform, ProcSprites.HorizontalGradient(Ui.Hex(0xfcd34d), Ui.Hex(0xec4899), 6, BarWidth, BarHeight), Color.white);
            _fill.type = Image.Type.Filled;
            _fill.fillMethod = Image.FillMethod.Horizontal;
            _fill.fillOrigin = 0;
            _fill.fillAmount = 0;
            _fill.rectTransform.Stretch();

            _errorRoot = Ui.Rect("Error", center).PlaceCentered(280, 260, 520, 110).gameObject;
            _errorText = Ui.WrappingText("Message", _errorRoot.transform, "", 18, Ui.Hex(0xfecaca), TextAnchor.UpperCenter);
            _errorText.rectTransform.Place(0, 0, 520, 50);
            var retry = BevelButtonFactory.Create("Retry", _errorRoot.transform, 260 - 60, 56, 120, 40, 8,
                ProcSprites.GradientPanel(120, 40, 8, Ui.Hex(0xfcd34d), Ui.Hex(0xfbbf24), Ui.Hex(0xf59e0b), Ui.Hex(0x92400e), 1), null,
                Ui.Hex(0x78350f), Ui.Hex(0x78350f), 3, 5, 8, 0.35f, 0.5f);
            Ui.Text("Label", retry.Content, "Retry", 18, Color.black).rectTransform.Stretch();
            retry.Button.OnClick = () => { if (_onRetry != null) _onRetry(); };
            _errorRoot.SetActive(false);
        }

        /// <summary>0..1 real asset-loading progress.</summary>
        public void SetProgress(float progress) { _target = Mathf.Max(_target, Mathf.Clamp01(progress) * 0.95f); }

        public void ShowError(string message)
        {
            _barRoot.SetActive(false);
            _errorRoot.SetActive(true);
            _errorText.text = message;
        }

        public void ClearError()
        {
            _barRoot.SetActive(true);
            _errorRoot.SetActive(false);
        }

        public void SetReady()
        {
            if (_ready) return;
            _ready = true;
            _target = 1;
            _readyAt = Time.unscaledTime;
        }

        private void Update()
        {
            _shown = Mathf.MoveTowards(_shown, _target, Time.unscaledDeltaTime * 2.5f);
            _fill.fillAmount = _shown;
            if (!_ready) return;
            float t = Time.unscaledTime - _readyAt;
            // hold the full bar a beat, fade over 0.4s, then hand over (same 250 / 650 ms as the web build)
            _group.alpha = t < 0.25f ? 1 : Mathf.Clamp01(1 - (t - 0.25f) / 0.4f);
            if (t >= 0.65f && !_doneFired)
            {
                _doneFired = true;
                if (_onDone != null) _onDone();
                Destroy(gameObject);
            }
        }
    }
}
